import type { TrimApp } from '@trimjs/web-app'
import { bridge } from '@/services/bridge'
import { clientCapabilities } from '@/services/clientPlatform'
import { selectLocalFile, selectLocalFolder, type DesktopFileKind } from '@/services/desktopFileDialogs'
import { ensureVisiblePathMappings, formatVisiblePath } from '@/services/visiblePath'
import { pathBaseName } from '@/utils/format'
import { isNetworkFailure } from '@/utils/bridgeErrorTranslator'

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
  onProgress?: (message: string) => void
}

let fnosSdk: TrimApp | undefined
let warmupStarted = false
const HOST_BRIDGE_READY_TIMEOUT_MS = 10_000
const FNOS_REMOUNT_POLL_INTERVAL_MS = 2_500
const FNOS_REMOUNT_WAIT_TIMEOUT_MS = 45_000

export const FNOS_AUTH_FALLBACK_HINT = '请打开飞牛「应用设置 → 可访问的文件」添加目录并点击保存，约 10～15 秒后点击「刷新目录」即可生效。'

function isLikelyFnosHostEnvironment(): boolean {
  if (typeof window === 'undefined') return false
  try {
    if (window.self !== window.top) return true
  } catch {
    return true
  }
  const win = window as unknown as { flutter_inappwebview?: unknown }
  if (win.flutter_inappwebview !== undefined) return true
  return /trim|fnos|flutter/i.test(navigator.userAgent || '')
}

export function warmupFnosHostBridge(): void {
  if (warmupStarted || clientCapabilities().isDesktop || !isLikelyFnosHostEnvironment()) return
  warmupStarted = true
  void sdk()
    .then(trim => trim.ready())
    .catch(() => { fnosSdk = undefined })
}

async function sdk() {
  if (!fnosSdk) {
    const { TrimApp: TrimAppCtor } = await import('@trimjs/web-app')
    fnosSdk = new TrimAppCtor()
  }
  return fnosSdk
}

async function withHostBridgeTimeout<T>(
  operation: Promise<T>,
  label: string,
  timeoutMs = HOST_BRIDGE_READY_TIMEOUT_MS,
  fallbackHint?: string,
): Promise<T> {
  let timer: number | undefined
  try {
    return await Promise.race([
      operation,
      new Promise<T>((_, reject) => {
        timer = window.setTimeout(() => {
          const base = `${label}超时，页面仍可正常使用，请稍后重试。`
          reject(new Error(fallbackHint ? `${base}${fallbackHint}` : base))
        }, timeoutMs)
      }),
    ])
  } finally {
    if (timer !== undefined) window.clearTimeout(timer)
  }
}

async function waitForFnosMountReady(
  selectedHostPath: string,
  initialDisplay: string,
  onProgress?: (message: string) => void,
): Promise<FolderSelection> {
  const deadline = Date.now() + FNOS_REMOUNT_WAIT_TIMEOUT_MS
  let step = 0
  let terminalError: string | undefined
  while (Date.now() < deadline) {
    terminalError = undefined
    step += 1
    onProgress?.(
      step === 1
        ? `已授权「${initialDisplay}」，正在自动同步挂载到容器（约 10～20 秒，无需手动重启应用）…`
        : `正在等待「${initialDisplay}」挂载生效…`,
    )
    await new Promise(resolve => window.setTimeout(resolve, FNOS_REMOUNT_POLL_INTERVAL_MS))
    try {
      const check = await bridge.resolveFnosMediaFolder(selectedHostPath)
      if (check.accessible && check.serverPath) {
        await ensureVisiblePathMappings(true).catch(() => undefined)
        return { path: check.serverPath, displayName: check.displayPath, platform: 'fnos' }
      }
      if (!check.requiresRemount) {
        terminalError = check.message
      }
    } catch (reason) {
      // Container Server + Gateway may briefly restart while applying the new mount; keep polling until deadline.
      if (reason instanceof Error && !isNetworkFailure(reason.message) && !/502|503|504|ECONN|socket|服务|连接/i.test(reason.message)) {
        throw reason
      }
    }
    // A definitive non-remount answer must escape the transient-error catch above.
    if (terminalError !== undefined) throw new Error(terminalError)
  }
  throw new Error(`已授权「${initialDisplay}」，后台仍在同步挂载，请等待几秒后刷新或重新点击「选择文件夹」。`)
}

export async function openFnosAppSettings(): Promise<void> {
  if (clientCapabilities().isDesktop) {
    throw new Error('请从 fnOS 桌面打开本应用后使用应用设置。')
  }

  const trim = await sdk()
  try {
    await withHostBridgeTimeout(trim.ready(), 'fnOS 应用设置连接', HOST_BRIDGE_READY_TIMEOUT_MS, FNOS_AUTH_FALLBACK_HINT)
  } catch (reason) {
    fnosSdk = undefined
    throw reason
  }
  if (trim.isStandaloneWeb)
    throw new Error('请从飞牛桌面打开本应用，或直接前往飞牛「应用中心 → 本地媒体管理器 → 应用设置 → 可访问的文件」添加目录并点击保存（约 10～15 秒生效）。')
  await trim.openAppSetting()
}

export async function authorizeAndSelectFnosFolder(options: { title?: string; onProgress?: (message: string) => void } = {}): Promise<FolderSelection | null> {
  const capabilities = clientCapabilities()
  if (capabilities.isDesktop) {
    throw new Error('请从 fnOS 桌面打开本应用后使用应用内目录授权。')
  }

  const trim = await sdk()
  try {
    await withHostBridgeTimeout(trim.ready(), 'fnOS 目录服务连接', HOST_BRIDGE_READY_TIMEOUT_MS, FNOS_AUTH_FALLBACK_HINT)
  } catch (reason) {
    fnosSdk = undefined
    throw reason
  }
  if (trim.isStandaloneWeb)
    throw new Error('请从 fnOS 桌面打开本应用后授权 NAS 媒体目录；普通浏览器访问时请先在 fnOS 应用中心授权或改用标准 Docker 挂载。')

  const result = await trim.pickSharedFile({
    title: options.title ?? '授权媒体目录（推荐选择顶层媒体根文件夹）',
    okText: '授权并挂载',
    sidebarGroup: ['myFiles', 'otherShare', 'favorites'],
  })
  if (!result) return null
  if (result.code !== 0) throw new Error(result.msg || 'fnOS 未完成目录授权。')
  const selectedHostPath = result.data?.at(-1)
  if (!selectedHostPath) return null

  const resolved = await bridge.resolveFnosMediaFolder(selectedHostPath)
  if (resolved.accessible && resolved.serverPath) {
    await ensureVisiblePathMappings(true).catch(() => undefined)
    return { path: resolved.serverPath, displayName: resolved.displayPath, platform: 'fnos' }
  }
  if (!resolved.requiresRemount) {
    throw new Error(resolved.message)
  }
  return waitForFnosMountReady(selectedHostPath, resolved.displayPath || selectedHostPath, options.onProgress)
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

  return authorizeAndSelectFnosFolder({ title: options.title ?? '选择媒体文件夹', onProgress: options.onProgress })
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
