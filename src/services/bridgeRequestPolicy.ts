export function isSingleMovieUserStatePath(path: string): boolean {
  return /^\/api\/videos\/\d+\/state(?:$|\?)/.test(path)
}

export function isUserStateOrPlaybackPath(path: string): boolean {
  return isSingleMovieUserStatePath(path)
    || path.includes('/user-state')
    || path.includes('/playback')
}

interface AbortableInFlightEntry {
  controller: AbortController
  promise: Promise<unknown>
  subscribers: number
  settled: boolean
  epoch: number
}

function createAbortError(reason?: unknown): DOMException | unknown {
  if (reason !== undefined) return reason
  return new DOMException('The operation was aborted.', 'AbortError')
}

export function createAbortableResponseCache(maxEntries = 96) {
  const responseCache = new Map<string, { value: unknown; expiresAt: number }>()
  const inFlightAbortable = new Map<string, AbortableInFlightEntry>()
  let cacheEpoch = 0

  function store(cacheKey: string, value: unknown, ttlMs: number) {
    responseCache.delete(cacheKey)
    responseCache.set(cacheKey, { value, expiresAt: Date.now() + ttlMs })
    while (responseCache.size > maxEntries) {
      const oldest = responseCache.keys().next().value
      if (oldest === undefined) break
      responseCache.delete(oldest)
    }
  }

  function getOrFetch<T>(
    cacheKey: string,
    ttlMs: number,
    loader: (signal: AbortSignal) => Promise<T>,
    externalSignal?: AbortSignal,
  ): Promise<T> {
    if (externalSignal?.aborted) {
      return Promise.reject(createAbortError(externalSignal.reason))
    }

    const hit = responseCache.get(cacheKey)
    if (hit && hit.expiresAt > Date.now()) {
      responseCache.delete(cacheKey)
      responseCache.set(cacheKey, hit)
      return Promise.resolve(hit.value as T)
    }
    if (hit) responseCache.delete(cacheKey)

    let existing = inFlightAbortable.get(cacheKey)
    if (!existing || existing.epoch !== cacheEpoch || existing.controller.signal.aborted) {
      const controller = new AbortController()
      const startEpoch = cacheEpoch
      const created: AbortableInFlightEntry = {
        controller,
        promise: Promise.resolve(),
        subscribers: 0,
        settled: false,
        epoch: startEpoch,
      }
      created.promise = (async () => loader(controller.signal))().then(
        (value) => {
          created.settled = true
          if (inFlightAbortable.get(cacheKey) === created) inFlightAbortable.delete(cacheKey)
          if (cacheEpoch === startEpoch) store(cacheKey, value, ttlMs)
          return value
        },
        (error) => {
          created.settled = true
          if (inFlightAbortable.get(cacheKey) === created) inFlightAbortable.delete(cacheKey)
          throw error
        },
      )
      inFlightAbortable.set(cacheKey, created)
      existing = created
    }

    const entry = existing
    entry.subscribers += 1

    return new Promise<T>((resolve, reject) => {
      let finished = false
      const cleanup = () => {
        externalSignal?.removeEventListener('abort', onAbort)
      }
      const onAbort = () => {
        if (finished) return
        finished = true
        cleanup()
        entry.subscribers = Math.max(0, entry.subscribers - 1)
        reject(createAbortError(externalSignal?.reason))
        // Defer abort to a microtask so synchronous effect cleanup + mount/load
        // for the same key (e.g., prefetch-to-page navigation) reuses the HTTP call.
        queueMicrotask(() => {
          if (entry.subscribers <= 0 && !entry.settled) {
            if (inFlightAbortable.get(cacheKey) === entry) inFlightAbortable.delete(cacheKey)
            entry.controller.abort()
          }
        })
      }
      externalSignal?.addEventListener('abort', onAbort, { once: true })
      entry.promise.then(
        (value) => {
          if (finished) return
          finished = true
          cleanup()
          entry.subscribers = Math.max(0, entry.subscribers - 1)
          resolve(value as T)
        },
        (reason) => {
          if (finished) return
          finished = true
          cleanup()
          entry.subscribers = Math.max(0, entry.subscribers - 1)
          reject(reason)
        },
      )
    })
  }

  function invalidate(prefix?: string) {
    cacheEpoch += 1
    if (!prefix) {
      responseCache.clear()
      inFlightAbortable.clear()
      return
    }
    for (const key of Array.from(responseCache.keys())) {
      if (key.startsWith(prefix) || key.includes(`|${prefix}`)) responseCache.delete(key)
    }
    for (const key of Array.from(inFlightAbortable.keys())) {
      if (key.startsWith(prefix) || key.includes(`|${prefix}`)) inFlightAbortable.delete(key)
    }
  }

  return {
    getOrFetch,
    invalidate,
    size: () => responseCache.size,
  }
}
