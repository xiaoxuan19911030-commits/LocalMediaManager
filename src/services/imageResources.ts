import { bridge, serverOrigin } from '@/services/bridge'
import { normalizeWebAssetUrl } from '@/services/clientPlatform'
import { createOneShotRetry, ImageTicketUrlCache } from '@/services/imageTicketCache'
import { useCallback, useEffect, useRef, useState } from 'react'

export type ImageResourceType = 'movie' | 'asset' | 'actor'
export interface ImageResource { type: ImageResourceType; id: number; path: string }

const cache = new ImageTicketUrlCache(15_000, 1000)
const inflight = new Map<string, Promise<string>>()
const inflightPrefetch = new Map<string, Promise<void>>()
const prefetchedTickets = new Map<string, { token: string; expiresAt: number }>()
const noImageActors = new Map<string, number>()
const missingActorRetryMs = 30_000
const maxPrefetchedTickets = 1000

function setPrefetchedTicket(key: string, value: { token: string; expiresAt: number }) {
  prefetchedTickets.delete(key)
  prefetchedTickets.set(key, value)
  while (prefetchedTickets.size > maxPrefetchedTickets) {
    const oldest = prefetchedTickets.keys().next().value
    if (oldest === undefined) break
    prefetchedTickets.delete(oldest)
  }
}

function ticketlessPath(path: string) {
  return path.replace(/([?&])ticket=[^&]*&?/i, '$1').replace(/[?&]$/, '')
}

function resourceCacheKey(resource: ImageResource) {
  return `${serverOrigin()}:${resource.type}:${resource.id}:${ticketlessPath(resource.path)}`
}

function ticketUrl(resource: ImageResource, token: string) {
  const path = ticketlessPath(resource.path)
  const separator = path.includes('?') ? '&' : '?'
  return `${path.startsWith('http') ? '' : serverOrigin()}${path}${separator}ticket=${encodeURIComponent(token)}`
}

export async function prefetchMovieImageTickets(ids: number[]) {
  const now = Date.now()
  const unique = [...new Set(ids.filter(id => Number.isInteger(id) && id > 0))].slice(0, 96)
  const missing = unique.filter(id => {
    const key = `movie:${id}`
    const existing = prefetchedTickets.get(key)
    if (existing && existing.expiresAt > now + 15_000) return false
    if (existing) prefetchedTickets.delete(key)
    return !inflightPrefetch.has(key)
  })
  if (missing.length === 0) return
  const batchPromise = (async () => {
    try {
      const values = await bridge.movieImageTickets(missing)
      for (const id of missing) {
        const ticket = values[String(id)]
        if (!ticket?.token || !ticket.expiresAt) continue
        setPrefetchedTicket(`movie:${id}`, { token: ticket.token, expiresAt: Date.parse(ticket.expiresAt) })
      }
    } catch {
      // Individual resolution remains the fallback when the batch prefetch fails.
    }
  })()
  for (const id of missing) inflightPrefetch.set(`movie:${id}`, batchPromise)
  try { await batchPromise } finally {
    for (const id of missing) {
      if (inflightPrefetch.get(`movie:${id}`) === batchPromise) inflightPrefetch.delete(`movie:${id}`)
    }
  }
}

export function imageResourceFromUrl(src?: string): ImageResource | undefined {
  src = normalizeWebAssetUrl(src)
  if (!src) return undefined
  let url: URL
  try { url = new URL(src, serverOrigin()) } catch { return undefined }
  const basePath = new URL(serverOrigin(), typeof window === 'undefined' ? 'http://localhost' : window.location.origin).pathname.replace(/\/$/, '')
  const resourcePath = basePath && url.pathname.startsWith(`${basePath}/`) ? url.pathname.slice(basePath.length) : url.pathname
  const patterns: Array<[RegExp, ImageResourceType]> = [
    [/^\/api\/images\/(\d+)\/primary$/, 'movie'],
    [/^\/api\/image-assets\/(\d+)\/content$/, 'asset'],
    [/^\/api\/actors\/(\d+)\/image$/, 'actor'],
  ]
  for (const [pattern, type] of patterns) {
    const match = resourcePath.match(pattern)
    if (match) return { type, id: Number(match[1]), path: `${resourcePath}${url.search}` }
  }
  return undefined
}

export async function resolveImageResource(resource: ImageResource, force = false) {
  const key = resourceCacheKey(resource)
  if (resource.type === 'actor' && !force) {
    const retryAt = noImageActors.get(key)
    if (retryAt && retryAt > Date.now()) throw new Error('演员没有图片。')
    if (retryAt) noImageActors.delete(key)
  }
  const cached = cache.get(key)
  if (!force && cached) return cached
  const prefetchKey = `${resource.type}:${resource.id}`
  const consumePrefetched = () => {
    const prefetched = prefetchedTickets.get(prefetchKey)
    if (!prefetched) return undefined
    if (prefetched.expiresAt > Date.now() + 5_000) {
      const url = ticketUrl(resource, prefetched.token)
      cache.set(key, { url, expiresAt: prefetched.expiresAt })
      return url
    }
    prefetchedTickets.delete(prefetchKey)
    return undefined
  }
  if (!force) {
    const ready = consumePrefetched()
    if (ready) return ready
  }
  const active = !force ? inflight.get(key) : undefined
  if (active) return active
  const request = (async () => {
    if (!force) {
      const pendingBatch = inflightPrefetch.get(prefetchKey)
      if (pendingBatch) {
        await pendingBatch
        const batchReady = consumePrefetched()
        if (batchReady) return batchReady
      }
    }
    const ticket = await bridge.imageTicket(resource.type, resource.id)
    if (resource.type === 'actor' && ticket.hasImage === false) {
      noImageActors.set(key, Date.now() + missingActorRetryMs)
      throw new Error('演员没有图片。')
    }
    if (!ticket.token || !ticket.expiresAt) throw new Error('图片凭证缺失。')
    const url = ticketUrl(resource, ticket.token)
    cache.set(key, { url, expiresAt: Date.parse(ticket.expiresAt) })
    return url
  })()
  inflight.set(key, request)
  try { return await request } finally { if (inflight.get(key) === request) inflight.delete(key) }
}

export function invalidateImageResource(resource: ImageResource) { const key = resourceCacheKey(resource); cache.delete(key); prefetchedTickets.delete(`${resource.type}:${resource.id}`); if (resource.type === 'actor') noImageActors.delete(key) }
export function clearImageResourceCache() { cache.clear(); prefetchedTickets.clear(); noImageActors.clear() }

export function useResolvedImageResource(src?: string) {
  src = normalizeWebAssetUrl(src)
  const [url, setUrl] = useState<string | undefined>(() => imageResourceFromUrl(src) ? undefined : src)
  const retry = useRef(createOneShotRetry())
  useEffect(() => {
    let active = true
    retry.current = createOneShotRetry()
    const resource = imageResourceFromUrl(src)
    if (!resource) { setUrl(src); return () => { active = false } }
    resolveImageResource(resource).then(value => { if (active) setUrl(value) }).catch(() => { if (active) setUrl(undefined) })
    return () => { active = false }
  }, [src])
  const retryOnce = useCallback(async () => {
    const resource = imageResourceFromUrl(src)
    if (!resource) return false
    try { return await retry.current.run(async () => {
      invalidateImageResource(resource)
      setUrl(await resolveImageResource(resource, true))
    }) } catch { setUrl(undefined); return false }
  }, [src])
  return { url, retryOnce }
}

export function useResolvedImageUrl(src?: string) { return useResolvedImageResource(src).url }
