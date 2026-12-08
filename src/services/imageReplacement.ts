import { invoke } from '@tauri-apps/api/core'
import { bridge, currentClientRuntime } from '@/services/bridge'
import { invalidateActorAvatar, invalidateMovieImages } from '@/services/imageResources'
import { clearImageMemoryCacheForMovie } from '@/components/SmartImage'
import { isDesktopClient } from '@/services/clientPlatform'
import { selectFile } from '@/services/pathPicker'
import { pathBaseName } from '@/utils/format'

const mimeFor = (path: string) => path.toLowerCase().endsWith('.png') ? 'image/png'
  : path.toLowerCase().endsWith('.webp') ? 'image/webp'
    : path.toLowerCase().endsWith('.gif') ? 'image/gif' : 'image/jpeg'

export async function chooseAndReplaceMovieImage(movieId: number, type: string, accept = '.jpg,.jpeg,.png,.webp,.gif') {
  let path: string | null = null
  let result
  const selected = await selectFile('image', accept)
  if (!selected) return undefined
  if (selected.file) result = await bridge.uploadMovieImage(movieId, type, selected.file, selected.file.name)
  path = selected.path ?? null
  const selectedPath = path
  if (isDesktopClient() && currentClientRuntime()?.serverMode === 'Remote') {
    if (!selectedPath) return undefined
    const raw = await invoke<ArrayBuffer | number[]>('read_image_file', { path: selectedPath })
    const bytes = raw instanceof ArrayBuffer ? new Uint8Array(raw) : new Uint8Array(raw)
    const fileName = pathBaseName(selectedPath, `image-${Date.now()}.jpg`)
    result = await bridge.uploadMovieImage(movieId, type, new Blob([bytes], { type: mimeFor(selectedPath) }), fileName)
  } else if (isDesktopClient()) {
    if (!selectedPath) return undefined
    result = await bridge.replaceMovieImage(movieId, type, selectedPath)
  }
  invalidateMovieImages(movieId)
  clearImageMemoryCacheForMovie(movieId)
  return result
}

export async function chooseAndReplaceActorAvatar(actorId: number) {
  const selected = await selectFile('image', '.jpg,.jpeg,.png,.webp,.gif')
  if (!selected) return undefined
  let result
  if (selected.file) {
    result = await bridge.uploadActorAvatar(actorId, selected.file, selected.file.name)
  } else {
    const selectedPath = selected.path ?? null
    if (!selectedPath) return undefined
    if (isDesktopClient() && currentClientRuntime()?.serverMode === 'Remote') {
      const raw = await invoke<ArrayBuffer | number[]>('read_image_file', { path: selectedPath })
      const bytes = raw instanceof ArrayBuffer ? new Uint8Array(raw) : new Uint8Array(raw)
      const fileName = pathBaseName(selectedPath, `avatar-${Date.now()}.jpg`)
      result = await bridge.uploadActorAvatar(actorId, new Blob([bytes], { type: mimeFor(selectedPath) }), fileName)
    } else if (isDesktopClient()) {
      result = await bridge.replaceActorAvatar(actorId, selectedPath)
    }
  }
  if (result) invalidateActorAvatar(actorId)
  return result
}
