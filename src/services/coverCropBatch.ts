import type { CoverCrop } from '@/types/media'
import { bridge } from '@/services/bridge'

const MAX_RESOLVED = 1000
const resolved = new Map<number, CoverCrop>()
type Waiter = { resolve: (value: CoverCrop) => void; reject: (reason: unknown) => void }

function setResolvedCrop(movieId: number, value: CoverCrop) {
  resolved.delete(movieId)
  resolved.set(movieId, value)
  while (resolved.size > MAX_RESOLVED) {
    const oldest = resolved.keys().next().value
    if (oldest === undefined) break
    resolved.delete(oldest)
  }
}

export function clearCoverCropCache() {
  resolved.clear()
}

export function getCachedCoverCrop(movieId: number): CoverCrop | undefined {
  return resolved.get(movieId)
}

export function invalidateCoverCropForMovie(movieId: number) {
  resolved.delete(movieId)
}

if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
  window.addEventListener('lmm:movie-wall-display-updated', clearCoverCropCache)
  window.addEventListener('lmm:runtime-changed', clearCoverCropCache)
  window.addEventListener('lmm:cover-display-updated', (event: Event) => {
    const movieId = (event as CustomEvent<number>).detail
    if (typeof movieId === 'number' && movieId > 0) resolved.delete(movieId)
    else clearCoverCropCache()
  })
}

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
        setResolvedCrop(id, value)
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

export type CoverCropUpdateDetail = number | { movieId: number; crop?: CoverCrop }
const cropUpdateListeners = new Map<number, Set<(crop?: CoverCrop) => void>>()
let cropEventAttached = false

function handleCoverCropEvent(event: Event) {
  const detail = (event as CustomEvent<CoverCropUpdateDetail>).detail
  const movieId = typeof detail === 'number' ? detail : detail?.movieId
  const crop = typeof detail === 'number' ? undefined : detail?.crop
  if (!movieId) return
  if (crop) setResolvedCrop(movieId, crop)
  else resolved.delete(movieId)
  const callbacks = cropUpdateListeners.get(movieId)
  if (!callbacks) return
  for (const callback of callbacks) callback(crop)
}

export function subscribeCoverCropUpdate(movieId: number, callback: (crop?: CoverCrop) => void): () => void {
  if (typeof window !== 'undefined' && typeof window.addEventListener === 'function' && !cropEventAttached) {
    window.addEventListener('lmm:cover-crop-updated', handleCoverCropEvent)
    cropEventAttached = true
  }
  let set = cropUpdateListeners.get(movieId)
  if (!set) { set = new Set(); cropUpdateListeners.set(movieId, set) }
  set.add(callback)
  return () => {
    const current = cropUpdateListeners.get(movieId)
    if (!current) return
    current.delete(callback)
    if (current.size === 0) cropUpdateListeners.delete(movieId)
  }
}
