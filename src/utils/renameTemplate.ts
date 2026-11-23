/**
 * Toggles a field token inside a rename template string.
 * - If not selected: appends the token (preserving explicit separator formatting when present).
 * - If already selected: removes all occurrences of the token and cleans redundant/leading/trailing separators.
 */
export function toggleRenameToken(template: string, token: string, separator: string): string {
  const current = template ?? ''
  if (!current.includes(token)) {
    return current + token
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
