import type { SupportedCookieSiteKey } from './types'

export const BUILTIN_JAVBUS_DOMAINS: readonly string[] = [
  'www.javbus.com',
  'javbus.com',
  'www.javbus.org',
  'www.javbus.red',
  'www.javbus.lol',
  'www.javsee.cfd',
  'www.seejav.cfd',
  'www.buscdn.cfd',
  'www.busdmm.cfd',
  'www.busfan.cfd',
  'www.dmmbus.cfd',
  'www.cdnbus.cfd',
  'www.javbus22.com',
]

export interface DetectedCookieSite {
  siteKey: SupportedCookieSiteKey
  label: string
  hostname: string
}

export function extractHostname(input: string | null | undefined): string {
  if (!input) return ''
  const trimmed = input.trim().toLowerCase()
  if (!trimmed) return ''
  try {
    const withScheme = /^https?:\/\//i.test(trimmed) ? trimmed : `https://${trimmed}`
    return new URL(withScheme).hostname.toLowerCase()
  } catch {
    return trimmed.replace(/^https?:\/\//i, '').split('/')[0].split(':')[0].trim().toLowerCase()
  }
}

export function normalizeDomainList(domains: readonly string[]): string[] {
  const seen = new Set<string>()
  const result: string[] = []
  for (const raw of domains) {
    const host = extractHostname(raw)
    if (!host || seen.has(host)) continue
    seen.add(host)
    result.push(host)
  }
  return result
}

export function mergeJavBusMirrors(
  existing: readonly string[],
  baseUrl?: string | null,
  mirrorUrls?: readonly string[] | null,
): string[] {
  const candidates: string[] = [...existing]
  if (baseUrl) candidates.push(baseUrl)
  if (mirrorUrls) candidates.push(...mirrorUrls)
  return normalizeDomainList(candidates)
}

function hostMatchesRule(hostname: string, rule: string): boolean {
  const h = extractHostname(hostname)
  const r = extractHostname(rule)
  if (!h || !r) return false
  if (h === r) return true
  const bareRule = r.startsWith('www.') ? r.slice(4) : r
  const bareHost = h.startsWith('www.') ? h.slice(4) : h
  return bareHost === bareRule || h.endsWith(`.${bareRule}`)
}

export function isJavBusDomain(hostname: string, customDomains: readonly string[] = []): boolean {
  const host = extractHostname(hostname)
  if (!host) return false
  for (const domain of [...BUILTIN_JAVBUS_DOMAINS, ...customDomains]) {
    if (hostMatchesRule(host, domain)) return true
  }
  // Heuristic for well-known rotating JavBus mirror naming patterns
  if (/(^|\.)(javbus|buscdn|seejav|javsee|busdmm|busfan|dmmbus|cdnbus|fanbus)[a-z0-9-]*\.[a-z]{2,}$/i.test(host)) {
    return true
  }
  return false
}

export function detectCookieSiteFromUrl(
  urlString: string | null | undefined,
  customJavBusDomains: readonly string[] = [],
): DetectedCookieSite | null {
  if (!urlString) return null
  let host = ''
  try {
    const parsed = new URL(urlString)
    if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') return null
    host = parsed.hostname.toLowerCase()
  } catch {
    return null
  }

  if (isJavBusDomain(host, customJavBusDomains)) {
    return { siteKey: 'javbus', label: 'JavBus', hostname: host }
  }
  if (/(^|\.)javdb\d*\.[a-z]{2,}$/i.test(host)) {
    return { siteKey: 'javdb', label: 'JavDB', hostname: host }
  }
  if (/(^|\.)javlibrary\.[a-z]{2,}$/i.test(host) || /(^|\.)[a-z0-9-]*javlib[a-z0-9-]*\.[a-z]{2,}$/i.test(host)) {
    return { siteKey: 'javlibrary', label: 'JavLibrary', hostname: host }
  }
  if (host === 'dmm.co.jp' || host.endsWith('.dmm.co.jp') || host === 'dmm.com' || host.endsWith('.dmm.com')) {
    return { siteKey: 'dmm', label: 'DMM / FANZA', hostname: host }
  }
  if (host === 'fc2.com' || host.endsWith('.fc2.com')) {
    return { siteKey: 'fc2', label: 'FC2', hostname: host }
  }
  return null
}

export function formatCookieHeader(cookies: readonly { name: string; value: string }[]): string {
  const dedup = new Map<string, string>()
  for (const item of cookies) {
    const name = (item.name || '').trim()
    if (!name) continue
    dedup.set(name, item.value ?? '')
  }
  return [...dedup.entries()].map(([k, v]) => `${k}=${v}`).join('; ')
}
