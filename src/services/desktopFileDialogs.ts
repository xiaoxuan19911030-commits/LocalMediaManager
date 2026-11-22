import { invoke } from '@tauri-apps/api/core'
import { clientCapabilities } from '@/services/clientPlatform'

function requireCapability(allowed: boolean, message: string) {
  if (!allowed) throw new Error(message)
}

export async function selectLocalFolder(): Promise<string | null> {
  requireCapability(clientCapabilities().canSelectLocalFolder, '浏览器模式不能选择 Windows 本地文件夹。')
  return invoke<string | null>('choose_directory')
}

export type DesktopFileKind = 'backup' | 'image' | 'video' | 'nfo' | 'executable' | 'config' | 'any'

export async function selectLocalFile(fileKind: DesktopFileKind = 'any', defaultDirectory?: string): Promise<string | null> {
  requireCapability(clientCapabilities().canSelectLocalFile, '浏览器模式不能选择 Windows 本地文件。')
  return invoke<string | null>('choose_file', { fileKind, defaultDirectory })
}

export async function selectLocalSaveLocation(suggestedName: string): Promise<string | null> {
  requireCapability(clientCapabilities().canSelectLocalFile, '浏览器模式使用浏览器下载，不选择 Windows 保存位置。')
  return invoke<string | null>('choose_save_file', { suggestedName })
}

export async function writeLocalDownload(path: string, bytes: Uint8Array): Promise<void> {
  requireCapability(clientCapabilities().isDesktop, '浏览器模式不能写入 Windows 本地文件。')
  return invoke<void>('write_download_file', bytes, {
    headers: { 'x-lmm-path': encodeURIComponent(path) },
  })
}
