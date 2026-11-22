import { Box } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { imageResourceFromUrl, invalidateImageResource, resolveImageResource } from '@/services/imageResources'
import { createOneShotRetry } from '@/services/imageTicketCache'
import { createOperationId, performanceDiagnosticsEnabled, recordPerformanceEvent } from '@/services/performanceDiagnostics'
import { normalizeWebAssetUrl } from '@/services/clientPlatform'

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

export function clearImageMemoryCache(url?: string) {
  if (url) memoryCache.delete(url)
  else memoryCache.clear()
}

export function SmartImage({ src, alt, fit = 'cover', eager = false, onError, onLoad, onVisible, bgcolor = 'action.hover', position = '50% 50%' }: { src?: string; alt: string; fit?: 'cover' | 'contain'; eager?: boolean; onError?: () => void; onLoad?: () => void; onVisible?: () => void; bgcolor?: string; position?: string }) {
  const normalizedSrc = normalizeWebAssetUrl(src)
  const ref = useRef<HTMLDivElement | null>(null)
  const callbacks = useRef({ onError, onLoad })
  const [visible, setVisible] = useState(eager)
  const [loaded, setLoaded] = useState(normalizedSrc && !imageResourceFromUrl(normalizedSrc) ? memoryCache.get(normalizedSrc) : undefined)

  useEffect(() => { callbacks.current = { onError, onLoad } }, [onError, onLoad])

  useEffect(() => {
    if (eager) { setVisible(true); onVisible?.(); return }
    const element = ref.current
    if (!element || typeof IntersectionObserver === 'undefined') { setVisible(true); onVisible?.(); return }
    let observer: IntersectionObserver | undefined
    try {
      observer = new IntersectionObserver(([entry]) => {
        if (entry.isIntersecting) {
          setVisible(true)
          onVisible?.()
          observer?.disconnect()
        }
      }, { rootMargin: '220px' })
      observer.observe(element)
    } catch {
      // A broken observer implementation should degrade to eager loading.
      setVisible(true)
      onVisible?.()
    }
    return () => observer?.disconnect()
  }, [eager, onVisible, normalizedSrc])

  useEffect(() => {
    if (!normalizedSrc || !visible) { setLoaded(undefined); return }
    let active = true
    const image = new Image()
    const resource = imageResourceFromUrl(normalizedSrc)
    const cached = resource ? undefined : memoryCache.get(normalizedSrc)
    if (cached) {
      setLoaded(cached)
      recordPerformanceEvent({ category: 'Image', action: 'Load', stage: 'IMAGE_TOTAL', durationMs: 0, result: 'Success', extra: { cache: 'memory', source: normalizedSrc.split('?')[0] } })
      callbacks.current.onLoad?.()
      return
    }
    const startedAt = performance.now()
    let completed = false
    const requestId = performanceDiagnosticsEnabled() ? createOperationId() : undefined
    recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_REQUEST', durationMs: 0, result: 'Started', extra: { source: normalizedSrc.split('?')[0], lazy: !eager } })
    const retry = createOneShotRetry()
    let attempt = 0
    const load = async (force = false) => {
      attempt += 1
      const ticketStartedAt = performance.now()
      try {
        const url = resource ? await resolveImageResource(resource, force) : normalizedSrc
        if (!active) return
        const cachedResolved = memoryCache.get(url)
        if (cachedResolved) {
          setLoaded(cachedResolved)
          completed = true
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
        if (active) {
          completed = true
          recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_TICKET_READY', durationMs: performance.now() - ticketStartedAt, result: 'Error', extra: { attempt, reason: 'TicketResolutionFailed' } })
          callbacks.current.onError?.()
        }
      }
    }
    image.onload = () => {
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
      if (!active) return
      recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_FAILURE', durationMs: performance.now() - startedAt, result: 'Error', extra: { source: normalizedSrc.split('?')[0], reason: 'BrowserImageError-status-unavailable' } })
      if (resource) {
        void retry.run(async () => { invalidateImageResource(resource); await load(true) })
          .then(attempted => { if (!attempted) { completed = true; if (active) callbacks.current.onError?.() } })
          .catch(() => { completed = true; if (active) callbacks.current.onError?.() })
        return
      }
      completed = true
      callbacks.current.onError?.()
    }
    void load()
    return () => {
      active = false
      setLoaded(undefined)
      image.onload = null
      image.onerror = null
      image.removeAttribute('src')
      if (!completed) recordPerformanceEvent({ operationId: requestId, category: 'Image', action: 'Load', stage: 'IMAGE_CANCELLED', durationMs: performance.now() - startedAt, result: 'Cancelled', extra: { source: normalizedSrc.split('?')[0], reason: 'component-unmounted-or-source-changed' } })
    }
  }, [normalizedSrc, visible])

  return <Box ref={ref} sx={{ width: '100%', height: '100%', minWidth: 0, minHeight: 0, overflow: 'hidden', display: 'block', bgcolor }}>
    {loaded && (
      <Box component="img" data-lmm-loaded-image src={loaded} alt={alt} sx={{ width: '100%', height: '100%', objectFit: fit, objectPosition: position, transition: 'object-position .2s ease', display: 'block' }}/>
    )}
  </Box>
}
