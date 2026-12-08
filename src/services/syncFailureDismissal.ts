import type { SyncFailureSummary } from '@/types/media'

const STORAGE_KEY = 'lmm:dismissed-sync-failure-tasks'
const MAX_ENTRIES = 500

export interface SyncFailureStorage {
  getItem: (key: string) => string | null
  setItem: (key: string, value: string) => void
}

type FailureKeyInput = Pick<SyncFailureSummary, 'taskId' | 'failedAt' | 'category'>

function resolveStorage(storage?: SyncFailureStorage): SyncFailureStorage | undefined {
  if (storage) return storage
  try {
    return typeof localStorage !== 'undefined' ? localStorage : undefined
  } catch {
    return undefined
  }
}

function readMap(storage?: SyncFailureStorage): Record<string, string> {
  const target = resolveStorage(storage)
  if (!target) return {}
  try {
    const raw = target.getItem(STORAGE_KEY)
    if (!raw) return {}
    const parsed = JSON.parse(raw) as unknown
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return {}
    const clean: Record<string, string> = {}
    for (const [key, value] of Object.entries(parsed)) {
      if (typeof value === 'string' && value.length > 0) clean[key] = value
    }
    return clean
  } catch {
    return {}
  }
}

function writeMap(map: Record<string, string>, storage?: SyncFailureStorage) {
  const target = resolveStorage(storage)
  if (!target) return
  try {
    target.setItem(STORAGE_KEY, JSON.stringify(map))
  } catch {
    // Best-effort UI preference persistence.
  }
}

export function syncFailureKey(failure: FailureKeyInput): string {
  if (typeof failure.taskId === 'number' && Number.isFinite(failure.taskId) && failure.taskId > 0)
    return `task:${failure.taskId}`
  return `at:${failure.failedAt ?? ''}:${failure.category}`
}

export function isSyncFailureDismissed(
  movieId: number,
  failure?: FailureKeyInput,
  storage?: SyncFailureStorage,
): boolean {
  if (!failure || !Number.isFinite(movieId) || movieId <= 0) return false
  const map = readMap(storage)
  return map[String(movieId)] === syncFailureKey(failure)
}

export function dismissSyncFailure(
  movieId: number,
  failure: FailureKeyInput,
  storage?: SyncFailureStorage,
): void {
  if (!Number.isFinite(movieId) || movieId <= 0) return
  const map = readMap(storage)
  const movieKey = String(movieId)
  delete map[movieKey]
  map[movieKey] = syncFailureKey(failure)
  const keys = Object.keys(map)
  if (keys.length > MAX_ENTRIES) {
    for (const staleKey of keys.slice(0, keys.length - MAX_ENTRIES))
      delete map[staleKey]
  }
  writeMap(map, storage)
}

export function pruneSyncFailureDismissal(movieId: number, storage?: SyncFailureStorage): void {
  if (!Number.isFinite(movieId) || movieId <= 0) return
  const map = readMap(storage)
  const movieKey = String(movieId)
  if (!(movieKey in map)) return
  delete map[movieKey]
  writeMap(map, storage)
}
