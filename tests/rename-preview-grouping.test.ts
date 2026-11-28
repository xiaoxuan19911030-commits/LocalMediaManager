import test from 'node:test'
import assert from 'node:assert/strict'
import { classifyOrganizerPreviewItem, groupOrganizerPreviewItems } from '../src/utils/renamePreviewGrouping.ts'
import type { OrganizerItem } from '../src/types/media.ts'

function makeItem(overrides: Partial<OrganizerItem>): OrganizerItem {
  return {
    movieId: 1,
    mediaFileId: 1,
    sourcePath: '/media/raw.mp4',
    destinationPath: '/media/target.mp4',
    operation: 'Rename',
    valid: true,
    fileSize: 1024,
    ruleKind: 'Coded',
    ...overrides,
  }
}

test('groupOrganizerPreviewItems splits items into shortVideo, shortened, and coded buckets', () => {
  const shortByFlag = makeItem({
    mediaFileId: 1,
    movieId: 1,
    ruleKind: 'Uncoded',
    destinationPath: '/vol3/非常规影片/短视频0001+三星.mp4',
    reason: '识别为纯数字序号 → 4位自动编号(短视频0001)',
    isAutoNumbered: true,
  })
  const shortByPrefixFallback = makeItem({
    mediaFileId: 2,
    movieId: 2,
    ruleKind: 'Uncoded',
    destinationPath: '/vol3/短视频/短视频0002.mp4',
    reason: '已手动编辑新文件名',
    isAutoNumbered: false,
  })
  const shortened = makeItem({
    mediaFileId: 3,
    movieId: 3,
    ruleKind: 'Uncoded',
    destinationPath: '/vol3/非常规影片/粉色情人-00后瑜伽老师+四星.mp4',
    reason: '提取主角(粉色情人)前置；柔和截断(≤20字)',
    isAutoNumbered: false,
  })
  const coded = makeItem({
    mediaFileId: 4,
    movieId: 4,
    ruleKind: 'Coded',
    destinationPath: '/vol3/电影/OFJE-614+五星+多位演员.mp4',
    reason: '有番号标准规则',
    isAutoNumbered: false,
  })

  assert.equal(classifyOrganizerPreviewItem(shortByFlag), 'shortVideo')
  assert.equal(classifyOrganizerPreviewItem(shortByPrefixFallback), 'shortVideo')
  assert.equal(classifyOrganizerPreviewItem(shortened), 'shortened')
  assert.equal(classifyOrganizerPreviewItem(coded), 'coded')

  const grouped = groupOrganizerPreviewItems([shortByFlag, shortByPrefixFallback, shortened, coded], '短视频')
  assert.deepEqual(grouped.shortVideo.map((i) => i.mediaFileId), [1, 2])
  assert.deepEqual(grouped.shortened.map((i) => i.mediaFileId), [3])
  assert.deepEqual(grouped.coded.map((i) => i.mediaFileId), [4])
})
