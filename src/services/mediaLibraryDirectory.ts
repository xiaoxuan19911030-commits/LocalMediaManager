export const NAS_MEDIA_ROOT = '/media-roots'

/**
 * The fnOS picker is a recovery path only when the server explicitly reports
 * that its authorized media mount is unavailable. Do not turn transient API,
 * auth, or proxy failures into a misleading white system picker.
 */
export function isMediaDirectoryUnavailableError(reason: unknown): boolean {
  const message = reason instanceof Error ? reason.message : String(reason ?? '')
  return message.includes('当前媒体目录未授权') || message.includes('当前媒体存储尚未挂载')
}

export function normalizeNasMediaPath(value: string): string {
  const normalized = value.trim().replace(/\\/g, '/').replace(/\/{2,}/g, '/').replace(/\/$/, '') || NAS_MEDIA_ROOT
  const segments = normalized.split('/').filter(Boolean)
  if (!normalized.startsWith('/') || segments.some(segment => segment === '.' || segment === '..'))
    throw new Error('NAS 媒体目录必须是 /media-roots 或其子目录。')
  const result = `/${segments.join('/')}`
  if (result !== NAS_MEDIA_ROOT && !result.startsWith(`${NAS_MEDIA_ROOT}/`))
    throw new Error('NAS 媒体目录必须位于 /media-roots 下。')
  return result
}

export async function selectMediaLibraryDirectory(
  webClient: boolean,
  desktopChooser: () => Promise<string | null>,
): Promise<string | null> {
  if (webClient) return NAS_MEDIA_ROOT
  return desktopChooser()
}
