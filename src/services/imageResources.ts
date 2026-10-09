import { bridge, serverOrigin } from '@/services/bridge'
import { createOneShotRetry, ImageTicketUrlCache } from '@/services/imageTicketCache'
import { useCallback, useEffect, useRef, useState } from 'react'

export type ImageResourceType = 'movie' | 'asset' | 'actor'
export interface ImageResource { type: ImageResourceType; id: number; path: string }

const cache = new ImageTicketUrlCache(15_000)
const inflight = new Map<string, Promise<string>>()
const noImageActors = new Set<number>()

export function imageResourceFromUrl(src?: string): ImageResource | undefined {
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
  if (resource.type === 'actor' && noImageActors.has(resource.id)) throw new Error('演员没有图片。')
  const key = `${resource.type}:${resource.id}:image`
  const cached = cache.get(key)
  if (!force && cached) return cached
  const active = !force ? inflight.get(key) : undefined
  if (active) return active
  const request = (async () => {
    const ticket = await bridge.imageTicket(resource.type, resource.id)
    if (resource.type === 'actor' && ticket.hasImage === false) {
      noImageActors.add(resource.id)
      throw new Error('演员没有图片。')
    }
    if (!ticket.token || !ticket.expiresAt) throw new Error('图片凭证缺失。')
    const path = resource.path.replace(/([?&])ticket=[^&]*&?/i, '$1').replace(/[?&]$/, '')
    const separator = path.includes('?') ? '&' : '?'
    const url = `${path.startsWith('http') ? '' : serverOrigin()}${path}${separator}ticket=${encodeURIComponent(ticket.token)}`
    cache.set(key, { url, expiresAt: Date.parse(ticket.expiresAt) })
    return url
  })()
  inflight.set(key, request)
  try { return await request } finally { if (inflight.get(key) === request) inflight.delete(key) }
}

export function invalidateImageResource(resource: ImageResource) { cache.delete(`${resource.type}:${resource.id}:image`); if (resource.type === 'actor') noImageActors.delete(resource.id) }
export function clearImageResourceCache() { cache.clear(); noImageActors.clear() }

export function useResolvedImageResource(src?: string) {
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
