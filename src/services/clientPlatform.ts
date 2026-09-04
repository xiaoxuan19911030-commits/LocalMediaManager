export type ClientPlatformKind = 'desktop' | 'web'
const WEB_GATEWAY_PREFIX = '/app/localmediamanager'
export const SERVER_MEDIA_ROOT = '/media'
export const SERVER_DATA_ROOT = '/data'
export const SERVER_MODELS_ROOT = '/models'
export const SERVER_CACHE_ROOT = '/cache'
export const SERVER_MEDIA_STORAGE_ROOT = `${SERVER_DATA_ROOT}/MediaStorage`

export function isDesktopClient(): boolean {
  if (typeof window === 'undefined') return false
  const value = window as Window & { __TAURI__?: unknown; __TAURI_INTERNALS__?: unknown }
  return Boolean(value.__TAURI_INTERNALS__ || value.__TAURI__)
}
export function clientPlatform(): ClientPlatformKind { return isDesktopClient() ? 'desktop' : 'web' }
export function isWebClient(): boolean { return !isDesktopClient() }

export interface ClientCapabilities {
  isDesktop: boolean
  isWeb: boolean
  canSelectLocalFolder: boolean
  canSelectLocalFile: boolean
  canOpenLocalFolder: boolean
  canRevealLocalFile: boolean
  canUseExternalPlayer: boolean
  canConfigureRuntime: boolean
  canConfigureWindowsPathMappings: boolean
}

export function clientCapabilities(): ClientCapabilities {
  const isDesktop = isDesktopClient()
  return {
    isDesktop,
    isWeb: !isDesktop,
    canSelectLocalFolder: isDesktop,
    canSelectLocalFile: isDesktop,
    canOpenLocalFolder: isDesktop,
    canRevealLocalFile: isDesktop,
    canUseExternalPlayer: isDesktop,
    canConfigureRuntime: isDesktop,
    canConfigureWindowsPathMappings: isDesktop,
  }
}

/** Backwards-compatible name for existing callers. */
export const desktopCapabilities = clientCapabilities
export function webGatewayPrefix(): string {
  if (typeof window === 'undefined') return WEB_GATEWAY_PREFIX
  return window.location.pathname === WEB_GATEWAY_PREFIX || window.location.pathname.startsWith(`${WEB_GATEWAY_PREFIX}/`) ? WEB_GATEWAY_PREFIX : ''
}
export function webServerOrigin(): string {
  if (typeof window === 'undefined') return WEB_GATEWAY_PREFIX
  return `${window.location.origin}${webGatewayPrefix()}`
}
