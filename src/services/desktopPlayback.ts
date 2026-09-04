import { bridge, currentClientRuntime, serverOrigin } from '@/services/bridge'
import { isWebClient } from '@/services/clientPlatform'

export async function playMovie(movieId: number) {
  const source = await bridge.playSource(movieId)
  const runtime = currentClientRuntime()
  if (runtime?.serverMode === 'Remote' && source.type === 'LocalFile') {
    throw new Error('远程服务器返回了不支持的本地播放源。')
  }
  if (isWebClient()) {
    if (source.type !== 'HttpStream' || !source.url) throw new Error('Web 播放需要服务器返回 HTTP Stream。')
    const ticket = await bridge.streamTicket(movieId)
    window.dispatchEvent(new CustomEvent('lmm:web-playback', { detail: {
      movieId, mediaFileId: source.mediaFileId ?? 0, url: `${serverOrigin()}${ticket.url}`,
    }}))
    return
  }
  const playback = await bridge.clientPlaybackSettings()
  if (source.type === 'LocalFile') {
    if (!source.path) throw new Error('服务端没有返回本地文件路径。')
    const extension = source.extension || source.path.match(/\.[a-z0-9]+$/i)?.[0] || '.mp4'
    await bridge.openMedia(playback.useSystemDefault ? '' : playback.playerPath, source.path, extension, false)
    return
  }
  if (!source.url) throw new Error('服务端没有返回可播放地址。')
  const ticket = await bridge.streamTicket(movieId)
  const extension = source.extension || (source.path || '.mp4').match(/\.[a-z0-9]+$/i)?.[0] || '.mp4'
  await bridge.openMedia(playback.useSystemDefault ? '' : playback.playerPath, `${serverOrigin()}${ticket.url}`, extension, true)
  return bridge.recordPlayback(movieId, {
    mediaFileId: source.mediaFileId ?? 0,
    startedAt: new Date().toISOString(),
    endedAt: new Date().toISOString(),
    playerName: source.type === 'HttpStream' ? 'windows-external-http-stream' : 'windows-external-file',
  })
}
