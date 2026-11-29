import type { PlaybackSource, PlaybackUnavailableReason } from '../types/media'

export type PlaybackMode = 'Local' | 'Remote' | 'Web'
export type ResolvedPlaybackSource =
  | { type: 'LocalFile'; path: string; mediaFileId?: number; extension?: string }
  | { type: 'RemoteStream'; url: string; mediaFileId?: number; extension?: string; fnosHostPath?: string }
  | { type: 'Unavailable'; reason: PlaybackUnavailableReason; message: string; mediaFileId?: number; extension?: string }

function unavailable(reason: PlaybackUnavailableReason, message: string, source: PlaybackSource): ResolvedPlaybackSource {
  return { type: 'Unavailable', reason, message, mediaFileId: source.mediaFileId, extension: source.extension }
}

function isValidRemoteUrl(value: string) {
  const url = value.trim()
  if (!url || url.includes('\\') || /\s/.test(url)) return false
  if (url.startsWith('/')) return true
  try {
    const parsed = new URL(url)
    return parsed.protocol === 'http:' || parsed.protocol === 'https:'
  } catch { return false }
}

/** Convert the Server wire response into the one source shape used by all players. */
export function resolvePlaybackSource(source: PlaybackSource, mode: PlaybackMode): ResolvedPlaybackSource {
  if (source.type === 'Unavailable') return unavailable(source.reason ?? 'NoSource', source.message ?? '当前没有可播放的视频源。', source)
  if (source.type === 'LocalFile') {
    if (mode !== 'Local') return unavailable('RemoteUnsupported', '远程模式不能直接访问服务器本地文件。', source)
    const path = source.path?.trim()
    return path ? { type: 'LocalFile', path, mediaFileId: source.mediaFileId, extension: source.extension } : unavailable('MissingFile', '服务端没有返回本地文件路径。', source)
  }
  if (!source.url || !isValidRemoteUrl(source.url)) return unavailable('NoSource', '服务端没有返回合法的远程播放地址。', source)
  return { type: 'RemoteStream', url: source.url.trim(), mediaFileId: source.mediaFileId, extension: source.extension, fnosHostPath: source.fnosHostPath }
}
