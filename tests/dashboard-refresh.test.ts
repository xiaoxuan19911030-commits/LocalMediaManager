import assert from 'node:assert/strict'
import test from 'node:test'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

test('dashboard refresh has one in-flight request, cancellation, and failure backoff', () => {
  const home = readFileSync(resolve(root, 'src/pages/HomePage.tsx'), 'utf8')
  assert.match(home, /const inFlight = useRef<Promise<void> \| undefined>\(undefined\)/)
  assert.match(home, /if \(inFlight\.current\)\s*\{[\s\S]*return inFlight\.current/)
  assert.match(home, /const abortController = useRef<AbortController \| undefined>\(undefined\)/)
  assert.match(home, /retryDelays = \[0, 750, 2000, 5000\]/)
  assert.match(home, /cooldownUntil\.current = Date\.now\(\) \+ Math\.min\(60_000/)
  assert.match(home, /abortController\.current\?\.abort\(\)/)
  assert.match(home, /queuedForceRefresh\.current/)
  assert.match(home, /organizationInFlight = useRef<Promise<void> \| undefined>\(undefined\)/)
  assert.match(home, /organizationAbortController\.current\?\.abort\(\)/)
  assert.match(home, /organizationAbortController\.current = undefined/)
  assert.match(home, /organizationInFlight\.current = undefined/)
  assert.match(home, /Date\.now\(\) - organizationLoadedAt\.current >= 60_000/)
  assert.match(home, /统计进行中（当前数字为实时口径）/)
})

test('server performance stages cover image, dashboard, and SQLite waits', () => {
  const image = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/ImageAssetWorkflow.cs'), 'utf8')
  const cover = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/CoverResolver.cs'), 'utf8')
  const health = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/MetadataHealthReader.cs'), 'utf8')
  const product = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/ProductReader.cs'), 'utf8')
  const smart = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/SmartOrganizationReader.cs'), 'utf8')
  const smartHttp = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/SmartOrganizationHttp.cs'), 'utf8')
  const dashboard = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/DashboardSnapshotService.cs'), 'utf8')
  const program = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/Program.cs'), 'utf8')
  const retry = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/SqliteBusyRetry.cs'), 'utf8')
  for (const stage of ['IMAGE_DB_OPEN', 'IMAGE_DB_READ', 'IMAGE_CACHE_LOOKUP', 'IMAGE_ACCESS_TOUCH_QUEUE', 'IMAGE_THUMBNAIL_WAIT', 'IMAGE_THUMBNAIL_GENERATE', 'IMAGE_DB_WRITE']) assert.match(image, new RegExp(stage))
  assert.match(cover, /Read all database state before touching the filesystem/)
  for (const stage of ['METADATA_HEALTH_CACHE_HIT', 'METADATA_HEALTH_REFRESH_START', 'METADATA_HEALTH_REFRESH_SKIPPED', 'METADATA_HEALTH_REFRESH_WAIT']) assert.match(health, new RegExp(stage))
  assert.match(dashboard, /DASHBOARD_QUERY_TOTAL/)
  assert.match(product, /Complete\("m",\s*enabledFields,\s*hasNfoDocuments/)
  assert.match(smart, /TaskCompletionSource<SmartOrganizationReportDto>/)
  assert.match(smart, /DatabaseStamp\(path\)/)
  assert.match(smartHttp, /WaitAsync\(TimeSpan\.FromMilliseconds\(250\), token\)/)
  assert.match(retry, /SQLITE_WAIT/)
})
