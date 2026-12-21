import type { FrontendErrorEntry } from '@/types/settings'

const MAX_ENTRIES = 100
const STORAGE_KEY = 'lmm.frontendErrorBuffer.v1'
const buffer: FrontendErrorEntry[] = []
let installed = false

function loadPersistedBuffer() {
  if (typeof window === 'undefined') return
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY)
    if (!raw) return
    const parsed = JSON.parse(raw)
    if (!Array.isArray(parsed)) return
    for (const entry of parsed.slice(-MAX_ENTRIES)) {
      if (entry && typeof entry.message === 'string' && typeof entry.type === 'string') {
        buffer.push({
          timestamp: typeof entry.timestamp === 'string' ? entry.timestamp : new Date().toISOString(),
          type: entry.type,
          message: redactString(entry.message) || '(empty error)',
          route: typeof entry.route === 'string' ? entry.route : '',
          viewport: typeof entry.viewport === 'string' ? entry.viewport : '',
          url: typeof entry.url === 'string' ? redactString(entry.url) : undefined,
          status: typeof entry.status === 'number' ? entry.status : undefined,
        })
      }
    }
  } catch {
    // Ignore storage read/parse failures
  }
}

function persistBuffer() {
  if (typeof window === 'undefined') return
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(buffer.slice(-MAX_ENTRIES)))
  } catch {
    // Ignore storage quota/security errors
  }
}

function redactString(value?: string): string {
  if (!value) return ''
  return value
    .replace(/([?&](?:token|sign|signature|auth|key|raw_url|access_token|ticket|password|secret|api_key)=)[^&\s]+/gi, '$1<redacted>')
    .replace(/(bearer\s+|token=|password=|secret=|api[_-]?key=|javinizer_session=)[^\s;&]+/gi, '$1<redacted>')
    .slice(0, 600)
}

function currentRoute(): string {
  if (typeof window === 'undefined') return ''
  return (window.location.hash || window.location.pathname || '/').split('?')[0]
}

function currentViewport(): string {
  if (typeof window === 'undefined') return ''
  return `${window.innerWidth}x${window.innerHeight}`
}

export function recordFrontendError(entry: Omit<FrontendErrorEntry, 'timestamp' | 'route' | 'viewport'> & {
  timestamp?: string
  route?: string
  viewport?: string
}) {
  const item: FrontendErrorEntry = {
    timestamp: entry.timestamp ?? new Date().toISOString(),
    type: entry.type,
    message: redactString(entry.message) || '(empty error)',
    route: entry.route ?? currentRoute(),
    viewport: entry.viewport ?? currentViewport(),
    url: entry.url ? redactString(entry.url) : undefined,
    status: entry.status,
  }
  buffer.push(item)
  if (buffer.length > MAX_ENTRIES) {
    buffer.splice(0, buffer.length - MAX_ENTRIES)
  }
  persistBuffer()
}

export function getFrontendErrorSnapshot(): FrontendErrorEntry[] {
  return [...buffer]
}

export function clearFrontendErrorBuffer() {
  buffer.length = 0
  if (typeof window !== 'undefined') {
    try {
      window.localStorage.removeItem(STORAGE_KEY)
    } catch {
      // Ignore storage errors
    }
  }
}

export function installFrontendErrorBuffer() {
  if (installed || typeof window === 'undefined') return
  installed = true
  loadPersistedBuffer()

  window.addEventListener('error', (event) => {
    const detail = event.error instanceof Error
      ? `${event.error.name}: ${event.error.message}`
      : (event.message || 'Unknown window error')
    recordFrontendError({
      type: 'window_error',
      message: detail,
      url: event.filename ? `${event.filename}:${event.lineno ?? 0}:${event.colno ?? 0}` : undefined,
    })
  })

  window.addEventListener('unhandledrejection', (event) => {
    const reason = event.reason
    const detail = reason instanceof Error
      ? `${reason.name}: ${reason.message}`
      : typeof reason === 'string'
        ? reason
        : 'Unhandled promise rejection'
    recordFrontendError({
      type: 'unhandled_rejection',
      message: detail,
    })
  })
}
