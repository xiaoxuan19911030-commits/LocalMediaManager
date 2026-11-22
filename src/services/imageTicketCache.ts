export interface ExpiringUrlEntry { url: string; expiresAt: number }

export class ImageTicketUrlCache {
  private readonly entries = new Map<string, ExpiringUrlEntry>()
  private readonly refreshMarginMs: number
  private readonly maxEntries: number
  constructor(refreshMarginMs = 15_000, maxEntries = 1000) {
    this.refreshMarginMs = refreshMarginMs
    this.maxEntries = Math.max(1, maxEntries)
  }

  get(key: string, now = Date.now()) {
    const entry = this.entries.get(key)
    if (!entry) return undefined
    if (entry.expiresAt - this.refreshMarginMs > now) {
      this.entries.delete(key)
      this.entries.set(key, entry)
      return entry.url
    }
    this.entries.delete(key)
    return undefined
  }

  set(key: string, entry: ExpiringUrlEntry) {
    this.entries.delete(key)
    this.entries.set(key, entry)
    while (this.entries.size > this.maxEntries) {
      const oldest = this.entries.keys().next().value
      if (oldest === undefined) break
      this.entries.delete(oldest)
    }
  }
  delete(key: string) { this.entries.delete(key) }
  deleteMatching(fragment: string) {
    for (const key of Array.from(this.entries.keys())) {
      if (key.includes(fragment)) this.entries.delete(key)
    }
  }
  clear() { this.entries.clear() }
  get size() { return this.entries.size }
}

export function createOneShotRetry() {
  let consumed = false
  return {
    async run(operation: () => Promise<void>) {
      if (consumed) return false
      consumed = true
      await operation()
      return true
    },
  }
}
