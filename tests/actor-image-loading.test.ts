import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

test('fnOS actor image paths strip the gateway prefix before adding a ticket', () => {
  const source = readFileSync(resolve(root, 'src/services/imageResources.ts'), 'utf8')
  assert.match(source, /const basePath = new URL\(serverOrigin\(\)/)
  assert.match(source, /const resourcePath = basePath && url\.pathname\.startsWith\(`\$\{basePath\}\/`\)/)
  assert.match(source, /path: `\$\{resourcePath\}\$\{url\.search\}`/)
  assert.match(source, /bridge\.imageTicket\(resource\.type, resource\.id\)/)
  assert.match(source, /ticket=\$\{encodeURIComponent\(ticket\.token\)\}/)
})

test('movie wall layout measurement is mounted outside the loading gate', () => {
  const workspace = readFileSync(resolve(root, 'src/components/workspace/Workspace.tsx'), 'utf8')
  const wall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const results = readFileSync(resolve(root, 'src/components/workspace/MovieResults.tsx'), 'utf8')
  assert.match(workspace, /\{layoutMeasurement\}\s*\{loading \? <WorkspaceLoading/)
  assert.match(wall, /layoutMeasurement=\{displaySettingsReady && !initialLayoutReady && view === 'grid'/)
  assert.match(results, /if \(measureOnly\) return <Box aria-hidden/)
})

test('stage1 treats image and media resource errors as non-fatal and supports dismissal', () => {
  const source = readFileSync(resolve(root, 'public/webview-bootstrap.js'), 'utf8')
  assert.match(source, /const isMediaTag = \(tag\) => tag === 'VIDEO' \|\| tag === 'AUDIO' \|\| tag === 'SOURCE' \|\| tag === 'TRACK'/)
  assert.match(source, /const isNonFatalResource = isImage \|\| isMedia/)
  assert.match(source, /MEDIA_RESOURCE_ERROR/)
  assert.match(source, /if \(!isNonFatalResource && !bootstrapSettled\) show\(true\)/)
  assert.match(source, /\(token\|ticket\|cookie\|authorization\|password\|secret\|key\)/)
  assert.match(source, /lmm-diag-close/)
  assert.match(source, /if \(state\.dismissed \|\| bootstrapSettled\) return/)
})

test('stage1 classifies cancelled fetches without opening the fatal panel', () => {
  const source = readFileSync(resolve(root, 'public/webview-bootstrap.js'), 'utf8')
  assert.match(source, /const isCancellation = \(error, input, init\)/)
  assert.match(source, /status: cancelled \? 'CANCELLED' : 'FETCH_ERROR'/)
  assert.match(source, /recordCancellation\(\{ type: 'fetch', path, message: safeError\(error\) \}\)/)
  assert.match(source, /if \(cancelled\) recordCancellation\(\{ type: 'fetch'/)
  assert.match(source, /else \{ transientServerFailures\+\+; state\.errors\.push/)
  assert.match(source, /if \(isCancellation\(event\.reason\)\) \{ recordCancellation\(item\); return; \}/)
  assert.match(source, /if \(response\.status >= 500 && !isImagePath\(path\)\) \{ transientServerFailures\+\+; if \(transientServerFailures >= 3\) show\(false\); \}/)
  assert.match(source, /const recoverFromTransientServerFailure = \(\) =>/)
})

test('loading cleanup covers success, error, and cancellation paths', () => {
  const wall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const actor = readFileSync(resolve(root, 'src/pages/ActorDetailPage.tsx'), 'utf8')
  const entity = readFileSync(resolve(root, 'src/pages/EntityPage.tsx'), 'utf8')
  assert.match(wall, /abortController\.signal\.aborted/)
  assert.match(wall, /finally\(\(\) => \{ if \(seq === loadSeq\.current\)[\s\S]*setLoading\(false\)/)
  assert.match(actor, /finally\(\(\) => setLoading\(false\)\)/)
  assert.match(entity, /finally\(\(\) => \{ if \(seq === loadSeqRef\.current\) setLoading\(false\) \}\)/)
})
