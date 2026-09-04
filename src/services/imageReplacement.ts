import { invoke } from '@tauri-apps/api/core'
import { bridge, currentClientRuntime } from '@/services/bridge'
import { clearImageResourceCache } from '@/services/imageResources'
import { isDesktopClient } from '@/services/clientPlatform'
import { selectFile } from '@/services/pathPicker'

const mimeFor = (path: string) => path.toLowerCase().endsWith('.png') ? 'image/png'
  : path.toLowerCase().endsWith('.webp') ? 'image/webp'
    : path.toLowerCase().endsWith('.gif') ? 'image/gif' : 'image/jpeg'

export async function chooseAndReplaceMovieImage(movieId: number, type: string) {
  let path: string | null = null
  let result
  const selected = await selectFile('image', '.jpg,.jpeg,.png,.webp,.gif')
  if (!selected) return undefined
  if (selected.file) result = await bridge.uploadMovieImage(movieId, type, selected.file, selected.file.name)
  path = selected.path ?? null
  const selectedPath = path
  if (isDesktopClient() && currentClientRuntime()?.serverMode === 'Remote') {
    if (!selectedPath) return undefined
    const bytes = await invoke<number[]>('read_image_file', { path: selectedPath })
    const fileName = selectedPath.split(/[\\/]/).pop() || `image-${Date.now()}.jpg`
    result = await bridge.uploadMovieImage(movieId, type, new Blob([new Uint8Array(bytes)], { type: mimeFor(selectedPath) }), fileName)
  } else if (isDesktopClient()) {
    if (!selectedPath) return undefined
    result = await bridge.replaceMovieImage(movieId, type, selectedPath)
  }
  clearImageResourceCache()
  return result
}
