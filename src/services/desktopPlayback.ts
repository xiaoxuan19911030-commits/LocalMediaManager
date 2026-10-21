import { bridge, currentClientRuntime, serverOrigin } from '@/services/bridge'
import { isWebClient } from '@/services/clientPlatform'
import type { AdvancedSearchFilters, PlaybackSource } from '@/types/media'
import { resolvePlaybackSource, type PlaybackMode } from '@/services/playbackSource'

function playbackMode(): PlaybackMode {
  if (isWebClient()) return 'Web'
  return currentClientRuntime()?.serverMode === 'Remote' ? 'Remote' : 'Local'
}

function isConnectivityError(error: unknown) {
  const message = error instanceof Error ? error.message : String(error)
  return /超时|不可达|failed to fetch|networkerror|load failed|连接失败|连接被拒绝/i.test(message)
}

export function resolvePlaybackUrl(url: string, base = serverOrigin(), web = isWebClient()) {
  try {
    // Server APIs intentionally return root-relative paths. In fnOS Web the
    // gateway lives below an application prefix, so preserve that prefix for
    // API stream URLs instead of letting URL() resolve them from site root.
    const candidate = web && url.startsWith('/api/') ? `${base}${url}` : url
    return new URL(candidate, base).toString()
  } catch { return '' }
}

export async function playMovie(movieId: number, filters: AdvancedSearchFilters = { query: '', sort: 'newest' }, autoNext = false) {
  let source: PlaybackSource
  try { source = await bridge.playSource(movieId) } catch (error) {
    if (isConnectivityError(error)) throw new Error('Server 不可达，无法获取播放源。')
    throw error
  }
  const resolved = resolvePlaybackSource(source, playbackMode())
  if (resolved.type === 'Unavailable') throw new Error(resolved.message)
  if (isWebClient()) {
    let ticket: Awaited<ReturnType<typeof bridge.streamTicket>>
    try { ticket = await bridge.streamTicket(movieId) } catch (error) {
      if (isConnectivityError(error)) throw new Error('Server 不可达，无法取得播放授权。')
      throw error
    }
    const url = resolvePlaybackUrl(ticket.url)
    if (!url) throw new Error('Server 没有返回合法的远程播放地址。')
    const neighbors = await bridge.neighbors(movieId, filters).catch(() => ({} as { nextId?: number }))
    window.dispatchEvent(new CustomEvent('lmm:web-playback', { detail: {
      movieId, mediaFileId: resolved.mediaFileId ?? 0, url, nextMovieId: neighbors.nextId, filters, autoNext,
    }}))
    return
  }
  const playback = await bridge.clientPlaybackSettings()
  if (resolved.type === 'LocalFile') {
    const extension = resolved.extension || resolved.path.match(/\.[a-z0-9]+$/i)?.[0] || '.mp4'
    await bridge.openMedia(playback.useSystemDefault ? '' : playback.playerPath, resolved.path, extension, false)
    return
  }
  let ticket: Awaited<ReturnType<typeof bridge.streamTicket>>
  try { ticket = await bridge.streamTicket(movieId) } catch (error) {
    if (isConnectivityError(error)) throw new Error('Server 不可达，无法取得播放授权。')
    throw error
  }
  const url = resolvePlaybackUrl(ticket.url)
  if (!url) throw new Error('Server 没有返回合法的远程播放地址。')
  const extension = resolved.extension || '.mp4'
  await bridge.openMedia(playback.useSystemDefault ? '' : playback.playerPath, url, extension, true)
  return bridge.recordPlayback(movieId, {
    mediaFileId: resolved.mediaFileId ?? 0,
    startedAt: new Date().toISOString(),
    endedAt: new Date().toISOString(),
    playerName: 'windows-external-http-stream',
  })
}
