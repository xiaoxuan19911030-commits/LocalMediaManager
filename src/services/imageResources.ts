import { bridge, serverOrigin } from '@/services/bridge'
import { normalizeWebAssetUrl } from '@/services/clientPlatform'
import { createOneShotRetry, ImageTicketUrlCache } from '@/services/imageTicketCache'
import { useCallback, useEffect, useRef, useState } from 'react'

export type ImageResourceType = 'movie' | 'asset' | 'actor'
export interface ImageResource { type: ImageResourceType; id: number; path: string }

const cache = new ImageTicketUrlCache(15_000)
const inflight = new Map<string, Promise<string>>()
const prefetchedTickets = new Map<string, { token: string; expiresAt: number }>()
const noImageActors = new Map<string, number>()
const missingActorRetryMs = 30_000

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
  const unique = [...new Set(ids.filter(id => Number.isInteger(id) && id > 0))].slice(0, 96)
  if (unique.length === 0) return
  try {
    const values = await bridge.movieImageTickets(unique)
    for (const id of unique) {
      const ticket = values[String(id)]
      if (!ticket?.token || !ticket.expiresAt) continue
      prefetchedTickets.set(`movie:${id}`, { token: ticket.token, expiresAt: Date.parse(ticket.expiresAt) })
    }
  } catch {
    // Individual resolution remains the fallback when the batch prefetch fails.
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
  const prefetched = prefetchedTickets.get(`${resource.type}:${resource.id}`)
  if (!force && prefetched) {
    if (prefetched.expiresAt > Date.now() + 5_000) {
      const url = ticketUrl(resource, prefetched.token)
      cache.set(key, { url, expiresAt: prefetched.expiresAt })
      return url
    }
    prefetchedTickets.delete(`${resource.type}:${resource.id}`)
  }
  const active = !force ? inflight.get(key) : undefined
  if (active) return active
  const request = (async () => {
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
