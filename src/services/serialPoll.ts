// Schedule the next poll only after the previous request has settled.
export function serialPoll(run: () => Promise<unknown>, delay: number) {
  let stopped = false
  let timer: ReturnType<typeof setTimeout> | undefined
  const next = async () => {
    try { await run() } catch { /* the caller owns error presentation */ }
    if (!stopped) timer = setTimeout(next, delay)
  }
  timer = setTimeout(next, delay)
  return () => { stopped = true; clearTimeout(timer) }
}
