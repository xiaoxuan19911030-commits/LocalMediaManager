import { BUILTIN_JAVBUS_DOMAINS, mergeJavBusMirrors, normalizeDomainList } from './siteConfig.ts'
import type { ExtensionConfig, PairPayload } from './types.ts'

export const CONFIG_STORAGE_KEY = 'lmm_extension_config_v1'

export const DEFAULT_CONFIG: ExtensionConfig = {
  serverUrl: '',
  token: '',
  javbusDomains: [...BUILTIN_JAVBUS_DOMAINS],
  cardVisualMode: 'scrim',
  hideOwned: false,
  hideDeleted: false,
  showEditionBadges: false,
  showFloatingBar: false,
  floatingBarCollapsed: false,
}

export function normalizeServerUrl(url: string | null | undefined): string {
  const trimmed = (url ?? '').trim().replace(/\/+$/, '')
  if (!trimmed) return ''
  try {
    const parsed = new URL(trimmed)
    if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') return ''
    return parsed.origin + (parsed.pathname === '/' ? '' : parsed.pathname.replace(/\/+$/, ''))
  } catch {
    return ''
  }
}

/**
 * Pure API ports (Windows Desktop local Bridge :47831 and Remote Edge :47843)
 * do not host the static web SPA; avoid opening broken /#/movies 404 tabs for them.
 */
export function isApiOnlyServerUrl(url: string | null | undefined): boolean {
  const normalized = normalizeServerUrl(url)
  if (!normalized) return false
  try {
    const parsed = new URL(normalized)
    const rootPath = parsed.pathname === '/' || parsed.pathname === ''
    return rootPath && (parsed.port === '47831' || parsed.port === '47843')
  } catch {
    return false
  }
}

export function normalizeConfig(raw?: Partial<ExtensionConfig> | null): ExtensionConfig {
  const domains = raw?.javbusDomains
    ? normalizeDomainList([...BUILTIN_JAVBUS_DOMAINS, ...raw.javbusDomains])
    : [...BUILTIN_JAVBUS_DOMAINS]
  return {
    serverUrl: normalizeServerUrl(raw?.serverUrl),
    token: (raw?.token ?? '').trim(),
    javbusDomains: domains,
    cardVisualMode: 'scrim',
    hideOwned: Boolean(raw?.hideOwned),
    hideDeleted: Boolean(raw?.hideDeleted),
    showEditionBadges: false,
    showFloatingBar: false,
    floatingBarCollapsed: Boolean(raw?.floatingBarCollapsed),
  }
}

export async function readConfig(): Promise<ExtensionConfig> {
  const result = await chrome.storage.local.get(CONFIG_STORAGE_KEY)
  return normalizeConfig(result?.[CONFIG_STORAGE_KEY] as Partial<ExtensionConfig> | undefined)
}

export async function writeConfig(patch: Partial<ExtensionConfig>): Promise<ExtensionConfig> {
  const current = await readConfig()
  const next = normalizeConfig({ ...current, ...patch })
  await chrome.storage.local.set({ [CONFIG_STORAGE_KEY]: next })
  return next
}

export async function applyPairPayload(payload: PairPayload): Promise<ExtensionConfig> {
  const current = await readConfig()
  const serverUrl = normalizeServerUrl(payload.serverUrl)
  const token = (payload.token ?? '').trim()
  if (!serverUrl) throw new Error('无效的 LMM 服务地址，请确认以 http:// 或 https:// 开头。')
  if (!token) throw new Error('配对信息缺少插件专用 Token。')

  const mergedDomains = mergeJavBusMirrors(
    current.javbusDomains,
    payload.javBusBaseUrl,
    payload.javBusMirrorUrls,
  )
  return writeConfig({
    serverUrl,
    token,
    javbusDomains: mergedDomains,
  })
}

export function decodePairCode(input: string): PairPayload | null {
  const trimmed = input.trim()
  if (!trimmed.toLowerCase().startsWith('lmm-pair://')) return null
  const encoded = trimmed.slice('lmm-pair://'.length).trim()
  if (!encoded) return null
  try {
    const b64 = encoded.replace(/-/g, '+').replace(/_/g, '/')
    const padded = b64 + '='.repeat((4 - (b64.length % 4)) % 4)
    const binary = atob(padded)
    const bytes = new Uint8Array(binary.length)
    for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i)
    const json = new TextDecoder().decode(bytes)
    const parsed = JSON.parse(json) as Partial<PairPayload>
    if (!parsed || typeof parsed.serverUrl !== 'string' || typeof parsed.token !== 'string') {
      return null
    }
    return {
      serverUrl: parsed.serverUrl.trim(),
      token: parsed.token.trim(),
      javBusBaseUrl: typeof parsed.javBusBaseUrl === 'string' ? parsed.javBusBaseUrl : undefined,
      javBusMirrorUrls: Array.isArray(parsed.javBusMirrorUrls)
        ? parsed.javBusMirrorUrls.filter((x): x is string => typeof x === 'string')
        : undefined,
    }
  } catch {
    return null
  }
}
