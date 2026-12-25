/**
 * Lightweight bidirectional handshake content script for LMM pages.
 * Works both on top-level tabs and inside iframes (e.g., fnOS desktop window).
 * Proactively announces presence on injection so already-open LMM tabs detect
 * and auto-pair the extension immediately without requiring F5 refresh.
 * Safely self-disposes across isolated worlds whenever the extension is
 * reloaded or upgraded in-place, preventing "Extension context invalidated".
 */

import type { ExtensionConfig, PairPayload } from '../shared/types'

interface GetConfigReply {
  ok: boolean
  config?: ExtensionConfig
  version?: string
}

interface PairReply {
  ok: boolean
  message?: string
  error?: string
}

const REPLACE_EVENT = 'lmm-ext-handshake-replace'
const instanceId = `${Date.now()}-${Math.random().toString(36).slice(2)}`
let disposed = false

function isRuntimeAlive(): boolean {
  try {
    return !disposed && typeof chrome !== 'undefined' && Boolean(chrome?.runtime?.id)
  } catch {
    return false
  }
}

function postToPage(message: Record<string, unknown>) {
  window.postMessage({ source: 'lmm-ext', ...message }, window.location.origin)
}

function safeSendMessage<T>(payload: Record<string, unknown>, onReply: (reply: T | undefined) => void) {
  if (!isRuntimeAlive()) {
    dispose()
    return
  }
  try {
    chrome.runtime.sendMessage(payload, (reply: T | undefined) => {
      if (!isRuntimeAlive()) {
        dispose()
        return
      }
      try {
        if (chrome.runtime.lastError) return
      } catch {
        dispose()
        return
      }
      onReply(reply)
    })
  } catch {
    // Extension context invalidated during in-place reload/upgrade: silently detach
    dispose()
  }
}

function announceStatus() {
  safeSendMessage<GetConfigReply>({ type: 'GET_CONFIG' }, (reply) => {
    if (!reply?.ok) return
    const cfg = reply.config
    postToPage({
      type: 'LMM_EXT_PONG',
      version: reply.version || '3.7.1',
      paired: Boolean(cfg?.serverUrl && cfg?.token),
      serverUrl: cfg?.serverUrl || '',
    })
  })
}

const onWindowMessage = (event: MessageEvent) => {
  if (!isRuntimeAlive()) {
    dispose()
    return
  }
  if (event.source !== window || event.origin !== window.location.origin) return
  const data = event.data as Record<string, unknown> | null
  if (!data || data.source !== 'lmm-web') return

  if (data.type === 'LMM_EXT_PING') {
    announceStatus()
    return
  }

  if (data.type === 'LMM_EXT_PAIR') {
    const raw = data.payload as Partial<PairPayload> | undefined
    if (!raw || typeof raw.serverUrl !== 'string' || typeof raw.token !== 'string') {
      postToPage({
        type: 'LMM_EXT_PAIR_ACK',
        ok: false,
        message: '配对参数不完整。',
      })
      return
    }
    const payload: PairPayload = {
      serverUrl: raw.serverUrl,
      token: raw.token,
      javBusBaseUrl: typeof raw.javBusBaseUrl === 'string' ? raw.javBusBaseUrl : undefined,
      javBusMirrorUrls: Array.isArray(raw.javBusMirrorUrls)
        ? raw.javBusMirrorUrls.filter((x): x is string => typeof x === 'string')
        : undefined,
    }
    if (!isRuntimeAlive()) {
      dispose()
      return
    }
    try {
      chrome.runtime.sendMessage({ type: 'PAIR_WITH_LMM', payload }, (reply: PairReply | undefined) => {
        if (!isRuntimeAlive()) {
          dispose()
          return
        }
        try {
          if (chrome.runtime.lastError) {
            postToPage({
              type: 'LMM_EXT_PAIR_ACK',
              ok: false,
              message: chrome.runtime.lastError.message || '插件通信异常',
            })
            return
          }
        } catch {
          dispose()
          return
        }
        postToPage({
          type: 'LMM_EXT_PAIR_ACK',
          ok: Boolean(reply?.ok),
          message: reply?.ok ? (reply.message || '配对成功') : (reply?.error || '配对失败'),
        })
      })
    } catch {
      dispose()
    }
  }
}

const onReplace = (event: Event) => {
  const incomingId = (event as CustomEvent<string>).detail
  if (incomingId && incomingId !== instanceId) {
    dispose()
  }
}

function dispose() {
  if (disposed) return
  disposed = true
  window.removeEventListener('message', onWindowMessage)
  window.removeEventListener(REPLACE_EVENT, onReplace)
}

// Notify any older isolated-world instance on this page to detach before binding
window.dispatchEvent(new CustomEvent(REPLACE_EVENT, { detail: instanceId }))
window.addEventListener(REPLACE_EVENT, onReplace)
window.addEventListener('message', onWindowMessage)

// Immediately notify any already-open LMM page right after injection
announceStatus()
