import { extractCodeFromText } from '../shared/codeExtractor'
import { detectCookieSiteFromUrl, extractHostname, formatCookieHeader, mergeJavBusMirrors } from '../shared/siteConfig'
import { applyPairPayload, isApiOnlyServerUrl, normalizeServerUrl, readConfig, writeConfig } from '../shared/storage'
import type {
  CodeCheckItem,
  CodeCheckResponse,
  ExtensionConfig,
  ExtensionPingResponse,
  PairPayload,
  RuntimeRequest,
  SupportedCookieSiteKey,
  SyncSiteCookieResponse,
} from '../shared/types'

const EXT_TOKEN_HEADER = 'X-LMM-Extension-Token'
const CONTEXT_MENU_ID = 'lmm-lookup-selected-code'
const CACHE_TTL_MS = 60_000
const CHECK_CHUNK_SIZE = 100

interface CacheEntry {
  item: CodeCheckItem
  expiresAt: number
}

const codeCache = new Map<string, CacheEntry>()

function clearCodeCache() {
  codeCache.clear()
}

async function apiFetch<T>(
  serverUrl: string,
  token: string,
  path: string,
  init?: RequestInit,
): Promise<T> {
  const base = normalizeServerUrl(serverUrl)
  if (!base) throw new Error('请先连接 LMM 服务地址。')
  if (!token) throw new Error('缺少插件专用 Token，请在 LMM 设置页点击「一键连接浏览器插件」。')

  const headers = new Headers(init?.headers)
  headers.set(EXT_TOKEN_HEADER, token)
  if (init?.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }

  let response: Response
  try {
    response = await fetch(`${base}${path}`, {
      ...init,
      headers,
      // Include browser session cookies so fnOS desktop gateway (:5666/app/localmediamanager)
      // seamlessly reuses the current browser's fnOS login session.
      credentials: 'include',
    })
  } catch {
    throw new Error(`无法连接到 LMM（${base}），请确认服务正在运行且网络可达。`)
  }

  const text = await response.text()
  let parsed: unknown = null
  if (text) {
    try { parsed = JSON.parse(text) } catch { parsed = null }
  }

  if (!response.ok) {
    const serverMsg = parsed && typeof parsed === 'object' && 'message' in parsed && typeof (parsed as { message: unknown }).message === 'string'
      ? (parsed as { message: string }).message
      : ''
    if (response.status === 401 || response.status === 403) {
      throw new Error(serverMsg || '插件专用 Token 无效、接口已关闭或飞牛登录态已失效，请在 LMM「设置 → 插件中心」重新一键连接。')
    }
    throw new Error(serverMsg || `LMM 接口返回异常（HTTP ${response.status}）`)
  }
  if (!parsed || typeof parsed !== 'object') {
    throw new Error('LMM 服务未返回有效数据（如使用飞牛 :5666 入口，请确认已在当前浏览器登录飞牛，或开启 47832 独立直连端口后重新连接）。')
  }
  return parsed as T
}

async function pingLmm(serverUrlOverride?: string, tokenOverride?: string): Promise<ExtensionPingResponse> {
  const cfg = await readConfig()
  const serverUrl = normalizeServerUrl(serverUrlOverride ?? cfg.serverUrl)
  const token = (tokenOverride ?? cfg.token).trim()
  const res = await apiFetch<ExtensionPingResponse>(serverUrl, token, '/api/extension/ping', { method: 'GET' })
  // Opportunistically merge latest JavBus mirrors from server
  if (res.javBusBaseUrl || (res.javBusMirrorUrls && res.javBusMirrorUrls.length > 0)) {
    const merged = mergeJavBusMirrors(cfg.javbusDomains, res.javBusBaseUrl, res.javBusMirrorUrls)
    if (merged.length !== cfg.javbusDomains.length) {
      await writeConfig({ javbusDomains: merged })
    }
  }
  return res
}

async function checkCodesBatch(rawCodes: string[], bypassCache = false): Promise<CodeCheckResponse> {
  const cfg = await readConfig()
  if (!cfg.serverUrl || !cfg.token) {
    throw new Error('尚未连接 LMM，请先配对。')
  }

  const uniqueInput = [...new Set(rawCodes.map(c => c.trim()).filter(Boolean))]
  const now = Date.now()
  const resultByInput = new Map<string, CodeCheckItem>()
  const toFetch: string[] = []

  for (const code of uniqueInput) {
    const cacheKey = `${cfg.serverUrl}|${code.toUpperCase()}`
    const cached = !bypassCache ? codeCache.get(cacheKey) : undefined
    if (cached && cached.expiresAt > now) {
      resultByInput.set(code, cached.item)
    } else {
      toFetch.push(code)
    }
  }

  for (let i = 0; i < toFetch.length; i += CHECK_CHUNK_SIZE) {
    const chunk = toFetch.slice(i, i + CHECK_CHUNK_SIZE)
    const res = await apiFetch<CodeCheckResponse>(cfg.serverUrl, cfg.token, '/api/codes/check', {
      method: 'POST',
      body: JSON.stringify({ codes: chunk }),
    })
    const expiry = Date.now() + CACHE_TTL_MS
    for (const item of res.items ?? []) {
      resultByInput.set(item.inputCode, item)
      codeCache.set(`${cfg.serverUrl}|${item.inputCode.toUpperCase()}`, { item, expiresAt: expiry })
      if (item.normalizedCode) {
        codeCache.set(`${cfg.serverUrl}|${item.normalizedCode.toUpperCase()}`, { item, expiresAt: expiry })
      }
    }
  }

  const items: CodeCheckItem[] = []
  let ownedCount = 0
  let deletedCount = 0
  let notOwnedCount = 0
  for (const code of uniqueInput) {
    const item = resultByInput.get(code) ?? {
      inputCode: code,
      normalizedCode: code.toUpperCase(),
      status: 'not_owned' as const,
    }
    items.push(item)
    if (item.status === 'owned') ownedCount++
    else if (item.status === 'deleted') deletedCount++
    else notOwnedCount++
  }

  return { items, ownedCount, deletedCount, notOwnedCount }
}

async function addDeletedHistory(payload: { code: string; title?: string; actors?: string; reason?: string }) {
  const cfg = await readConfig()
  const result = await apiFetch<Record<string, unknown>>(cfg.serverUrl, cfg.token, '/api/deleted-history', {
    method: 'POST',
    body: JSON.stringify({
      code: payload.code,
      title: payload.title || null,
      actors: payload.actors || null,
      reason: payload.reason || null,
    }),
  })
  clearCodeCache()
  return result
}

async function collectSiteCookies(tabUrl: string): Promise<string> {
  const parsed = new URL(tabUrl)
  const hostname = parsed.hostname.toLowerCase()
  const parts = hostname.split('.')
  const apexDomain = parts.length >= 2 ? parts.slice(-2).join('.') : hostname

  const byUrl = await chrome.cookies.getAll({ url: tabUrl })
  let byDomain: chrome.cookies.Cookie[] = []
  try {
    byDomain = await chrome.cookies.getAll({ domain: apexDomain })
  } catch {
    byDomain = []
  }

  // Merge domain cookies first, then URL-exact cookies take precedence
  const merged = [...byDomain, ...byUrl]
  return formatCookieHeader(merged)
}

async function syncSiteCookie(siteKey: SupportedCookieSiteKey, tabUrl: string): Promise<SyncSiteCookieResponse> {
  const cfg = await readConfig()
  if (!cfg.serverUrl || !cfg.token) {
    throw new Error('尚未连接 LMM，请先配对后再同步 Cookie。')
  }
  const cookieHeader = await collectSiteCookies(tabUrl)
  if (!cookieHeader) {
    throw new Error('未读取到当前站点的浏览器 Cookie，请确认页面已加载或已登录。')
  }
  return apiFetch<SyncSiteCookieResponse>(cfg.serverUrl, cfg.token, '/api/extension/sync-site-cookie', {
    method: 'POST',
    body: JSON.stringify({
      siteKey,
      cookie: cookieHeader,
      syncToAmane: true,
    }),
  })
}

async function handlePair(payload: PairPayload): Promise<{ config: ExtensionConfig; ping: ExtensionPingResponse }> {
  const next = await applyPairPayload(payload)
  clearCodeCache()
  let ping: ExtensionPingResponse
  try {
    ping = await pingLmm(next.serverUrl, next.token)
  } catch (primaryErr) {
    // If user manually typed a bare fnOS origin (e.g. http://NAS:5666) without the
    // /app/localmediamanager gateway prefix, automatically probe with the prefix once.
    const canProbeFnosPrefix = Boolean(next.serverUrl)
      && !next.serverUrl.toLowerCase().includes('/app/localmediamanager')
      && !isApiOnlyServerUrl(next.serverUrl)
    if (!canProbeFnosPrefix) throw primaryErr
    const fnosCandidate = `${next.serverUrl}/app/localmediamanager`
    try {
      ping = await pingLmm(fnosCandidate, next.token)
      await writeConfig({ serverUrl: fnosCandidate })
    } catch {
      throw primaryErr
    }
  }
  const refreshed = await readConfig()
  return { config: refreshed, ping }
}

async function openLmmMovie(movieId?: number | null, code?: string) {
  const cfg = await readConfig()
  if (!cfg.serverUrl || isApiOnlyServerUrl(cfg.serverUrl)) return
  const target = movieId && movieId > 0
    ? `${cfg.serverUrl}/#/movies/${movieId}`
    : `${cfg.serverUrl}/#/media?q=${encodeURIComponent(code ?? '')}`
  await chrome.tabs.create({ url: target })
}

function registerContextMenu() {
  try {
    chrome.contextMenus.removeAll(() => {
      chrome.contextMenus.create({
        id: CONTEXT_MENU_ID,
        title: '在 LMM 中查询番号 "%s"',
        contexts: ['selection'],
      })
    })
  } catch {
    // Ignore if unavailable in test environment
  }
}

async function injectHandshakeIntoOpenTabs() {
  try {
    if (!chrome.scripting?.executeScript || !chrome.tabs?.query) return
    const tabs = await chrome.tabs.query({ url: ['http://*/*', 'https://*/*'] })
    for (const tab of tabs) {
      if (tab.id === undefined) continue
      try {
        await chrome.scripting.executeScript({
          target: { tabId: tab.id, allFrames: true },
          files: ['content/lmmHandshake.js'],
        })
      } catch {
        // Ignore protected / unloaded tabs
      }
    }
  } catch {
    // Best-effort auto-injection
  }
}

chrome.runtime.onInstalled.addListener(() => {
  registerContextMenu()
  void injectHandshakeIntoOpenTabs()
})

chrome.runtime.onStartup?.addListener(() => {
  registerContextMenu()
})

chrome.contextMenus?.onClicked?.addListener(async (info) => {
  if (info.menuItemId !== CONTEXT_MENU_ID) return
  const selected = (info.selectionText ?? '').trim()
  if (!selected) return
  const code = extractCodeFromText(selected) || selected.slice(0, 40)
  const cfg = await readConfig()
  if (!cfg.serverUrl || !cfg.token) return
  try {
    const res = await checkCodesBatch([code])
    const hit = res.items[0]
    if (hit && hit.status === 'owned' && hit.movieId) {
      await openLmmMovie(hit.movieId, code)
      return
    }
  } catch {
    // Fall back to media wall search
  }
  await openLmmMovie(null, code)
})

chrome.runtime.onMessage.addListener((message: RuntimeRequest, _sender, sendResponse) => {
  const run = async (): Promise<unknown> => {
    switch (message?.type) {
      case 'GET_CONFIG': {
        const config = await readConfig()
        return { ok: true, config, version: chrome.runtime.getManifest().version }
      }
      case 'SAVE_CONFIG': {
        const prev = await readConfig()
        const config = await writeConfig(message.patch)
        if (prev.serverUrl !== config.serverUrl || prev.token !== config.token) {
          clearCodeCache()
        }
        return { ok: true, config }
      }
      case 'PAIR_WITH_LMM': {
        const { config, ping } = await handlePair(message.payload)
        return {
          ok: true,
          config,
          ping,
          message: `已连接 ${ping.product} v${ping.version}（标准片库 ${ping.movieCount} 部 · 已删除 ${ping.deletedCount} 条）`,
        }
      }
      case 'PING_LMM': {
        const ping = await pingLmm(message.serverUrl, message.token)
        return { ok: true, ping }
      }
      case 'CHECK_CODES': {
        const result = await checkCodesBatch(message.codes ?? [], Boolean(message.bypassCache))
        return { ok: true, result }
      }
      case 'ADD_DELETED_HISTORY': {
        const item = await addDeletedHistory(message.payload)
        return { ok: true, item }
      }
      case 'SYNC_SITE_COOKIE': {
        const site = detectCookieSiteFromUrl(message.tabUrl)
        const siteKey = message.siteKey || site?.siteKey
        if (!siteKey) throw new Error('当前站点暂不支持一键同步 Cookie。')
        const result = await syncSiteCookie(siteKey, message.tabUrl)
        return { ok: true, result }
      }
      case 'ADD_JAVBUS_DOMAIN': {
        const host = extractHostname(message.domain)
        if (!host) throw new Error('无效的域名')
        const current = await readConfig()
        const nextDomains = mergeJavBusMirrors(current.javbusDomains, host)
        const config = await writeConfig({ javbusDomains: nextDomains })
        return { ok: true, config, host }
      }
      case 'OPEN_LMM_MOVIE': {
        await openLmmMovie(message.movieId, message.code)
        return { ok: true }
      }
      case 'CLEAR_CACHE': {
        clearCodeCache()
        return { ok: true }
      }
      default:
        return { ok: false, error: '未知消息类型' }
    }
  }

  run()
    .then(sendResponse)
    .catch((err: unknown) => {
      sendResponse({
        ok: false,
        error: err instanceof Error ? err.message : String(err),
      })
    })
  return true
})
