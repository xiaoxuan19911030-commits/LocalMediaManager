/**
 * Pure AV code extraction and normalization utilities shared by JavBus adapter,
 * right-click context menu, and unit tests.
 * Preserves strict uncensored separator isolation (052721-001 vs 052721_001).
 */

const FC2_REGEX = /\bFC2(?:[-\s_]*PPV)?[-\s_]*(\d{5,8})\b/i
const UNCENSORED_6_3_REGEX = /\b(\d{6})([-_])(\d{2,3})\b/
const HEYZO_REGEX = /\b(HEYZO)[-\s_]*(\d{4})\b/i
const MULTI_SEGMENT_CODE_REGEX = /\b([A-Z]{2,8}-[A-Z]{2,5}-\d{2,6})\b/i
const TOKYO_HOT_REGEX = /\b(n\d{4}|k\d{4}|kb\d{4})\b/i
const STANDARD_CODE_REGEX = /\b(\d?[A-Z]{1,8}\d{0,2})-([A-Z]?\d{2,6})\b/i
const STANDARD_COMPACT_REGEX = /\b([A-Z]{2,6})[\s_](\d{3,5})\b/i

export function normalizeCode(raw: string | null | undefined): string {
  if (!raw) return ''
  const trimmed = raw.trim().toUpperCase()
  if (!trimmed) return ''

  const fc2 = FC2_REGEX.exec(trimmed)
  if (fc2) return `FC2-PPV-${fc2[1]}`

  const heyzo = HEYZO_REGEX.exec(trimmed)
  if (heyzo) return `HEYZO-${heyzo[2]}`

  const uncensored = UNCENSORED_6_3_REGEX.exec(trimmed)
  if (uncensored) return `${uncensored[1]}${uncensored[2]}${uncensored[3]}`

  const multi = MULTI_SEGMENT_CODE_REGEX.exec(trimmed)
  if (multi) return multi[1].toUpperCase()

  const std = STANDARD_CODE_REGEX.exec(trimmed)
  if (std) return `${std[1]}-${std[2]}`

  const compact = STANDARD_COMPACT_REGEX.exec(trimmed)
  if (compact) return `${compact[1]}-${compact[2]}`

  const tokyo = TOKYO_HOT_REGEX.exec(trimmed)
  if (tokyo) return tokyo[1].toUpperCase()

  return ''
}

export function extractCodeFromHref(href: string | null | undefined): string {
  if (!href) return ''
  try {
    const url = new URL(href, 'https://www.javbus.com')
    const segments = url.pathname.split('/').filter(Boolean)
    if (segments.length === 0) return ''
    const last = decodeURIComponent(segments[segments.length - 1]).replace(/\.html?$/i, '')
    // Ignore obvious non-movie JavBus routes (genre, star, studio, page, search, etc.)
    if (segments.length >= 2) {
      const parent = segments[segments.length - 2].toLowerCase()
      if (['genre', 'star', 'studio', 'label', 'series', 'director', 'page', 'search', 'uncensored', 'actresses'].includes(parent)) {
        // Exception: /uncensored/page/2 is pagination, NOT a movie; only check if parent is root or /en /ja /ko
        if (!['en', 'ja', 'ko', 'cn'].includes(parent)) return ''
      }
    }
    if (/^\d{1,5}$/.test(last)) return ''
    return normalizeCode(last)
  } catch {
    return ''
  }
}

export function extractCodeFromText(text: string | null | undefined): string {
  if (!text) return ''
  return normalizeCode(text)
}

export function isStrictUncensoredCode(code: string): boolean {
  return /^\d{6}[-_]\d{2,3}$/.test(code.trim())
}
