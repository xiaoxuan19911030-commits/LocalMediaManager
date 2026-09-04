import { invoke } from '@tauri-apps/api/core'
import { clientCapabilities } from '@/services/clientPlatform'

function requireDesktop() {
  if (!clientCapabilities().isDesktop) throw new Error('当前操作仅适用于 Windows Desktop。')
}

export const desktopPlatform = {
  openDirectory: async (path: string) => { requireDesktop(); return invoke<string>('open_directory_local', { path }) },
  revealFile: async (path: string) => { requireDesktop(); return invoke<string>('reveal_file_local', { path }) },
  openUrl: async (url: string) => { requireDesktop(); return invoke<string>('open_url_local', { url }) },
}
