import type { CoverCrop } from '@/types/media'
import { bridge } from '@/services/bridge'

const resolved = new Map<number, CoverCrop>()
const pending = new Map<number, { resolve: (value: CoverCrop) => void; reject: (reason: unknown) => void }[]>()
let scheduled = false
let scheduledTimer: number | undefined
let activeController: AbortController | undefined

function flush() {
  scheduled = false
  scheduledTimer = undefined
  const ids = [...pending.keys()]
  if (ids.length === 0) return
  activeController?.abort()
  const controller = new AbortController()
  activeController = controller
  bridge.coverCrops(ids, controller.signal).then(values => {
    if (controller.signal.aborted) return
    for (const id of ids) {
      const value = values[String(id)] ?? { mode: 'AutoFace', focusX: .5, focusY: .5, manual: false }
      resolved.set(id, value)
      for (const waiter of pending.get(id) ?? []) waiter.resolve(value)
      pending.delete(id)
    }
  }).catch(error => {
    if (controller.signal.aborted) return
    for (const id of ids) {
      for (const waiter of pending.get(id) ?? []) waiter.reject(error)
      pending.delete(id)
    }
  }).finally(() => {
    if (activeController === controller) activeController = undefined
    if (pending.size > 0 && !scheduled) {
      scheduled = true
      scheduledTimer = window.setTimeout(flush, 16)
    }
  })
}

export function coverCropForMovie(movieId: number): Promise<CoverCrop> {
  const cached = resolved.get(movieId)
  if (cached) return Promise.resolve(cached)
  return new Promise((resolve, reject) => {
    const waiters = pending.get(movieId) ?? []
    waiters.push({ resolve, reject })
    pending.set(movieId, waiters)
    if (!scheduled) {
      scheduled = true
      // IntersectionObserver callbacks for visible cards can arrive in
      // separate tasks. Keep a short frame-sized window so the first paint
      // produces one request instead of an ever-growing 1,2,3... sequence.
      scheduledTimer = window.setTimeout(flush, 16)
    }
  })
}

export function invalidateCoverCrop(movieId: number) { resolved.delete(movieId) }

export function cancelPendingCoverCrops() {
  if (scheduledTimer !== undefined) window.clearTimeout(scheduledTimer)
  scheduledTimer = undefined
  scheduled = false
  activeController?.abort()
  activeController = undefined
  const error = new DOMException('CoverCrop request superseded.', 'AbortError')
  for (const waiters of pending.values()) for (const waiter of waiters) waiter.reject(error)
  pending.clear()
}
