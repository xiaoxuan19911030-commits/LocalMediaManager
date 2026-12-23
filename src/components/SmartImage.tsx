import { Box } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { imageResourceFromUrl, invalidateImageResource, peekResolvedImageResource, resolveImageResource } from '@/services/imageResources'
import { createOneShotRetry } from '@/services/imageTicketCache'
import { createOperationId, performanceDiagnosticsEnabled, recordPerformanceEvent } from '@/services/performanceDiagnostics'
import { normalizeWebAssetUrl } from '@/services/clientPlatform'
import { observeNearViewport } from '@/services/sharedIntersectionObserver'

const memoryCache = new Map<string, string>()
const MAX_MEMORY_CACHE = 1000

function rememberImage(url: string) {
  memoryCache.delete(url)
  memoryCache.set(url, url)
  while (memoryCache.size > MAX_MEMORY_CACHE) {
    const oldest = memoryCache.keys().next().value
    if (oldest === undefined) break
    memoryCache.delete(oldest)
  }
}

export function clearImageMemoryCacheForMovie(movieId: number) {
  const fragment = `/api/images/${movieId}/`
  for (const key of Array.from(memoryCache.keys())) {
    if (key.includes(fragment)) memoryCache.delete(key)
  }
}

function peekLoadedImage(normalizedSrc?: string): string | undefined {
  if (!normalizedSrc) return undefined
  const peeked = peekResolvedImageResource(normalizedSrc)
  return peeked ? memoryCache.get(peeked) : undefined
}

export async function prefetchSmartImage(src?: string): Promise<void> {
  const normalizedSrc = normalizeWebAssetUrl(src)
  if (!normalizedSrc || peekLoadedImage(normalizedSrc)) return
  try {
    const resource = imageResourceFromUrl(normalizedSrc)
    const url = resource ? await resolveImageResource(resource) : normalizedSrc
    if (memoryCache.has(url)) return
    await new Promise<void>((resolve) => {
      const img = new Image()
      img.decoding = 'async'
      img.onload = () => {
        rememberImage(img.src || url)
        if (!resource) {
          memoryCache.delete(normalizedSrc)
          memoryCache.set(normalizedSrc, img.src || url)
        }
        resolve()
      }
      img.onerror = () => resolve()
      img.src = url
    })
  } catch {
    // Prefetch is strictly best-effort.
  }
}

const MAX_CONCURRENT_IMAGE_LOADS = 8
let activeImageLoads = 0
const pendingImageLoads: Array<() => void> = []

function acquireImageLoadSlot(priority: boolean, run: () => void): () => void {
  let released = false
  let started = false
  const start = () => {
    if (released || started) return
    started = true
    activeImageLoads += 1
    run()
  }
  if (activeImageLoads < MAX_CONCURRENT_IMAGE_LOADS) {
    start()
  } else if (priority) {
    pendingImageLoads.unshift(start)
  } else {
    pendingImageLoads.push(start)
  }
  return () => {
    if (released) return
    released = true
    if (started) {
      activeImageLoads = Math.max(0, activeImageLoads - 1)
      while (activeImageLoads < MAX_CONCURRENT_IMAGE_LOADS && pendingImageLoads.length > 0) {
        const next = pendingImageLoads.shift()
        next?.()
      }
    } else {
      const idx = pendingImageLoads.indexOf(start)
      if (idx >= 0) pendingImageLoads.splice(idx, 1)
    }
  }
}

export function SmartImage({ src, alt, fit = 'cover', eager = false, fetchPriority, onError, onLoad, onVisible, bgcolor = 'action.hover', position = '50% 50%', animatePosition = false }: { src?: string; alt: string; fit?: 'cover' | 'contain'; eager?: boolean; fetchPriority?: 'high' | 'low' | 'auto'; onError?: () => void; onLoad?: () => void; onVisible?: () => void; bgcolor?: string; position?: string; animatePosition?: boolean }) {
  const normalizedSrc = normalizeWebAssetUrl(src)
  const ref = useRef<HTMLDivElement | null>(null)
  const callbacks = useRef({ onError, onLoad })
  const [visible, setVisible] = useState(() => eager || Boolean(peekLoadedImage(normalizedSrc)))
  const [loaded, setLoaded] = useState<string | undefined>(() => peekLoadedImage(normalizedSrc))

  useEffect(() => { callbacks.current = { onError, onLoad } }, [onError, onLoad])

  useEffect(() => {
    if (eager) { setVisible(true); onVisible?.(); return }
    const element = ref.current
    if (!element) { setVisible(true); onVisible?.(); return }
    return observeNearViewport(element, () => {
      setVisible(true)
      onVisible?.()
    })
  }, [eager, onVisible, normalizedSrc])

  useEffect(() => {
    if (!normalizedSrc) { setLoaded(undefined); return }
    const immediateCached = peekLoadedImage(normalizedSrc)
    // Clear stale previous image immediately when source changes (e.g. next/previous movie),
    // unless the new image is already warm in memoryCache for a seamless 0ms swap.
    setLoaded(current => current === immediateCached ? current : immediateCached)
    if (!visible) return
    let active = true
    const resource = imageResourceFromUrl(normalizedSrc)
    if (immediateCached) {
      recordPerformanceEvent({ category: 'Image', action: 'Load', stage: 'IMAGE_TOTAL', durationMs: 0, result: 'Success', extra: { cache: 'memory', source: normalizedSrc.split('?')[0] } })
      callbacks.current.onLoad?.()
      return
    }
    const image = new Image()
    image.decoding = 'async'
    const startedAt = performance.now()
    let completed = false
    const requestId = performanceDiagnosticsEnabled() ? createOperationId() : undefined
    recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_REQUEST', durationMs: 0, result: 'Started', extra: { source: normalizedSrc.split('?')[0], lazy: !eager } })
    const retry = createOneShotRetry()
    let attempt = 0
    let releaseSlot: () => void = () => undefined
    const load = async (force = false) => {
      attempt += 1
      const ticketStartedAt = performance.now()
      try {
        const url = resource ? await resolveImageResource(resource, force) : normalizedSrc
        if (!active) { releaseSlot(); return }
        const cachedResolved = memoryCache.get(url)
        if (cachedResolved) {
          setLoaded(cachedResolved)
          completed = true
          releaseSlot()
          recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_TOTAL', durationMs: performance.now() - startedAt, result: 'Success', extra: { cache: 'memory-resolved-url', source: normalizedSrc.split('?')[0] } })
          callbacks.current.onLoad?.()
          return
        }
        recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_TICKET_READY', durationMs: performance.now() - ticketStartedAt, result: 'Success', extra: { attempt, ticketSource: resource ? 'ExistingResolver-cache-or-shared-request' : 'NotApplicable', ticketRequestRelationship: 'Unknown' } })
        recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_NETWORK_DISPATCH', durationMs: performance.now() - startedAt, result: 'Started', extra: { source: normalizedSrc.split('?')[0], clientStartedUtcMs: performance.timeOrigin + startedAt, dispatchUtcMs: Date.now(), gatewayNetworkVisibility: 'Unknown' } })
        // Keep the ticket URL stable so browser and Bridge caches can reuse
        // the same response. Diagnostics already carry the operation id.
        image.src = url
      } catch {
        releaseSlot()
        if (active) {
          completed = true
          recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_TICKET_READY', durationMs: performance.now() - ticketStartedAt, result: 'Error', extra: { attempt, reason: 'TicketResolutionFailed' } })
          callbacks.current.onError?.()
        }
      }
    }
    image.onload = () => {
      releaseSlot()
      if (active) {
        completed = true
        rememberImage(image.src)
        if (!resource) {
          memoryCache.delete(normalizedSrc)
          memoryCache.set(normalizedSrc, image.src)
        }
        setLoaded(image.src)
        if (performanceDiagnosticsEnabled()) {
          const decodeStartedAt = performance.now()
          const decode = typeof image.decode === 'function' ? image.decode().catch(() => undefined) : Promise.resolve()
          void decode.then(() => {
            if (!active) return
            recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_DECODE', durationMs: performance.now() - decodeStartedAt, result: 'Success', extra: { source: image.src.split('?')[0], decodeAvailable: typeof image.decode === 'function' } })
          })
          const timing = performance.getEntriesByName(image.src, 'resource').at(-1) as PerformanceResourceTiming | undefined
          const rect = ref.current?.getBoundingClientRect()
          recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_TOTAL', durationMs: performance.now() - startedAt, result: 'Success', extra: {
            fetchStartUtcMs: timing ? performance.timeOrigin + timing.fetchStart : undefined,
            requestStartUtcMs: timing?.requestStart ? performance.timeOrigin + timing.requestStart : undefined,
            responseStartUtcMs: timing?.responseStart ? performance.timeOrigin + timing.responseStart : undefined,
            responseEndUtcMs: timing ? performance.timeOrigin + timing.responseEnd : undefined,
            timingVisibility: timing?.requestStart ? 'BrowserResourceTiming' : 'Unavailable', gatewayNetworkVisibility: 'Unknown', clockAlignment: 'NotVerified',
            source: image.src.split('?')[0], cache: timing ? (timing.transferSize === 0 ? 'browser' : 'network') : 'Unavailable',
            transferBytes: timing ? timing.transferSize : undefined, responseBytes: timing?.decodedBodySize, naturalWidth: image.naturalWidth, naturalHeight: image.naturalHeight,
            displayWidth: Math.round(rect?.width ?? 0), displayHeight: Math.round(rect?.height ?? 0), lazy: !eager,
          } })
          requestAnimationFrame(() => {
            if (active) recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_DISPLAY', durationMs: performance.now() - startedAt, result: 'Success', extra: { source: image.src.split('?')[0], displayTiming: 'requestAnimationFrame-after-state' } })
          })
        }
        callbacks.current.onLoad?.()
      }
    }
    image.onerror = () => {
      if (!active) { releaseSlot(); return }
      recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_FAILURE', durationMs: performance.now() - startedAt, result: 'Error', extra: { source: normalizedSrc.split('?')[0], reason: 'BrowserImageError-status-unavailable' } })
      if (resource) {
        void retry.run(async () => { invalidateImageResource(resource); await load(true) })
          .then(attempted => { if (!attempted) { completed = true; releaseSlot(); if (active) callbacks.current.onError?.() } })
          .catch(() => { completed = true; releaseSlot(); if (active) callbacks.current.onError?.() })
        return
      }
      completed = true
      releaseSlot()
      callbacks.current.onError?.()
    }
    releaseSlot = acquireImageLoadSlot(eager || fetchPriority === 'high', () => {
      if (active) void load()
      else releaseSlot()
    })
    return () => {
      active = false
      releaseSlot()
      image.onload = null
      image.onerror = null
      image.removeAttribute('src')
      if (!completed) recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_CANCELLED', durationMs: performance.now() - startedAt, result: 'Cancelled', extra: { source: normalizedSrc.split('?')[0], reason: 'component-unmounted-or-source-changed' } })
    }
  }, [normalizedSrc, visible])

  return <Box ref={ref} sx={{ width: '100%', height: '100%', minWidth: 0, minHeight: 0, overflow: 'hidden', display: 'block', bgcolor }}>
    {loaded && (
      <Box component="img" data-lmm-loaded-image decoding="async" fetchPriority={fetchPriority} src={loaded} alt={alt} sx={{ width: '100%', height: '100%', objectFit: fit, objectPosition: position, ...(animatePosition ? { transition: 'object-position .2s ease' } : {}), display: 'block' }}/>
    )}
  </Box>
}
