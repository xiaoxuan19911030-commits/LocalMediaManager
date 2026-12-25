/**
 * JavBus site adapter (official + arbitrary custom mirrors).
 * Displays clean "已入库" (with rating & optional 中字/无码/4K tags) and "已删" badges,
 * supports configurable subtle dim/grayscale or hide filters, detail-page status banner
 * with 1-click "记入已删记录", and a collapsible bottom-right control bar.
 */

import { extractCodeFromHref, extractCodeFromText } from '../shared/codeExtractor'
import { isJavBusDomain } from '../shared/siteConfig'
import { CONFIG_STORAGE_KEY, isApiOnlyServerUrl } from '../shared/storage'
import type { CodeCheckItem, CodeCheckResponse, ExtensionConfig } from '../shared/types'

interface CheckCodesReply {
  ok: boolean
  result?: CodeCheckResponse
  error?: string
}

interface GetConfigReply {
  ok: boolean
  config?: ExtensionConfig
}

const CARD_ATTR = 'data-lmm-code'
const STATUS_ATTR = 'data-lmm-status'
const DETAIL_BANNER_ID = 'lmm-ext-detail-banner'
const FLOATING_BAR_ID = 'lmm-ext-floating-bar'

let currentConfig: ExtensionConfig | null = null
let active = false
let observer: MutationObserver | null = null
let scanTimer: number | null = null
const statusByCode = new Map<string, CodeCheckItem>()
let lastStats = { owned: 0, deleted: 0, notOwned: 0, total: 0 }

function isRuntimeAlive(): boolean {
  try {
    return typeof chrome !== 'undefined' && Boolean(chrome?.runtime?.id)
  } catch {
    return false
  }
}

function teardownOnInvalidation() {
  active = false
  if (observer) {
    observer.disconnect()
    observer = null
  }
  if (scanTimer !== null) {
    window.clearTimeout(scanTimer)
    scanTimer = null
  }
}

function sendRuntime<T>(message: Record<string, unknown>): Promise<T> {
  return new Promise((resolve, reject) => {
    if (!isRuntimeAlive()) {
      teardownOnInvalidation()
      reject(new Error('Extension context invalidated'))
      return
    }
    try {
      chrome.runtime.sendMessage(message, (reply: T) => {
        if (!isRuntimeAlive()) {
          teardownOnInvalidation()
          reject(new Error('Extension context invalidated'))
          return
        }
        if (chrome.runtime.lastError) {
          reject(new Error(chrome.runtime.lastError.message))
          return
        }
        resolve(reply)
      })
    } catch {
      teardownOnInvalidation()
      reject(new Error('Extension context invalidated'))
    }
  })
}

function hasJavBusDomSignature(): boolean {
  const title = (document.title || '').toLowerCase()
  const hasWaterfall = Boolean(document.querySelector('#waterfall a.movie-box, a.movie-box .photo-frame'))
  const hasDetail = Boolean(document.querySelector('.row.movie .info, .movie .info span[style*="color:#CC0000"]'))
  if (!hasWaterfall && !hasDetail) return false
  if (title.includes('javbus')) return true
  const keywords = document.querySelector('meta[name="keywords"]')?.getAttribute('content') || ''
  if (/javbus/i.test(keywords)) return true
  return false
}

function shouldActivateOnPage(cfg: ExtensionConfig): boolean {
  if (isJavBusDomain(window.location.hostname, cfg.javbusDomains)) return true
  return hasJavBusDomSignature()
}

function applyRootDisplayAttrs(cfg: ExtensionConfig) {
  const root = document.documentElement
  root.setAttribute('data-lmm-visual-mode', cfg.cardVisualMode)
  root.setAttribute('data-lmm-hide-owned', cfg.hideOwned ? '1' : '0')
  root.setAttribute('data-lmm-hide-deleted', cfg.hideDeleted ? '1' : '0')
  root.setAttribute('data-lmm-show-editions', cfg.showEditionBadges ? '1' : '0')
}

function extractCardCode(card: HTMLElement): string {
  const anchor = card.matches('a.movie-box') ? card : card.querySelector<HTMLAnchorElement>('a.movie-box')
  const dateTags = card.querySelectorAll('date')
  if (dateTags.length > 0) {
    const first = extractCodeFromText(dateTags[0].textContent)
    if (first) return first
  }
  if (anchor?.getAttribute('href')) {
    const fromHref = extractCodeFromHref(anchor.getAttribute('href'))
    if (fromHref) return fromHref
  }
  const titleEl = card.querySelector('.photo-info span')
  if (titleEl?.textContent) {
    const fromTitle = extractCodeFromText(titleEl.textContent)
    if (fromTitle) return fromTitle
  }
  return ''
}

function findMovieCards(): HTMLElement[] {
  const waterfallItems = Array.from(document.querySelectorAll<HTMLElement>('#waterfall .item'))
  if (waterfallItems.length > 0) {
    return waterfallItems.filter(el => Boolean(el.querySelector('a.movie-box')))
  }
  return Array.from(document.querySelectorAll<HTMLElement>('a.movie-box'))
}

function formatDeletedTooltip(item: CodeCheckItem): string {
  const parts: string[] = ['已删除记录']
  if (item.deletedAt) parts.push(`删除日期：${item.deletedAt.slice(0, 10)}`)
  if (item.lastRating && item.lastRating > 0) parts.push(`删前评分：${item.lastRating}★`)
  if (item.libraryName) parts.push(`原库：${item.libraryName}`)
  if (item.reason) parts.push(`备注：${item.reason}`)
  return parts.join(' · ')
}

function formatOwnedTooltip(code: string, item: CodeCheckItem, apiOnly: boolean): string {
  const parts: string[] = [apiOnly ? `已在 LMM 入库：${code}（当前连桌面端 API，请在桌面端查看）` : `在 LMM 中打开：${code}`]
  if (item.rating && item.rating > 0) parts.push(`评分 ${item.rating}★`)
  const flags = [item.hasSubtitle ? '中字' : '', item.isUncensored ? '无码' : '', item.is4k ? '4K' : ''].filter(Boolean)
  if (flags.length > 0) parts.push(flags.join('/'))
  if (item.title) parts.push(item.title)
  return parts.join(' · ')
}

function renderCardOverlay(card: HTMLElement, code: string, item: CodeCheckItem) {
  card.setAttribute(CARD_ATTR, code)
  card.setAttribute(STATUS_ATTR, item.status)

  const frame = card.querySelector<HTMLElement>('.photo-frame') || card
  if (getComputedStyle(frame).position === 'static') {
    frame.style.position = 'relative'
  }

  frame.querySelector('.lmm-ext-badge-bar')?.remove()
  if (item.status === 'not_owned') return

  const bar = document.createElement('div')
  bar.className = 'lmm-ext-badge-bar'
  const apiOnly = isApiOnlyServerUrl(currentConfig?.serverUrl)

  if (item.status === 'owned') {
    const badge = document.createElement(apiOnly ? 'span' : 'button')
    if (badge instanceof HTMLButtonElement) badge.type = 'button'
    badge.className = 'lmm-ext-pill lmm-ext-pill-owned'
    const dot = document.createElement('span')
    dot.className = 'lmm-ext-dot lmm-ext-dot-owned'
    badge.appendChild(dot)
    badge.appendChild(document.createTextNode('已入库'))
    badge.title = formatOwnedTooltip(code, item, apiOnly)
    if (!apiOnly) {
      badge.addEventListener('click', (event) => {
        event.preventDefault()
        event.stopPropagation()
        void sendRuntime({ type: 'OPEN_LMM_MOVIE', movieId: item.movieId, code })
      })
    }
    bar.appendChild(badge)
  } else if (item.status === 'deleted') {
    const badge = document.createElement('span')
    badge.className = 'lmm-ext-pill lmm-ext-pill-deleted'
    const dot = document.createElement('span')
    dot.className = 'lmm-ext-dot lmm-ext-dot-deleted'
    badge.appendChild(dot)
    badge.appendChild(document.createTextNode('已删除'))
    badge.title = formatDeletedTooltip(item)
    bar.appendChild(badge)
  }

  frame.appendChild(bar)
}

interface DetailPageInfo {
  code: string
  title: string
  actors: string
  coverHost: HTMLElement
  coverMediaEl: HTMLElement | null
}

function extractDetailPageInfo(): DetailPageInfo | null {
  const infoBox = document.querySelector<HTMLElement>('.row.movie .info, .movie .info')
  if (!infoBox) return null

  let code = ''
  const codeSpan = infoBox.querySelector<HTMLElement>('span[style*="CC0000" i], p:first-child span:nth-of-type(2)')
  if (codeSpan?.textContent) {
    code = extractCodeFromText(codeSpan.textContent)
  }
  if (!code) {
    code = extractCodeFromHref(window.location.href)
  }
  if (!code) return null

  const titleEl = document.querySelector<HTMLElement>('h3, .container h3')
  const title = (titleEl?.textContent || '').replace(code, '').trim().slice(0, 120)
  const actorEls = Array.from(infoBox.querySelectorAll<HTMLElement>('.genre a[href*="/star/"], .star-name a'))
  const actors = [...new Set(actorEls.map(el => (el.textContent || '').trim()).filter(Boolean))].slice(0, 4).join('、')

  const screencap = document.querySelector<HTMLElement>('.row.movie .screencap, .movie .screencap')
  const bigImage = document.querySelector<HTMLElement>('.row.movie .bigImage, .movie .bigImage')
  const coverImg = document.querySelector<HTMLElement>('.row.movie .screencap img, .movie .screencap img, .row.movie .bigImage img')
  const coverHost = screencap ?? bigImage?.parentElement ?? infoBox
  const coverMediaEl = coverImg ?? bigImage

  return { code, title, actors, coverHost, coverMediaEl }
}

let detailResizeHandler: (() => void) | null = null

function alignDetailOverlay(banner: HTMLElement, host: HTMLElement, mediaEl: HTMLElement | null) {
  if (!mediaEl || mediaEl === host) {
    banner.style.right = '8px'
    banner.style.bottom = '8px'
    return
  }
  const hRect = host.getBoundingClientRect()
  const mRect = mediaEl.getBoundingClientRect()
  if (mRect.width <= 0 || mRect.height <= 0) {
    banner.style.right = '8px'
    banner.style.bottom = '8px'
    return
  }
  const rightInset = Math.max(8, Math.round(hRect.right - mRect.right) + 8)
  const bottomInset = Math.max(8, Math.round(hRect.bottom - mRect.bottom) + 8)
  banner.style.right = `${rightInset}px`
  banner.style.bottom = `${bottomInset}px`
}

function renderDetailBanner(detail: DetailPageInfo, item: CodeCheckItem, noteExpanded = false) {
  document.getElementById(DETAIL_BANNER_ID)?.remove()
  if (detailResizeHandler) {
    window.removeEventListener('resize', detailResizeHandler)
    detailResizeHandler = null
  }

  const host = detail.coverHost
  if (getComputedStyle(host).position === 'static') {
    host.style.position = 'relative'
  }

  const banner = document.createElement('div')
  banner.id = DETAIL_BANNER_ID
  banner.className = `lmm-ext-s3-overlay lmm-ext-detail-${item.status}`
  banner.addEventListener('click', (e) => e.stopPropagation())

  if (item.status === 'owned') {
    const apiOnly = isApiOnlyServerUrl(currentConfig?.serverUrl)
    const pill = document.createElement(apiOnly ? 'span' : 'button')
    if (pill instanceof HTMLButtonElement) pill.type = 'button'
    pill.className = 'lmm-ext-s3-pill'
    pill.title = formatOwnedTooltip(detail.code, item, apiOnly)

    const dot = document.createElement('span')
    dot.className = 'lmm-ext-dot lmm-ext-dot-owned'
    pill.appendChild(dot)
    pill.appendChild(document.createTextNode('已入库'))

    const flags = [item.hasSubtitle ? '中字' : '', item.isUncensored ? '无码' : '', item.is4k ? '4K' : ''].filter(Boolean)
    const meta = document.createElement('span')
    meta.className = 'lmm-ext-s3-meta'
    if (apiOnly) {
      meta.textContent = flags.length > 0 ? `${flags.join(' · ')} · 桌面端片库` : '桌面端片库'
    } else {
      meta.textContent = flags.length > 0 ? `${flags.join(' · ')} · 点此在 LMM 查看` : '点此在 LMM 查看'
      pill.addEventListener('click', (e) => {
        e.preventDefault()
        e.stopPropagation()
        void sendRuntime({ type: 'OPEN_LMM_MOVIE', movieId: item.movieId, code: detail.code })
      })
    }
    pill.appendChild(meta)
    banner.appendChild(pill)
  } else if (item.status === 'deleted') {
    const pill = document.createElement('span')
    pill.className = 'lmm-ext-s3-pill'
    pill.title = formatDeletedTooltip(item)

    const dot = document.createElement('span')
    dot.className = 'lmm-ext-dot lmm-ext-dot-deleted'
    pill.appendChild(dot)
    pill.appendChild(document.createTextNode('已删除'))

    const parts: string[] = []
    if (item.deletedAt) parts.push(item.deletedAt.slice(0, 10))
    if (item.lastRating && item.lastRating > 0) parts.push(`${item.lastRating}★`)
    if (item.reason) parts.push(item.reason)
    if (parts.length > 0) {
      const meta = document.createElement('span')
      meta.className = 'lmm-ext-s3-meta'
      meta.textContent = parts.join(' · ')
      pill.appendChild(meta)
    }
    banner.appendChild(pill)
  } else if (noteExpanded) {
    const pill = document.createElement('span')
    pill.className = 'lmm-ext-s3-pill lmm-ext-s3-editing'

    const dot = document.createElement('span')
    dot.className = 'lmm-ext-dot lmm-ext-dot-unowned'
    pill.appendChild(dot)

    const noteInput = document.createElement('input')
    noteInput.type = 'text'
    noteInput.className = 'lmm-ext-s3-input'
    noteInput.placeholder = '可选备注（如：不合口味）'
    noteInput.maxLength = 60
    pill.appendChild(noteInput)

    const confirmBtn = document.createElement('button')
    confirmBtn.type = 'button'
    confirmBtn.className = 'lmm-ext-s3-action lmm-ext-s3-action-ok'
    confirmBtn.textContent = '确定'
    const submitDeleted = async () => {
      confirmBtn.disabled = true
      confirmBtn.textContent = '记录中…'
      try {
        const reply = await sendRuntime<{ ok: boolean; error?: string }>({
          type: 'ADD_DELETED_HISTORY',
          payload: {
            code: detail.code,
            title: detail.title,
            actors: detail.actors,
            reason: noteInput.value.trim() || '浏览器插件手动标记',
          },
        })
        if (!reply?.ok) throw new Error(reply?.error || '写入失败')
        const updated: CodeCheckItem = {
          inputCode: detail.code,
          normalizedCode: detail.code,
          status: 'deleted',
          deletedAt: new Date().toISOString(),
          reason: noteInput.value.trim() || '浏览器插件手动标记',
        }
        statusByCode.set(detail.code.toUpperCase(), updated)
        renderDetailBanner(detail, updated, false)
      } catch (err) {
        confirmBtn.disabled = false
        confirmBtn.textContent = '确定'
        noteInput.placeholder = err instanceof Error ? err.message : '写入失败'
      }
    }
    confirmBtn.addEventListener('click', (e) => {
      e.preventDefault()
      e.stopPropagation()
      void submitDeleted()
    })
    noteInput.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault()
        void submitDeleted()
      } else if (e.key === 'Escape') {
        e.preventDefault()
        renderDetailBanner(detail, item, false)
      }
    })
    pill.appendChild(confirmBtn)

    const cancelBtn = document.createElement('button')
    cancelBtn.type = 'button'
    cancelBtn.className = 'lmm-ext-s3-action'
    cancelBtn.textContent = '×'
    cancelBtn.title = '取消'
    cancelBtn.addEventListener('click', (e) => {
      e.preventDefault()
      e.stopPropagation()
      renderDetailBanner(detail, item, false)
    })
    pill.appendChild(cancelBtn)

    banner.appendChild(pill)
    window.setTimeout(() => noteInput.focus(), 0)
  } else {
    const pill = document.createElement('span')
    pill.className = 'lmm-ext-s3-pill'
    const dot = document.createElement('span')
    dot.className = 'lmm-ext-dot lmm-ext-dot-unowned'
    pill.appendChild(dot)
    pill.appendChild(document.createTextNode('未入库'))
    banner.appendChild(pill)

    const addBtn = document.createElement('button')
    addBtn.type = 'button'
    addBtn.className = 'lmm-ext-s3-action'
    addBtn.textContent = '+ 记入已删除'
    addBtn.addEventListener('click', (e) => {
      e.preventDefault()
      e.stopPropagation()
      renderDetailBanner(detail, item, true)
    })
    banner.appendChild(addBtn)
  }

  host.appendChild(banner)
  const syncPos = () => alignDetailOverlay(banner, host, detail.coverMediaEl)
  syncPos()
  if (detail.coverMediaEl instanceof HTMLImageElement && !detail.coverMediaEl.complete) {
    detail.coverMediaEl.addEventListener('load', syncPos, { once: true })
  }
  detailResizeHandler = syncPos
  window.addEventListener('resize', syncPos)
}

function renderFloatingBar(errorMessage?: string) {
  if (!currentConfig || !currentConfig.showFloatingBar) {
    document.getElementById(FLOATING_BAR_ID)?.remove()
    return
  }
  const cards = findMovieCards()
  if (cards.length === 0 && !errorMessage) {
    document.getElementById(FLOATING_BAR_ID)?.remove()
    return
  }

  let bar = document.getElementById(FLOATING_BAR_ID)
  if (!bar) {
    bar = document.createElement('div')
    bar.id = FLOATING_BAR_ID
    bar.className = 'lmm-ext-floating-bar'
    document.body.appendChild(bar)
  }

  const collapsed = currentConfig.floatingBarCollapsed
  bar.classList.toggle('is-collapsed', collapsed)
  bar.innerHTML = ''

  if (collapsed) {
    const expandBtn = document.createElement('button')
    expandBtn.type = 'button'
    expandBtn.className = 'lmm-ext-fb-chip lmm-ext-fb-brand'
    expandBtn.title = '展开 LMM 列表控制条'
    expandBtn.textContent = `LMM · ${lastStats.owned}入/${lastStats.deleted}删`
    expandBtn.addEventListener('click', () => {
      void updateDisplayPatch({ floatingBarCollapsed: false })
    })
    bar.appendChild(expandBtn)
    return
  }

  const brand = document.createElement('span')
  brand.className = 'lmm-ext-fb-title'
  brand.textContent = 'LMM'
  bar.appendChild(brand)

  if (errorMessage) {
    const errEl = document.createElement('span')
    errEl.className = 'lmm-ext-fb-error'
    errEl.textContent = errorMessage
    bar.appendChild(errEl)
  } else {
    const summary = document.createElement('span')
    summary.className = 'lmm-ext-fb-stats'
    summary.textContent = `已入库 ${lastStats.owned} · 已删 ${lastStats.deleted} · 未入库 ${lastStats.notOwned}`
    bar.appendChild(summary)

    const hideOwnedBtn = document.createElement('button')
    hideOwnedBtn.type = 'button'
    hideOwnedBtn.className = `lmm-ext-fb-btn ${currentConfig.hideOwned ? 'is-active' : ''}`
    hideOwnedBtn.textContent = currentConfig.hideOwned ? '已隐入库' : '隐藏已入库'
    hideOwnedBtn.addEventListener('click', () => {
      void updateDisplayPatch({ hideOwned: !currentConfig!.hideOwned })
    })
    bar.appendChild(hideOwnedBtn)

    const hideDeletedBtn = document.createElement('button')
    hideDeletedBtn.type = 'button'
    hideDeletedBtn.className = `lmm-ext-fb-btn ${currentConfig.hideDeleted ? 'is-active' : ''}`
    hideDeletedBtn.textContent = currentConfig.hideDeleted ? '已隐已删' : '隐藏已删'
    hideDeletedBtn.addEventListener('click', () => {
      void updateDisplayPatch({ hideDeleted: !currentConfig!.hideDeleted })
    })
    bar.appendChild(hideDeletedBtn)
  }

  const collapseBtn = document.createElement('button')
  collapseBtn.type = 'button'
  collapseBtn.className = 'lmm-ext-fb-collapse'
  collapseBtn.title = '收起控制条'
  collapseBtn.textContent = '×'
  collapseBtn.addEventListener('click', () => {
    void updateDisplayPatch({ floatingBarCollapsed: true })
  })
  bar.appendChild(collapseBtn)
}

async function updateDisplayPatch(patch: Partial<ExtensionConfig>) {
  const reply = await sendRuntime<{ ok: boolean; config?: ExtensionConfig }>({
    type: 'SAVE_CONFIG',
    patch,
  })
  if (reply?.ok && reply.config) {
    currentConfig = reply.config
    applyRootDisplayAttrs(reply.config)
    renderFloatingBar()
  }
}

async function scanPage(bypassCache = false) {
  if (!currentConfig || !active) return
  applyRootDisplayAttrs(currentConfig)

  const cards = findMovieCards()
  const detail = extractDetailPageInfo()

  const cardPairs: Array<{ el: HTMLElement; code: string }> = []
  const codes = new Set<string>()
  for (const card of cards) {
    const code = extractCardCode(card)
    if (!code) continue
    cardPairs.push({ el: card, code })
    codes.add(code)
  }
  if (detail) codes.add(detail.code)

  if (codes.size === 0) return

  if (!currentConfig.serverUrl || !currentConfig.token) {
    renderFloatingBar('未连接 LMM（请在设置页一键连接）')
    return
  }

  try {
    const reply = await sendRuntime<CheckCodesReply>({
      type: 'CHECK_CODES',
      codes: [...codes],
      bypassCache,
    })
    if (!reply?.ok || !reply.result) {
      renderFloatingBar(reply?.error || '查询 LMM 失败')
      return
    }
    for (const item of reply.result.items) {
      statusByCode.set(item.inputCode.toUpperCase(), item)
      if (item.normalizedCode) statusByCode.set(item.normalizedCode.toUpperCase(), item)
    }

    let owned = 0
    let deleted = 0
    let notOwned = 0
    for (const { el, code } of cardPairs) {
      const item = statusByCode.get(code.toUpperCase()) ?? {
        inputCode: code,
        normalizedCode: code,
        status: 'not_owned' as const,
      }
      renderCardOverlay(el, code, item)
      if (item.status === 'owned') owned++
      else if (item.status === 'deleted') deleted++
      else notOwned++
    }
    lastStats = { owned, deleted, notOwned, total: cardPairs.length }

    if (detail) {
      const detailItem = statusByCode.get(detail.code.toUpperCase()) ?? {
        inputCode: detail.code,
        normalizedCode: detail.code,
        status: 'not_owned' as const,
      }
      renderDetailBanner(detail, detailItem)
    }

    renderFloatingBar()
  } catch (err) {
    renderFloatingBar(err instanceof Error ? err.message : '连接异常')
  }
}

function scheduleScan() {
  if (scanTimer !== null) window.clearTimeout(scanTimer)
  scanTimer = window.setTimeout(() => {
    scanTimer = null
    void scanPage(false)
  }, 260)
}

function startObserver() {
  if (observer) return
  observer = new MutationObserver((mutations) => {
    for (const m of mutations) {
      for (const node of Array.from(m.addedNodes)) {
        if (!(node instanceof HTMLElement)) continue
        if (node.id === FLOATING_BAR_ID || node.id === DETAIL_BANNER_ID || node.classList.contains('lmm-ext-badge-bar')) {
          continue
        }
        if (node.matches?.('.item, a.movie-box') || node.querySelector?.('a.movie-box')) {
          scheduleScan()
          return
        }
      }
    }
  })
  observer.observe(document.body, { childList: true, subtree: true })
}

async function init(forceRescan = false) {
  try {
    const reply = await sendRuntime<GetConfigReply>({ type: 'GET_CONFIG' })
    if (!reply?.ok || !reply.config) return
    currentConfig = reply.config
    if (!shouldActivateOnPage(currentConfig)) return
    active = true
    applyRootDisplayAttrs(currentConfig)
    startObserver()
    await scanPage(forceRescan)
  } catch {
    // Silent on pages where runtime is unavailable
  }
}

chrome.storage?.onChanged?.addListener((changes, area) => {
  if (area !== 'local' || !changes[CONFIG_STORAGE_KEY]) return
  const next = changes[CONFIG_STORAGE_KEY].newValue as ExtensionConfig | undefined
  if (!next) return
  const serverChanged = currentConfig?.serverUrl !== next.serverUrl || currentConfig?.token !== next.token
  currentConfig = next
  if (!active && shouldActivateOnPage(next)) {
    active = true
    startObserver()
    void scanPage(true)
    return
  }
  if (!active) return
  applyRootDisplayAttrs(next)
  renderFloatingBar()
  if (serverChanged) {
    void scanPage(true)
  }
})

chrome.runtime?.onMessage?.addListener((message: { type?: string }, _sender, sendResponse) => {
  if (message?.type === 'LMM_RESCAN_PAGE') {
    void init(true).then(() => sendResponse({ ok: true }))
    return true
  }
  return false
})

void init(false)
