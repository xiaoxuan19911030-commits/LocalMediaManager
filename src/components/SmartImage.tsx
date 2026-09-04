import { Box } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { imageResourceFromUrl, invalidateImageResource, resolveImageResource } from '@/services/imageResources'
import { createOneShotRetry } from '@/services/imageTicketCache'

const memoryCache = new Map<string, string>()

export function clearImageMemoryCache(url?: string) {
  if (url) memoryCache.delete(url)
  else memoryCache.clear()
}

export function SmartImage({ src, alt, fit = 'cover', eager = false, onError, onLoad, onVisible, bgcolor = 'action.hover', position = '50% 50%' }: { src?: string; alt: string; fit?: 'cover' | 'contain'; eager?: boolean; onError?: () => void; onLoad?: () => void; onVisible?: () => void; bgcolor?: string; position?: string }) {
  const ref = useRef<HTMLDivElement | null>(null)
  const callbacks = useRef({ onError, onLoad })
  const [visible, setVisible] = useState(eager)
  const [loaded, setLoaded] = useState(src && !imageResourceFromUrl(src) ? memoryCache.get(src) : undefined)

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
  }, [eager, onVisible, src])

  useEffect(() => {
    if (!src || !visible) { setLoaded(undefined); return }
    let active = true
    const image = new Image()
    const resource = imageResourceFromUrl(src)
    const cached = resource ? undefined : memoryCache.get(src)
    if (cached) { setLoaded(cached); callbacks.current.onLoad?.(); return }
    const retry = createOneShotRetry()
    const load = async (force = false) => {
      try { image.src = resource ? await resolveImageResource(resource, force) : src } catch { if (active) callbacks.current.onError?.() }
    }
    image.onload = () => {
      if (active) {
        if (!resource) memoryCache.set(src, image.src)
        setLoaded(image.src)
        try {
          if (window.localStorage.getItem('lmm.performanceDiagnostics') === '1') {
            const timing = performance.getEntriesByName(image.src, 'resource').at(-1) as PerformanceResourceTiming | undefined
            console.info('[LMM perf:image]', image.src.split('?')[0], timing ? `${Math.round(timing.responseStart - timing.startTime)}ms first-byte, ${Math.round(timing.responseEnd - timing.startTime)}ms complete` : 'complete')
          }
        } catch { /* diagnostics must never affect image rendering */ }
        callbacks.current.onLoad?.()
      }
    }
    image.onerror = () => {
      if (!active) return
      if (resource) {
        void retry.run(async () => { invalidateImageResource(resource); await load(true) })
          .then(attempted => { if (!attempted && active) callbacks.current.onError?.() })
          .catch(() => { if (active) callbacks.current.onError?.() })
        return
      }
      callbacks.current.onError?.()
    }
    void load()
    return () => { active = false; setLoaded(undefined) }
  }, [src, visible])

  return <Box ref={ref} sx={{ width: '100%', height: '100%', minWidth: 0, minHeight: 0, overflow: 'hidden', display: 'block', bgcolor }}>
    {loaded && (
      <Box component="img" src={loaded} alt={alt} sx={{ width: '100%', height: '100%', objectFit: fit, objectPosition: position, transition: 'object-position .2s ease', display: 'block' }}/>
    )}
  </Box>
}
