import test from 'node:test'
import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'

const repoRoot = path.resolve(import.meta.dirname, '..')

test('SectionTitle guards right action buttons against wrapping and squeezing', () => {
  const src = fs.readFileSync(path.join(repoRoot, 'src/components/ProductComponents.tsx'), 'utf8')
  assert.ok(src.includes("minWidth: 0, flex: '1 1 auto'"))
  assert.ok(src.includes('maxWidth: 680'))
  assert.ok(src.includes('flexShrink: 0'))
  assert.ok(src.includes("whiteSpace: 'nowrap'"))
})

test('LibrariesPage describes all three library types including folder collection use case', () => {
  const src = fs.readFileSync(path.join(repoRoot, 'src/pages/LibrariesPage.tsx'), 'utf8')
  assert.ok(src.includes('适用于有标准番号的影片（如日韩番号、FC2 等）'))
  assert.ok(src.includes('主要用于国产福利姬合集、按人物/主题分文件夹打包的成套资源'))
  assert.ok(src.includes('适用于无标准番号、直接平铺浏览的散装视频'))
})

test('Recent playback limits to 30 days and exposes manual clear action', () => {
  const collectionSrc = fs.readFileSync(path.join(repoRoot, 'src/pages/CollectionPage.tsx'), 'utf8')
  const wallSrc = fs.readFileSync(path.join(repoRoot, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const bridgeSrc = fs.readFileSync(path.join(repoRoot, 'src/services/bridge.ts'), 'utf8')

  assert.ok(collectionSrc.includes('playedWithinDays: 30'))
  assert.ok(collectionSrc.includes("label: clearingHistory ? '清理中…' : '清空播放记录'"))
  assert.ok(collectionSrc.includes('bridge.clearPlaybackHistory()'))
  assert.ok(wallSrc.includes("value: 'played', label: '最近播放'"))
  assert.ok(wallSrc.includes("defaults.playedWithinDays ? 'played'"))
  assert.ok(bridgeSrc.includes("if (filters.playedWithinDays && filters.playedWithinDays > 0) query.set('playedWithinDays', String(filters.playedWithinDays))"))
  assert.ok(bridgeSrc.includes("request<import('@/types/media').PlaybackHistoryClearResult>('/api/collections/history', { method: 'DELETE' })"))

  const programSrc = fs.readFileSync(path.join(repoRoot, 'backend/LocalMediaManager.Bridge/Program.cs'), 'utf8')
  const safeDeleteSrc = fs.readFileSync(path.join(repoRoot, 'backend/LocalMediaManager.Bridge/SafeDeleteWorkflow.cs'), 'utf8')
  assert.ok(safeDeleteSrc.includes('bool autoCleanupManagedResources = false'))
  assert.ok(programSrc.includes('autoCleanupManagedResources: true'))
})
