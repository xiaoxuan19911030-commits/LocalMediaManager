import type { CoverCrop } from '@/types/media'
import { bridge } from '@/services/bridge'

const resolved = new Map<number, CoverCrop>()
type Waiter = { resolve: (value: CoverCrop) => void; reject: (reason: unknown) => void }

export interface CoverCropBatchScope {
  coverCropForMovie: (movieId: number) => Promise<CoverCrop>
  cancelPendingCoverCrops: () => void
}

function createAbortError() {
  return new DOMException('CoverCrop request superseded.', 'AbortError')
}

export function createCoverCropScope(): CoverCropBatchScope {
  const pending = new Map<number, Waiter[]>()
  let scheduled = false
  let scheduledTimer: number | undefined
  let activeController: AbortController | undefined
  let generation = 0
  let cancelled = false

  const schedule = () => {
    if (scheduled || activeController || cancelled) return
    scheduled = true
    // IntersectionObserver callbacks for visible cards can arrive in separate
    // tasks. Keep the existing frame-sized window so the first paint produces
    // one request instead of an ever-growing 1,2,3... sequence.
    scheduledTimer = window.setTimeout(flush, 16)
  }

  const flush = () => {
    const runGeneration = generation
    scheduled = false
    scheduledTimer = undefined
    const ids = [...pending.keys()]
    if (ids.length === 0) return
    const controller = new AbortController()
    activeController = controller
    bridge.coverCrops(ids, controller.signal).then(values => {
      if (controller.signal.aborted || runGeneration !== generation) return
      for (const id of ids) {
        const value = values[String(id)] ?? { mode: 'AutoFace', focusX: .5, focusY: .5, manual: false }
        resolved.set(id, value)
        for (const waiter of pending.get(id) ?? []) waiter.resolve(value)
        pending.delete(id)
      }
    }).catch(error => {
      if (controller.signal.aborted || runGeneration !== generation) return
      for (const id of ids) {
        for (const waiter of pending.get(id) ?? []) waiter.reject(error)
        pending.delete(id)
      }
    }).finally(() => {
      // A cancelled generation must not schedule a follow-up flush from its
      // late promise callback or clear state owned by a newer generation.
      if (runGeneration !== generation) return
      if (activeController === controller) activeController = undefined
      if (pending.size > 0 && !scheduled) schedule()
    })
  }

  const coverCropForMovie = (movieId: number): Promise<CoverCrop> => {
    if (cancelled) return Promise.reject(createAbortError())
    const cached = resolved.get(movieId)
    if (cached) return Promise.resolve(cached)
    return new Promise((resolve, reject) => {
      const waiters = pending.get(movieId) ?? []
      waiters.push({ resolve, reject })
      pending.set(movieId, waiters)
      schedule()
    })
  }

  const cancelPendingCoverCrops = () => {
    if (cancelled) return
    cancelled = true
    generation += 1
    if (scheduledTimer !== undefined) window.clearTimeout(scheduledTimer)
    scheduledTimer = undefined
    scheduled = false
    const controller = activeController
    activeController = undefined
    controller?.abort()
    const error = createAbortError()
    for (const waiters of pending.values()) for (const waiter of waiters) waiter.reject(error)
    pending.clear()
  }

  return { coverCropForMovie, cancelPendingCoverCrops }
}

const defaultScope = createCoverCropScope()

export function coverCropForMovie(movieId: number, scope: CoverCropBatchScope = defaultScope): Promise<CoverCrop> {
  return scope.coverCropForMovie(movieId)
}

export function invalidateCoverCrop(movieId: number) { resolved.delete(movieId) }

export function cancelPendingCoverCrops(scope: CoverCropBatchScope = defaultScope) {
  scope.cancelPendingCoverCrops()
}
