import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

test('movie wall batches cover-crop requests and keeps lazy image loading', () => {
  const card = readFileSync(resolve(root, 'src/components/MediaCard.tsx'), 'utf8')
  const bridge = readFileSync(resolve(root, 'src/services/bridge.ts'), 'utf8')
  const batch = readFileSync(resolve(root, 'src/services/coverCropBatch.ts'), 'utf8')
  assert.match(card, /coverCropForMovie\(item\.dataId\)/)
  assert.doesNotMatch(card, /bridge\.coverCrop\(item\.dataId\)/)
  assert.match(bridge, /\/api\/videos\/cover-crops\?ids=/)
  assert.match(batch, /queueMicrotask\(flush\)/)
  assert.match(card, /<SmartImage[^>]+onVisible=/)
})
