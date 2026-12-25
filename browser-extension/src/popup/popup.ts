import { detectCookieSiteFromUrl, extractHostname, isJavBusDomain } from '../shared/siteConfig'
import { decodePairCode, isApiOnlyServerUrl } from '../shared/storage'
import type {
  ExtensionConfig,
  ExtensionPingResponse,
  SupportedCookieSiteKey,
  SyncSiteCookieResponse,
} from '../shared/types'

function sendRuntime<T>(message: Record<string, unknown>): Promise<T> {
  return new Promise((resolve, reject) => {
    chrome.runtime.sendMessage(message, (reply: T) => {
      if (chrome.runtime.lastError) {
        reject(new Error(chrome.runtime.lastError.message))
        return
      }
      resolve(reply)
    })
  })
}

const $ = <T extends HTMLElement>(id: string) => document.getElementById(id) as T

let config: ExtensionConfig | null = null
let activeTabUrl = ''
let activeTabId: number | undefined
let detectedCookieSiteKey: SupportedCookieSiteKey | null = null

function setFeedback(el: HTMLElement, text: string, ok: boolean) {
  el.textContent = text
  el.className = `feedback ${ok ? 'is-ok' : 'is-err'}`
  el.hidden = !text
}

function renderVisualControls(cfg: ExtensionConfig) {
  $<HTMLInputElement>('toggleHideOwned').checked = cfg.hideOwned
  $<HTMLInputElement>('toggleHideDeleted').checked = cfg.hideDeleted
}

function renderConnectionFields(cfg: ExtensionConfig) {
  $<HTMLInputElement>('serverUrlInput').value = cfg.serverUrl
  $<HTMLInputElement>('tokenInput').value = cfg.token
  const paired = Boolean(cfg.serverUrl && cfg.token)
  $<HTMLDetailsElement>('connectDetails').open = !paired
  $<HTMLButtonElement>('openLmmBtn').hidden = !cfg.serverUrl || isApiOnlyServerUrl(cfg.serverUrl)
}

function renderCurrentSite(cfg: ExtensionConfig) {
  const hostText = $('currentHostText')
  const syncBtn = $<HTMLButtonElement>('syncCookieBtn')
  const addMirrorBtn = $<HTMLButtonElement>('addMirrorBtn')

  if (!activeTabUrl || !/^https?:\/\//i.test(activeTabUrl)) {
    hostText.textContent = '当前不是普通网页标签页'
    syncBtn.hidden = true
    addMirrorBtn.hidden = true
    detectedCookieSiteKey = null
    return
  }

  const host = extractHostname(activeTabUrl)
  const detected = detectCookieSiteFromUrl(activeTabUrl, cfg.javbusDomains)
  const isJavBus = isJavBusDomain(host, cfg.javbusDomains)

  if (detected) {
    detectedCookieSiteKey = detected.siteKey
    hostText.textContent = `${host}（识别为 ${detected.label}）`
    syncBtn.textContent = `一键同步 ${detected.label} Cookie 到 LMM`
    syncBtn.hidden = false
    syncBtn.disabled = !cfg.serverUrl || !cfg.token
  } else {
    detectedCookieSiteKey = null
    hostText.textContent = host || activeTabUrl
    syncBtn.hidden = true
  }

  // Allow 1-click adding any non-LMM http/https domain as a custom JavBus mirror
  const lmmHost = extractHostname(cfg.serverUrl)
  const showAddMirror = Boolean(host) && !isJavBus && host !== lmmHost && !detected
  addMirrorBtn.hidden = !showAddMirror
  if (showAddMirror) {
    addMirrorBtn.textContent = `将 ${host} 添加为 JavBus 镜像`
  }
}

async function refreshPing() {
  const badge = $('statusBadge')
  const summary = $('serverSummary')
  const stats = $('libraryStats')

  if (!config?.serverUrl || !config?.token) {
    badge.textContent = '未连接'
    badge.className = 'status-dot is-warn'
    summary.textContent = '尚未连接 LMM 服务'
    stats.textContent = '请在 LMM「设置 → 插件中心 → 浏览器配套插件」点击一键连接，或在下方粘贴配对码。'
    return
  }

  badge.textContent = '连接中…'
  badge.className = 'status-dot is-idle'
  summary.textContent = config.serverUrl

  try {
    const res = await sendRuntime<{ ok: boolean; ping?: ExtensionPingResponse; error?: string }>({ type: 'PING_LMM' })
    if (!res?.ok || !res.ping) throw new Error(res?.error || '连接失败')
    const p = res.ping
    badge.textContent = '已连接'
    badge.className = 'status-dot is-ok'
    const tagPart = p.devTag ? ` (${p.devTag})` : ''
    stats.textContent = `${p.product} v${p.version}${tagPart} · 标准片库 ${p.movieCount.toLocaleString()} 部 · 已删除 ${p.deletedCount.toLocaleString()} 条`
  } catch (err) {
    badge.textContent = '连接异常'
    badge.className = 'status-dot is-warn'
    stats.textContent = err instanceof Error ? err.message : '无法连接到 LMM'
  }
}

async function saveVisualPatch(patch: Partial<ExtensionConfig>) {
  const res = await sendRuntime<{ ok: boolean; config?: ExtensionConfig }>({ type: 'SAVE_CONFIG', patch })
  if (res?.ok && res.config) {
    config = res.config
    renderVisualControls(config)
  }
}

async function bootstrap() {
  const manifest = chrome.runtime.getManifest?.()
  if (manifest?.version) {
    $('versionLine').textContent = `v${manifest.version}`
  }

  const tabs = await chrome.tabs.query({ active: true, currentWindow: true })
  activeTabUrl = tabs[0]?.url || ''
  activeTabId = tabs[0]?.id

  const cfgRes = await sendRuntime<{ ok: boolean; config?: ExtensionConfig }>({ type: 'GET_CONFIG' })
  if (cfgRes?.ok && cfgRes.config) {
    config = cfgRes.config
    renderVisualControls(config)
    renderConnectionFields(config)
    renderCurrentSite(config)
  }
  await refreshPing()

  $<HTMLInputElement>('toggleHideOwned').addEventListener('change', (e) => {
    void saveVisualPatch({ hideOwned: (e.target as HTMLInputElement).checked })
  })
  $<HTMLInputElement>('toggleHideDeleted').addEventListener('change', (e) => {
    void saveVisualPatch({ hideDeleted: (e.target as HTMLInputElement).checked })
  })

  $('openLmmBtn').addEventListener('click', () => {
    if (config?.serverUrl) void chrome.tabs.create({ url: config.serverUrl })
  })

  // 1-click Cookie sync
  const syncBtn = $<HTMLButtonElement>('syncCookieBtn')
  syncBtn.addEventListener('click', async () => {
    if (!detectedCookieSiteKey || !activeTabUrl) return
    syncBtn.disabled = true
    const origText = syncBtn.textContent
    syncBtn.textContent = '正在同步 Cookie…'
    setFeedback($('siteFeedback'), '', true)
    try {
      const res = await sendRuntime<{ ok: boolean; result?: SyncSiteCookieResponse; error?: string }>({
        type: 'SYNC_SITE_COOKIE',
        siteKey: detectedCookieSiteKey,
        tabUrl: activeTabUrl,
      })
      if (!res?.ok || !res.result) throw new Error(res?.error || '同步失败')
      setFeedback($('siteFeedback'), res.result.message, true)
    } catch (err) {
      setFeedback($('siteFeedback'), err instanceof Error ? err.message : '同步失败', false)
    } finally {
      syncBtn.disabled = false
      syncBtn.textContent = origText
    }
  })

  // 1-click add custom JavBus mirror domain
  const addMirrorBtn = $<HTMLButtonElement>('addMirrorBtn')
  addMirrorBtn.addEventListener('click', async () => {
    const host = extractHostname(activeTabUrl)
    if (!host) return
    addMirrorBtn.disabled = true
    try {
      const res = await sendRuntime<{ ok: boolean; config?: ExtensionConfig; error?: string }>({
        type: 'ADD_JAVBUS_DOMAIN',
        domain: host,
      })
      if (!res?.ok || !res.config) throw new Error(res?.error || '添加失败')
      config = res.config
      renderCurrentSite(config)
      setFeedback($('siteFeedback'), `已添加 ${host} 为 JavBus 镜像域名并触发扫描。`, true)
      if (activeTabId !== undefined) {
        chrome.tabs.sendMessage(activeTabId, { type: 'LMM_RESCAN_PAGE' }, () => {
          void chrome.runtime.lastError
        })
      }
    } catch (err) {
      setFeedback($('siteFeedback'), err instanceof Error ? err.message : '添加失败', false)
    } finally {
      addMirrorBtn.disabled = false
    }
  })

  // Pair code button
  const pairBtn = $<HTMLButtonElement>('applyPairCodeBtn')
  pairBtn.addEventListener('click', async () => {
    const raw = $<HTMLInputElement>('pairCodeInput').value.trim()
    const payload = decodePairCode(raw)
    if (!payload) {
      setFeedback($('connectFeedback'), '配对码格式无效，请从 LMM 设置页点击「复制一键配对码」后完整粘贴。', false)
      return
    }
    pairBtn.disabled = true
    setFeedback($('connectFeedback'), '', true)
    try {
      const res = await sendRuntime<{ ok: boolean; config?: ExtensionConfig; message?: string; error?: string }>({
        type: 'PAIR_WITH_LMM',
        payload,
      })
      if (!res?.ok || !res.config) throw new Error(res?.error || '配对失败')
      config = res.config
      $<HTMLInputElement>('pairCodeInput').value = ''
      renderConnectionFields(config)
      renderCurrentSite(config)
      setFeedback($('connectFeedback'), res.message || '配对成功！', true)
      await refreshPing()
      if (activeTabId !== undefined) {
        chrome.tabs.sendMessage(activeTabId, { type: 'LMM_RESCAN_PAGE' }, () => {
          void chrome.runtime.lastError
        })
      }
    } catch (err) {
      setFeedback($('connectFeedback'), err instanceof Error ? err.message : '配对失败', false)
    } finally {
      pairBtn.disabled = false
    }
  })

  // Manual save & test button
  const saveManualBtn = $<HTMLButtonElement>('saveManualBtn')
  saveManualBtn.addEventListener('click', async () => {
    const serverUrl = $<HTMLInputElement>('serverUrlInput').value.trim()
    const token = $<HTMLInputElement>('tokenInput').value.trim()
    if (!serverUrl || !token) {
      setFeedback($('connectFeedback'), '请同时填写 LMM 服务地址与插件专用 Token。', false)
      return
    }
    saveManualBtn.disabled = true
    setFeedback($('connectFeedback'), '', true)
    try {
      const res = await sendRuntime<{ ok: boolean; config?: ExtensionConfig; message?: string; error?: string }>({
        type: 'PAIR_WITH_LMM',
        payload: { serverUrl, token },
      })
      if (!res?.ok || !res.config) throw new Error(res?.error || '连接测试失败')
      config = res.config
      renderConnectionFields(config)
      renderCurrentSite(config)
      setFeedback($('connectFeedback'), res.message || '连接成功！', true)
      await refreshPing()
    } catch (err) {
      setFeedback($('connectFeedback'), err instanceof Error ? err.message : '连接失败', false)
    } finally {
      saveManualBtn.disabled = false
    }
  })
}

void bootstrap()
