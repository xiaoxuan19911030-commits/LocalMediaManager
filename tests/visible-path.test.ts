import assert from 'node:assert/strict'
import test from 'node:test'
import {
  formatVisibleDir,
  formatVisiblePath,
  formatVisiblePathsInText,
  resetVisiblePathMappings,
  setVisiblePathMappings,
} from '../src/utils/visiblePathFormat.ts'

test('maps container roots and subpaths to NAS semantic paths', () => {
  setVisiblePathMappings({
    enabled: true,
    mappings: [
      { containerPrefix: '/media-roots/abc123def456', displayPrefix: '存储空间 3 > 1000 > BCBC > 非常规影片' },
      { containerPrefix: '/media-storage', displayPrefix: '存储空间 2 > 媒体资源' },
      { containerPrefix: '/backup-storage', displayPrefix: '存储空间 4 > 备份' },
      { containerPrefix: '/data', displayPrefix: '存储空间 1 > @appdata > localmediamanager > data' },
    ],
  })
  try {
    assert.equal(formatVisiblePath('/media-roots/abc123def456/合集/demo.mp4'), '存储空间 3 > 1000 > BCBC > 非常规影片 > 合集 > demo.mp4')
    assert.equal(formatVisiblePath('/media-storage/MOVIE-77/MOVIE-77-screenshot-08-generated-1.jpg'), '存储空间 2 > 媒体资源 > MOVIE-77 > MOVIE-77-screenshot-08-generated-1.jpg')
    assert.equal(formatVisiblePath('/backup-storage/lmm.zip'), '存储空间 4 > 备份 > lmm.zip')
    assert.equal(formatVisiblePath('/data/MediaStorage/Previews/259LUXU-1624/01.jpg'), '存储空间 1 > @appdata > localmediamanager > data > MediaStorage > Previews > 259LUXU-1624 > 01.jpg')
    assert.equal(formatVisiblePath('/vol3/1000/Manual/test.mp4'), '存储空间 3 > 1000 > Manual > test.mp4')
    assert.equal(formatVisiblePath('/data2/other/file.jpg'), '/data2/other/file.jpg')
    assert.equal(formatVisiblePath('D:\\Videos\\SONE-001.mp4'), 'D:\\Videos\\SONE-001.mp4')
    assert.equal(formatVisiblePath('\\\\nas\\share\\demo.mkv'), '\\\\nas\\share\\demo.mkv')
    assert.equal(formatVisibleDir('/media-roots/abc123def456/合集/demo.mp4'), '存储空间 3 > 1000 > BCBC > 非常规影片 > 合集')
    assert.equal(formatVisiblePathsInText('SONE-001 · /media-roots/abc123def456/SONE-001.mp4'), 'SONE-001 · 存储空间 3 > 1000 > BCBC > 非常规影片 > SONE-001.mp4')
  } finally {
    resetVisiblePathMappings()
  }
})
