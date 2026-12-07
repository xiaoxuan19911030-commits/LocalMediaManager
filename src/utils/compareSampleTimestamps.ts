export interface CompareTimestampEntry {
  id: number
  durationSeconds: number
  matchedSecond?: number | null
  recommendedKeep?: boolean
}

function clampFrameSecond(durationSeconds: number, second: number): number {
  const safeDur = durationSeconds > 0 ? durationSeconds : 0
  const rounded = Math.round(second * 10) / 10
  if (safeDur > 2) return Math.max(0.5, Math.min(safeDur - 1.5, rounded))
  return Math.max(0.5, rounded)
}

export function computeSampleTimestamps(durationSeconds: number, matchedSecond?: number | null): Array<number | null> {
  const safeDur = durationSeconds > 0 ? durationSeconds : 0
  const raw: number[] = []
  if (typeof matchedSecond === 'number' && matchedSecond > 0) raw.push(clampFrameSecond(safeDur, matchedSecond))
  if (safeDur > 4) {
    for (const ratio of [0.2, 0.5, 0.8]) {
      const candidate = clampFrameSecond(safeDur, safeDur * ratio)
      if (!raw.some((existing) => Math.abs(existing - candidate) < 3)) raw.push(candidate)
      if (raw.length >= 3) break
    }
  }
  while (raw.length > 0 && raw.length < 3 && safeDur <= 4) {
    raw.push(raw[raw.length - 1])
  }
  if (raw.length === 0) return [null]
  return raw.slice(0, 3)
}

export function computeAlignedCompareTimestamps(entries: CompareTimestampEntry[]): Map<number, Array<number | null>> {
  const result = new Map<number, Array<number | null>>()
  const matched = entries.filter(
    (entry): entry is CompareTimestampEntry & { matchedSecond: number } =>
      typeof entry.matchedSecond === 'number' && Number.isFinite(entry.matchedSecond) && entry.matchedSecond > 0,
  )

  if (matched.length < 2) {
    for (const entry of entries) {
      result.set(entry.id, computeSampleTimestamps(entry.durationSeconds, entry.matchedSecond))
    }
    return result
  }

  let anchor = matched.find((entry) => entry.recommendedKeep)
  if (!anchor) {
    anchor = [...matched].sort((a, b) => {
      const da = a.durationSeconds > 0 ? a.durationSeconds : Number.POSITIVE_INFINITY
      const db = b.durationSeconds > 0 ? b.durationSeconds : Number.POSITIVE_INFINITY
      return da - db
    })[0]
  }

  const anchorTimes = computeSampleTimestamps(anchor.durationSeconds, anchor.matchedSecond)
  const matchedIds = new Set(matched.map((entry) => entry.id))

  for (const entry of entries) {
    if (!matchedIds.has(entry.id)) {
      result.set(entry.id, computeSampleTimestamps(entry.durationSeconds, entry.matchedSecond))
      continue
    }
    const matchedSec = entry.matchedSecond!
    if (entry.id === anchor.id) {
      result.set(entry.id, anchorTimes)
      continue
    }
    const offset = matchedSec - anchor.matchedSecond
    const aligned = anchorTimes.map((baseSec, idx) => {
      if (idx === 0) return clampFrameSecond(entry.durationSeconds, matchedSec)
      if (baseSec === null) return null
      return clampFrameSecond(entry.durationSeconds, Math.max(0.5, baseSec + offset))
    })
    result.set(entry.id, aligned)
  }

  return result
}
