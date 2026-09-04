export interface ExpiringUrlEntry { url: string; expiresAt: number }

export class ImageTicketUrlCache {
  private readonly entries = new Map<string, ExpiringUrlEntry>()
  private readonly refreshMarginMs: number
  constructor(refreshMarginMs = 15_000) { this.refreshMarginMs = refreshMarginMs }

  get(key: string, now = Date.now()) {
    const entry = this.entries.get(key)
    if (!entry) return undefined
    if (entry.expiresAt - this.refreshMarginMs > now) return entry.url
    this.entries.delete(key)
    return undefined
  }

  set(key: string, entry: ExpiringUrlEntry) { this.entries.set(key, entry) }
  delete(key: string) { this.entries.delete(key) }
  clear() { this.entries.clear() }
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
