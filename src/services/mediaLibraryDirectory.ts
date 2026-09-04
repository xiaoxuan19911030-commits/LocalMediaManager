export const NAS_MEDIA_ROOT = '/media'

export function normalizeNasMediaPath(value: string): string {
  const normalized = value.trim().replace(/\\/g, '/').replace(/\/{2,}/g, '/').replace(/\/$/, '') || NAS_MEDIA_ROOT
  const segments = normalized.split('/').filter(Boolean)
  if (!normalized.startsWith('/') || segments.some(segment => segment === '.' || segment === '..'))
    throw new Error('NAS 媒体目录必须是 /media 或其子目录。')
  const result = `/${segments.join('/')}`
  if (result !== NAS_MEDIA_ROOT && !result.startsWith(`${NAS_MEDIA_ROOT}/`))
    throw new Error('NAS 媒体目录必须位于 /media 下。')
  return result
}

export async function selectMediaLibraryDirectory(
  webClient: boolean,
  desktopChooser: () => Promise<string | null>,
): Promise<string | null> {
  if (webClient) return NAS_MEDIA_ROOT
  return desktopChooser()
}
