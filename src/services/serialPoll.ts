// Schedule the next poll only after the previous request has settled.
// Suspends timers while the tab/WebView is hidden and wakes immediately on return.
export function serialPoll(run: () => Promise<unknown>, delay: number) {
  let stopped = false
  let running = false
  let timer: ReturnType<typeof setTimeout> | undefined

  const schedule = () => {
    if (stopped || timer !== undefined) return
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') return
    timer = setTimeout(tick, delay)
  }

  const tick = async () => {
    timer = undefined
    if (stopped || running) return
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') return
    running = true
    try { await run() } catch { /* the caller owns error presentation */ }
    finally { running = false }
    schedule()
  }

  const onVisibility = () => {
    if (stopped) return
    if (document.visibilityState === 'hidden') {
      if (timer !== undefined) { clearTimeout(timer); timer = undefined }
      return
    }
    if (!running && timer === undefined) void tick()
  }

  if (typeof document !== 'undefined' && typeof document.addEventListener === 'function') {
    document.addEventListener('visibilitychange', onVisibility)
  }
  schedule()

  return () => {
    stopped = true
    if (timer !== undefined) clearTimeout(timer)
    timer = undefined
    if (typeof document !== 'undefined' && typeof document.removeEventListener === 'function') {
      document.removeEventListener('visibilitychange', onVisibility)
    }
  }
}
