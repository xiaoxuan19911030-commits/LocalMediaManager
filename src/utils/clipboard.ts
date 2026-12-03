export async function copyTextToClipboard(text: string): Promise<boolean> {
  if (!text) return false

  if (
    typeof navigator !== 'undefined'
    && typeof window !== 'undefined'
    && window.isSecureContext
    && navigator.clipboard?.writeText
  ) {
    try {
      await navigator.clipboard.writeText(text)
      return true
    } catch {
      // Fall through to legacy textarea selection copy when Permission Policy / iframe blocks Clipboard API.
    }
  }

  if (typeof document === 'undefined' || !document.body) return false

  const active = document.activeElement as HTMLElement | null
  const selection = typeof window !== 'undefined' ? window.getSelection() : null
  const savedRanges: Range[] = []
  if (selection) {
    for (let i = 0; i < selection.rangeCount; i++) {
      savedRanges.push(selection.getRangeAt(i).cloneRange())
    }
  }

  const textarea = document.createElement('textarea')
  textarea.value = text
  textarea.setAttribute('readonly', '')
  textarea.style.position = 'fixed'
  textarea.style.top = '0'
  textarea.style.left = '-9999px'
  textarea.style.opacity = '0'
  textarea.style.pointerEvents = 'none'
  textarea.style.fontSize = '16px'
  document.body.appendChild(textarea)

  try {
    try {
      textarea.focus({ preventScroll: true })
    } catch {
      textarea.focus()
    }
    textarea.select()
    textarea.setSelectionRange(0, text.length)
    return Boolean(document.execCommand('copy'))
  } catch {
    return false
  } finally {
    if (textarea.parentNode) {
      textarea.parentNode.removeChild(textarea)
    }
    if (selection) {
      selection.removeAllRanges()
      for (const range of savedRanges) {
        try {
          selection.addRange(range)
        } catch {
          // Ignore detached ranges.
        }
      }
    }
    try {
      active?.focus?.({ preventScroll: true })
    } catch {
      // Ignore focus restoration errors.
    }
  }
}
