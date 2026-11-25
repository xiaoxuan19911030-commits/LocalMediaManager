import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { movieWallPageCapacity } from '../src/components/workspace/movieWallPageCapacity.ts'

const root = resolve(import.meta.dirname, '..')

test('movie wall batches cover-crop requests and keeps lazy image loading', () => {
  const card = readFileSync(resolve(root, 'src/components/MediaCard.tsx'), 'utf8')
  const bridge = readFileSync(resolve(root, 'src/services/bridge.ts'), 'utf8')
  const batch = readFileSync(resolve(root, 'src/services/coverCropBatch.ts'), 'utf8')
  assert.match(card, /coverCropForMovie\(item\.dataId(?:,|\))/)
  assert.doesNotMatch(card, /bridge\.coverCrop\(item\.dataId\)/)
  assert.match(bridge, /\/api\/videos\/cover-crops\?ids=/)
  assert.match(batch, /setTimeout\(flush, 16\)/)
  assert.doesNotMatch(batch, /queueMicrotask\(flush\)/)
  assert.match(batch, /pending\.keys\(\)/)
  assert.match(batch, /AbortController/)
  assert.match(batch, /cancelPendingCoverCrops/)
  assert.match(movieWallSource(), /cancelPendingCoverCrops\(/)
  assert.match(batch, /createCoverCropScope/)
  const resources = readFileSync(resolve(root, 'src/services/imageResources.ts'), 'utf8')
  assert.match(resources, /inflight = new Map/)
  assert.match(resources, /inflight\.set\(key, request\)/)
  assert.match(card, /<SmartImage[^>]+onVisible=/)
  assert.match(card, /variant.*original/)
  assert.match(card, /source.*poster/)
  assert.match(card, /coverFallback/)
})

function movieWallSource() { return readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8') }

test('initial movie wall layout gates requests and measures the final page capacity', () => {
  const movieWall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const results = readFileSync(resolve(root, 'src/components/workspace/MovieResults.tsx'), 'utf8')
  assert.equal(movieWallPageCapacity({ containerWidth: 1150, cardWidth: 100, cardHeight: 200, containerTop: 284, viewportHeight: 900, columnGap: 10, rowGap: 10 }), 33)
  assert.equal(movieWallPageCapacity({ containerWidth: 1150, cardWidth: 100, cardHeight: 290, containerTop: 284, viewportHeight: 900, columnGap: 10, rowGap: 10 }), 22)
  assert.match(movieWall, /if \(view === 'grid' && !initialLayoutReady\)[\s\S]*return/)
  assert.match(movieWall, /layoutMeasurement=\{displaySettingsReady && !initialLayoutReady && view === 'grid'/)
  assert.match(movieWall, /setTimeout\(\(\) => \{[\s\S]*Math\.abs\(current - nextCapacity\) <= 1[\s\S]*\}, 120\)/)
  assert.match(movieWall, /MOVIEWALL_INITIAL_QUERY/)
  assert.match(movieWall, /bridge\.advancedSearch\(buildSearchFilters\(\), abortController\.signal\)/)
  assert.match(results, /if \(measureOnly\) return <Box aria-hidden/)
})

test('cover-crop cancellation is generation-scoped and client aborts bypass generic 500', () => {
  const batch = readFileSync(resolve(root, 'src/services/coverCropBatch.ts'), 'utf8')
  const movieWall = movieWallSource()
  const program = readFileSync(resolve(root, 'backend/LocalMediaManager.Bridge/Program.cs'), 'utf8')
  assert.match(batch, /generation \+= 1/)
  assert.match(batch, /runGeneration !== generation/)
  assert.match(batch, /pending\.clear\(\)/)
  assert.match(batch, /controller\?\.abort\(\)/)
  assert.match(movieWall, /requestCoverCropScope = createCoverCropScope\(\)/)
  assert.match(movieWall, /useLayoutEffect\(\(\) => \{\s*cancelPendingCoverCrops\(coverCropScopeRef\.current\)[\s\S]*?\}, \[stateSignature\]\)/)
  const cancellationCatch = program.indexOf('catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)')
  const genericCatch = program.indexOf('catch (Exception error)', cancellationCatch)
  assert.ok(cancellationCatch >= 0 && genericCatch > cancellationCatch)
  assert.match(program, /context\.Response\.HasStarted/)
  assert.match(program, /context\.Response\.StatusCode = 499/)
  assert.match(program, /throw;/)
})

test('movie wall gives immediate feedback on page turn, caches folderPage, and prefetches next page', () => {
  const movieWall = movieWallSource()
  const bridge = readFileSync(resolve(root, 'src/services/bridge.ts'), 'utf8')
  const pagination = readFileSync(resolve(root, 'src/components/workspace/FloatingPagination.tsx'), 'utf8')
  const mediaPage = readFileSync(resolve(root, 'src/pages/MediaPage.tsx'), 'utf8')

  assert.match(movieWall, /const goToPage = useCallback[\s\S]*?scrollMainTo\(0, 'auto'\)/)
  assert.match(movieWall, /<LinearProgress/)
  assert.match(movieWall, /loading && items\.length > 0/)
  assert.match(movieWall, /FloatingPagination[\s\S]*?loading=\{loading && items\.length > 0\}/)
  assert.match(movieWall, /const nextOffset = page \* effectivePageSize/)
  assert.match(pagination, /CircularProgress/)
  assert.match(bridge, /folderPage:[\s\S]*?responseCache\.set\(cacheKey/)
  assert.match(mediaPage, /invalidateBridgeCache\('\/api\/libraries\/'\)/)
})
