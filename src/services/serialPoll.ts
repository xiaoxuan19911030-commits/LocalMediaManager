// Schedule the next poll only after the previous request has settled.
export function serialPoll(run: () => Promise<unknown>, delay: number) {
  let stopped = false
  let timer: ReturnType<typeof setTimeout> | undefined
  const next = async () => {
    // Background tabs and the fnOS WebView while hidden must not keep hitting
    // SQLite/API endpoints. The timer still wakes, but network work is skipped
    // until the document is visible again.
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') {
      if (!stopped) timer = setTimeout(next, delay)
      return
    }
    try { await run() } catch { /* the caller owns error presentation */ }
    if (!stopped) timer = setTimeout(next, delay)
  }
  timer = setTimeout(next, delay)
  return () => { stopped = true; clearTimeout(timer) }
}
