export const RENAME_TOKENS = [
  { token: '{VID}', label: '识别码' },
  { token: '{Label}', label: '标签' },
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
  return RENAME_TOKENS.reduce((text, item) => text.replaceAll(item.label, item.token), display ?? '')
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
