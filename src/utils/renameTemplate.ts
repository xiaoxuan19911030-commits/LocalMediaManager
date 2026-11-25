export const RENAME_TOKENS = [
  { token: '{VID}', label: '识别码' },
  { token: '{Label}', label: '自定义标签' },
  { token: '{ActorNames}', label: '演员' },
  { token: '{Title}', label: '标题' },
  { token: '{Folder}', label: '文件夹名' },
  { token: '{VideoType}', label: '视频类型' },
  { token: '{Year}', label: '年份' },
  { token: '{Runtime}', label: '时长' },
  { token: '{Country}', label: '国家' },
  { token: '{Director}', label: '导演' },
  { token: '{Series}', label: '系列' },
  { token: '{Category}', label: '类别' },
  { token: '{Publisher}', label: '发行商' },
  { token: '{Rating}', label: '评分' },
  { token: '{ReleaseDate}', label: '发行日期' },
] as const

export const CODED_RENAME_TOKENS = [
  { token: '{VID}', label: '识别码' },
  { token: '{Label}', label: '自定义标签' },
  { token: '{Rating}', label: '评分' },
  { token: '{ActorNames}', label: '演员' },
  { token: '{Title}', label: '标题' },
  { token: '{Year}', label: '年份' },
  { token: '{Director}', label: '导演' },
  { token: '{Series}', label: '系列' },
  { token: '{Category}', label: '类别' },
  { token: '{Publisher}', label: '发行商' },
  { token: '{ReleaseDate}', label: '发行日期' },
] as const

export const UNCODED_RENAME_TOKENS = [
  { token: '{Title}', label: '标题' },
  { token: '{Rating}', label: '评分' },
  { token: '{Label}', label: '自定义标签' },
  { token: '{ActorNames}', label: '演员' },
] as const

export const RENAME_SEPARATOR_CHOICES = [
  { value: '+', label: '加号' },
  { value: ' - ', label: '减号' },
  { value: ' ', label: '空格' },
] as const

export function renameTemplateWithImplicitSeparators(template: string, separator: string): string {
  const sep = separator || ' - '
  return (template ?? '').replace(/(\{[^}]+\})(?=\{[^}]+\})/g, `$1${sep}`)
}

export function renameTemplateDisplay(template: string, separator: string): string {
  const normalized = renameTemplateWithImplicitSeparators(template, separator)
    .replaceAll('{Code}', '识别码')
    .replaceAll('{Actors}', '演员')
  return RENAME_TOKENS.reduce((text, item) => text.replaceAll(item.token, item.label), normalized)
}

export function renameTemplateValue(display: string): string {
  const ordered = [...RENAME_TOKENS, { token: '{Label}', label: '标签' }]
    .sort((a, b) => b.label.length - a.label.length)
  return ordered.reduce((text, item) => text.replaceAll(item.label, item.token), display ?? '')
}

export function canonicalizeRenameToken(token: string): string {
  const trimmed = (token ?? '').trim()
  if (/^\{code\}$/i.test(trimmed)) return '{VID}'
  if (/^\{actors\}$/i.test(trimmed)) return '{ActorNames}'
  const matched = RENAME_TOKENS.find((item) => item.token.toLowerCase() === trimmed.toLowerCase())
  return matched ? matched.token : trimmed
}

export function extractOrderedRenameTokens(template: string): string[] {
  const matches = (template ?? '').match(/\{[^}]+\}/g) ?? []
  const result: string[] = []
  const seen = new Set<string>()
  for (const raw of matches) {
    const canonical = canonicalizeRenameToken(raw)
    const key = canonical.toLowerCase()
    if (!seen.has(key)) {
      seen.add(key)
      result.push(canonical)
    }
  }
  return result
}

export function formatOrderedRenameTokens(tokens: string[], separator: string): string {
  const effectiveSep = separator || ' - '
  return tokens.filter(Boolean).join(effectiveSep)
}

export function moveRenameToken(template: string, index: number, delta: -1 | 1, separator: string): string {
  const tokens = extractOrderedRenameTokens(template)
  const target = index + delta
  if (index < 0 || index >= tokens.length || target < 0 || target >= tokens.length) {
    return template
  }
  const next = [...tokens]
  ;[next[index], next[target]] = [next[target], next[index]]
  return formatOrderedRenameTokens(next, separator)
}

export function reorderRenameTokens(template: string, fromIndex: number, toIndex: number, separator: string): string {
  const tokens = extractOrderedRenameTokens(template)
  if (
    fromIndex < 0
    || fromIndex >= tokens.length
    || toIndex < 0
    || toIndex >= tokens.length
    || fromIndex === toIndex
  ) {
    return template
  }
  const next = [...tokens]
  const [moved] = next.splice(fromIndex, 1)
  next.splice(toIndex, 0, moved)
  return formatOrderedRenameTokens(next, separator)
}

/**
 * Toggles a field token inside a rename template string.
 * - If not selected: appends the token with the active separator without duplicating trailing separators.
 * - If already selected: removes all occurrences of the token and cleans redundant/leading/trailing separators.
 */
export function toggleRenameToken(template: string, token: string, separator: string): string {
  const current = template ?? ''
  if (!current.includes(token)) {
    if (!current.trim()) {
      return token
    }
    const effectiveSep = separator || ' - '
    if (effectiveSep === '+') {
      return /\+\s*$/.test(current)
        ? current.replace(/\s*\+\s*$/, '+') + token
        : current.trimEnd() + '+' + token
    }
    if (effectiveSep === ' - ') {
      return /(?:\s*-\s*)$/.test(current)
        ? current.replace(/\s*-\s*$/, ' - ') + token
        : current.trimEnd() + ' - ' + token
    }
    if (effectiveSep === ' ') {
      return current.trimEnd() + ' ' + token
    }
    return current.endsWith(effectiveSep)
      ? current + token
      : current.trimEnd() + effectiveSep + token
  }

  let next = current.replaceAll(token, '')

  // Collapse repeated explicit separators left behind by token removal.
  if (separator === '+') {
    next = next.replace(/\s*\+{2,}\s*/g, '+').replace(/^\s*\+\s*|\s*\+\s*$/g, '')
  } else if (separator === ' - ') {
    next = next.replace(/(?:\s+-\s+){2,}/g, ' - ').replace(/^(?:\s*-\s+)+|(?:\s+-\s*)+$/g, '')
  } else if (separator === ' ') {
    next = next.replace(/ {2,}/g, ' ').trim()
  }

  // Also strip dangling separators when adjacent to '{' or end of string.
  const escapedSep = separator.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  if (escapedSep) {
    next = next
      .replace(new RegExp(`^(?:${escapedSep}|\\s*[+\\-]\\s*)+`, 'g'), '')
      .replace(new RegExp(`(?:${escapedSep}|\\s*[+\\-]\\s*)+$`, 'g'), '')
  }

  return next.trim()
}
