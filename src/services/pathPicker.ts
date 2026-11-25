import type { TrimApp } from '@trimjs/web-app'
import { bridge } from '@/services/bridge'
import { clientCapabilities } from '@/services/clientPlatform'
import { selectLocalFile, selectLocalFolder, type DesktopFileKind } from '@/services/desktopFileDialogs'
import { formatVisiblePath } from '@/services/visiblePath'
import { pathBaseName } from '@/utils/format'

export type FolderPurpose = 'media-library' | 'local-directory' | 'storage-directory'

export interface FolderSelection {
  path: string
  displayName: string
  platform: 'desktop' | 'fnos'
}

export interface FileSelection {
  displayName: string
  path?: string
  file?: File
  platform: 'desktop' | 'browser'
}

export interface FolderPickerOptions {
  purpose: FolderPurpose
  title?: string
}

let fnosSdk: TrimApp | undefined
const HOST_BRIDGE_TIMEOUT_MS = 8_000

async function sdk() {
  if (!fnosSdk) {
    const { TrimApp: TrimAppCtor } = await import('@trimjs/web-app')
    fnosSdk = new TrimAppCtor()
  }
  return fnosSdk
}

async function withHostBridgeTimeout<T>(operation: Promise<T>, label: string): Promise<T> {
  let timer: number | undefined
  try {
    return await Promise.race([
      operation,
      new Promise<T>((_, reject) => {
        timer = window.setTimeout(() => reject(new Error(`${label}超时，页面仍可正常使用，请稍后重试。`)), HOST_BRIDGE_TIMEOUT_MS)
      }),
    ])
  } finally {
    if (timer !== undefined) window.clearTimeout(timer)
  }
}

export async function selectFolder(options: FolderPickerOptions): Promise<FolderSelection | null> {
  const capabilities = clientCapabilities()
  if (capabilities.isDesktop) {
    if ((options.purpose === 'media-library' || options.purpose === 'storage-directory') && capabilities.isRemoteServer)
      throw new Error('远程 Server 的 NAS 目录必须在授权目录列表中选择；Windows Desktop 不能把本机目录当作 NAS 目录。')
    if (options.purpose === 'local-directory' && capabilities.isRemoteServer)
      throw new Error('远程 Server 不支持从 Windows 选择服务器本机目录。')
    const path = await selectLocalFolder()
    return path ? { path, displayName: pathBaseName(path, path), platform: 'desktop' } : null
  }

  if (options.purpose !== 'media-library' && options.purpose !== 'storage-directory')
    throw new Error('此目录属于服务器内部位置，浏览器不能把本机文件夹作为服务器目录。')

  const trim = await sdk()
  await withHostBridgeTimeout(trim.ready(), 'fnOS 目录服务连接')
  if (trim.isStandaloneWeb)
    throw new Error('请从 fnOS 桌面打开本应用后选择媒体文件夹；普通浏览器不能直接授权 NAS 目录。')

  const result = await withHostBridgeTimeout(trim.pickSharedFile({
    title: options.title ?? '选择媒体文件夹',
    okText: '授权并选择',
    sidebarGroup: ['myFiles', 'otherShare', 'favorites'],
  }), 'fnOS 目录选择')
  if (!result) return null
  if (result.code !== 0) throw new Error(result.msg || 'fnOS 未完成目录授权。')
  const selectedHostPath = result.data?.at(-1)
  if (!selectedHostPath) return null

  const resolved = await bridge.resolveFnosMediaFolder(selectedHostPath)
  if (!resolved.accessible || !resolved.serverPath)
    throw new Error(resolved.message)
  return { path: resolved.serverPath, displayName: resolved.displayPath, platform: 'fnos' }
}

export async function describeFolder(path: string): Promise<string> {
  if (clientCapabilities().canBrowseServerLocalDirectory) return pathBaseName(path, path)
  const formatted = formatVisiblePath(path)
  if (formatted && formatted !== path) return formatted
  try {
    const result = await bridge.describeFnosMediaFolder(path)
    return result.displayPath
  } catch {
    const relative = path.replace(/^\/media-roots\/?/, '').split('/').filter(Boolean)
    return relative.length ? `当前已授权媒体目录 > ${relative.join(' > ')}` : '当前已授权媒体目录'
  }
}

export async function selectFile(fileKind: DesktopFileKind = 'any', accept?: string, defaultDirectory?: string): Promise<FileSelection | null> {
  const capabilities = clientCapabilities()
  if (capabilities.isDesktop && !(capabilities.isRemoteServer && fileKind === 'backup')) {
    const path = await selectLocalFile(fileKind, defaultDirectory)
    return path ? { path, displayName: pathBaseName(path, path), platform: 'desktop' } : null
  }
  const file = await selectBrowserFile(accept)
  return file ? { file, displayName: file.name, platform: 'browser' } : null
}

function selectBrowserFile(accept?: string): Promise<File | null> {
  return new Promise(resolve => {
    const input = document.createElement('input')
    input.type = 'file'
    input.accept = accept ?? ''
    input.style.display = 'none'
    input.addEventListener('change', () => {
      const file = input.files?.[0] ?? null
      input.remove()
      resolve(file)
    }, { once: true })
    input.addEventListener('cancel', () => {
      input.remove()
      resolve(null)
    }, { once: true })
    document.body.appendChild(input)
    input.click()
  })
}
