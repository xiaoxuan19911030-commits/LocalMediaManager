export const PERFORMANCE_DIAGNOSTICS_KEY = 'lmm.performanceDiagnostics'

export interface PerformanceEvent {
  operationId?: string
  parentOperationId?: string
  category: string
  action: string
  stage: string
  durationMs: number
  result: string
  itemCount?: number
  extra?: Record<string, string | number | boolean | null | undefined>
}

type EventSink = (events: PerformanceEvent[]) => Promise<unknown>

let sink: EventSink | undefined
let currentOperationId: string | undefined
let currentParentOperationId: string | undefined
let queue: PerformanceEvent[] = []
let flushTimer: number | undefined
let longTaskObserver: PerformanceObserver | undefined
let cachedDiagnosticsEnabled: boolean | undefined

if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
  window.addEventListener('storage', (event) => {
    if (event.key === PERFORMANCE_DIAGNOSTICS_KEY) cachedDiagnosticsEnabled = event.newValue === '1'
  })
}

export function performanceDiagnosticsEnabled() {
  if (cachedDiagnosticsEnabled !== undefined) return cachedDiagnosticsEnabled
  try {
    cachedDiagnosticsEnabled = window.localStorage.getItem(PERFORMANCE_DIAGNOSTICS_KEY) === '1'
    return cachedDiagnosticsEnabled
  } catch {
    cachedDiagnosticsEnabled = false
    return false
  }
}

export function savePerformanceDiagnosticsPreference(enabled: boolean) {
  cachedDiagnosticsEnabled = enabled
  try { window.localStorage.setItem(PERFORMANCE_DIAGNOSTICS_KEY, enabled ? '1' : '0') } catch { /* local preference is best effort */ }
  if (enabled) startBrowserPerformanceObservers()
  else stopBrowserPerformanceObservers()
}

export function configurePerformanceEventSink(next: EventSink) { sink = next }

export function performanceOperationHeaders(): Record<string, string> {
  return currentOperationId ? {
    'X-LMM-Operation-Id': currentOperationId,
    ...(currentParentOperationId ? { 'X-LMM-Parent-Operation-Id': currentParentOperationId } : {}),
  } : {}
}

export function beginPerformanceOperation(category: string, action: string, extra?: PerformanceEvent['extra']) {
  if (!performanceDiagnosticsEnabled()) return { operationId: undefined, complete: () => undefined, event: () => undefined }
  const previous = currentOperationId
  const previousParent = currentParentOperationId
  const operationId = createOperationId()
  currentOperationId = operationId
  currentParentOperationId = previous
  queueMicrotask(() => {
    if (currentOperationId === operationId) {
      currentOperationId = previous
      currentParentOperationId = previousParent
    }
  })
  const started = performance.now()
  let completed = false
  recordPerformanceEvent({ operationId, parentOperationId: previous, category, action, stage: 'USER_ACTION', durationMs: 0, result: 'Started', extra })
  return {
    operationId,
    event: (stage: string, durationMs = performance.now() - started, result = 'Success', itemCount?: number, eventExtra?: PerformanceEvent['extra']) =>
      recordPerformanceEvent({ operationId, parentOperationId: previous, category, action, stage, durationMs, result, itemCount, extra: eventExtra }),
    complete: (result = 'Success', itemCount?: number, completeExtra?: PerformanceEvent['extra']) => {
      if (completed) return
      completed = true
      recordPerformanceEvent({ operationId, parentOperationId: previous, category, action, stage: 'UI_COMPLETE', durationMs: performance.now() - started, result, itemCount, extra: completeExtra })
      if (currentOperationId === operationId) {
        currentOperationId = previous
        currentParentOperationId = previousParent
      }
    },
  }
}

export function recordPerformanceEvent(event: PerformanceEvent) {
  if (!performanceDiagnosticsEnabled()) return
  queue.push({ ...event, operationId: event.operationId ?? currentOperationId, parentOperationId: event.parentOperationId ?? currentParentOperationId, extra: sanitizeExtra(event.extra) })
  if (queue.length >= 50) void flushPerformanceEvents()
  else if (flushTimer === undefined) flushTimer = window.setTimeout(() => { flushTimer = undefined; void flushPerformanceEvents() }, 1000)
}

export async function flushPerformanceEvents() {
  if (flushTimer !== undefined) window.clearTimeout(flushTimer)
  flushTimer = undefined
  if (!sink || queue.length === 0) return
  const events = queue.splice(0, 500)
  try { await sink(events) } catch { queue = [...events.slice(-100), ...queue].slice(0, 500) }
}

export function startBrowserPerformanceObservers() {
  if (!performanceDiagnosticsEnabled() || longTaskObserver || typeof PerformanceObserver === 'undefined') return
  try {
    longTaskObserver = new PerformanceObserver(list => {
      for (const entry of list.getEntries()) recordPerformanceEvent({ category: 'Frontend', action: 'MainThread', stage: 'LONG_TASK', durationMs: entry.duration, result: 'Success' })
    })
    longTaskObserver.observe({ type: 'longtask', buffered: true })
  } catch { longTaskObserver = undefined }
}

export function stopBrowserPerformanceObservers() {
  longTaskObserver?.disconnect()
  longTaskObserver = undefined
  if (flushTimer !== undefined) window.clearTimeout(flushTimer)
  flushTimer = undefined
  queue = []
  currentOperationId = undefined
  currentParentOperationId = undefined
}

export function pendingPerformanceEventCount() { return queue.length }

function sanitizeExtra(extra?: PerformanceEvent['extra']) {
  if (!extra) return undefined
  return Object.fromEntries(Object.entries(extra).filter(([key]) => !/authorization|cookie|token|password|secret|api.?key|private.?key/i.test(key)))
}

export function createOperationId() {
  return typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
    ? crypto.randomUUID().replaceAll('-', '')
    : `op-${Date.now()}-${Math.random().toString(16).slice(2)}`
}
