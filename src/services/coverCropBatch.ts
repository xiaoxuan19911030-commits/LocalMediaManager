import type { CoverCrop } from '@/types/media'
import { bridge } from '@/services/bridge'

const resolved = new Map<number, CoverCrop>()
const pending = new Map<number, { resolve: (value: CoverCrop) => void; reject: (reason: unknown) => void }[]>()
let scheduled = false

function flush() {
  scheduled = false
  const ids = [...pending.keys()]
  if (ids.length === 0) return
  bridge.coverCrops(ids).then(values => {
    for (const id of ids) {
      const value = values[String(id)] ?? { mode: 'AutoFace', focusX: .5, focusY: .5, manual: false }
      resolved.set(id, value)
      for (const waiter of pending.get(id) ?? []) waiter.resolve(value)
      pending.delete(id)
    }
  }).catch(error => {
    for (const id of ids) {
      for (const waiter of pending.get(id) ?? []) waiter.reject(error)
      pending.delete(id)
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
    if (!scheduled) { scheduled = true; queueMicrotask(flush) }
  })
}

export function invalidateCoverCrop(movieId: number) { resolved.delete(movieId) }
