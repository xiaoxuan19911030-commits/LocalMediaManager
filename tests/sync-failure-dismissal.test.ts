import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import {
  dismissSyncFailure,
  isSyncFailureDismissed,
  pruneSyncFailureDismissal,
  syncFailureKey,
  type SyncFailureStorage,
} from '../src/services/syncFailureDismissal.ts'

function memoryStorage(): SyncFailureStorage {
  const store = new Map<string, string>()
  return {
    getItem: (key: string) => store.get(key) ?? null,
    setItem: (key: string, value: string) => { store.set(key, value) },
  }
}

test('syncFailureDismissal dismisses by taskId, resurfaces on new failed task, and prunes on cleanup', () => {
  const storage = memoryStorage()
  const firstFailure = { taskId: 101, failedAt: '2026-12-08T01:00:00Z', category: 'ServiceError' }
  const secondFailure = { taskId: 102, failedAt: '2026-12-08T02:00:00Z', category: 'ServiceError' }

  assert.equal(syncFailureKey(firstFailure), 'task:101')
  assert.equal(isSyncFailureDismissed(10, firstFailure, storage), false)

  dismissSyncFailure(10, firstFailure, storage)
  assert.equal(isSyncFailureDismissed(10, firstFailure, storage), true)
  // Newer failed task re-surfaces banner automatically.
  assert.equal(isSyncFailureDismissed(10, secondFailure, storage), false)

  // Missing taskId falls back to failedAt + category.
  const noTaskFailure = { failedAt: '2026-12-08T03:00:00Z', category: 'Timeout' }
  assert.equal(syncFailureKey(noTaskFailure), 'at:2026-12-08T03:00:00Z:Timeout')
  dismissSyncFailure(11, noTaskFailure, storage)
  assert.equal(isSyncFailureDismissed(11, noTaskFailure, storage), true)

  pruneSyncFailureDismissal(10, storage)
  assert.equal(isSyncFailureDismissed(10, firstFailure, storage), false)
  assert.equal(isSyncFailureDismissed(11, noTaskFailure, storage), true)
})

test('syncFailureDismissal caps stored entries at 500 by oldest insertion', () => {
  const storage = memoryStorage()
  for (let movieId = 1; movieId <= 505; movieId++)
    dismissSyncFailure(movieId, { taskId: movieId, category: 'ServiceError' }, storage)

  assert.equal(isSyncFailureDismissed(1, { taskId: 1, category: 'ServiceError' }, storage), false)
  assert.equal(isSyncFailureDismissed(5, { taskId: 5, category: 'ServiceError' }, storage), false)
  assert.equal(isSyncFailureDismissed(6, { taskId: 6, category: 'ServiceError' }, storage), true)
  assert.equal(isSyncFailureDismissed(505, { taskId: 505, category: 'ServiceError' }, storage), true)
})

test('SmartOrganizationPage action column avoids width: 1% collapse and keeps buttons single-line', () => {
  const page = readFileSync(resolve(import.meta.dirname, '../src/pages/SmartOrganizationPage.tsx'), 'utf8')
  assert.doesNotMatch(page, /width:\s*'1%'/)
  assert.match(page, /'& \.MuiButton-root':\s*\{\s*whiteSpace:\s*'nowrap',\s*flexShrink:\s*0\s*\}/)
})
