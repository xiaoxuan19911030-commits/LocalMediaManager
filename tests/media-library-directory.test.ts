import assert from 'node:assert/strict'
import test from 'node:test'
import { isMediaDirectoryUnavailableError, NAS_MEDIA_ROOT, normalizeNasMediaPath, selectMediaLibraryDirectory } from '../src/services/mediaLibraryDirectory.ts'

test('Web media library selection returns the stable media roots without calling the desktop chooser', async () => {
  let desktopCalls = 0
  const selected = await selectMediaLibraryDirectory(true, async () => {
    desktopCalls += 1
    return 'D:\\Movies'
  })

  assert.equal(selected, NAS_MEDIA_ROOT)
  assert.equal(selected, '/media-roots')
  assert.equal(desktopCalls, 0)
})

test('Desktop media library selection keeps the Tauri directory chooser result', async () => {
  let desktopCalls = 0
  const selected = await selectMediaLibraryDirectory(false, async () => {
    desktopCalls += 1
    return 'D:\\Movies'
  })

  assert.equal(selected, 'D:\\Movies')
  assert.equal(desktopCalls, 1)
})

test('Web media paths allow only /media-roots and its subdirectories', () => {
  assert.equal(normalizeNasMediaPath('/media-roots'), '/media-roots')
  assert.equal(normalizeNasMediaPath('/media-roots/nas/'), '/media-roots/nas')
  assert.equal(normalizeNasMediaPath(' /media-roots//pc '), '/media-roots/pc')
  assert.throws(() => normalizeNasMediaPath('/data'), /必须位于 \/media-roots 下/)
  assert.throws(() => normalizeNasMediaPath('/media-roots/../data'), /必须是 \/media-roots 或其子目录/)
  assert.throws(() => normalizeNasMediaPath('D:\\Movies'), /必须是 \/media-roots 或其子目录/)
})

test('fnOS authorization picker is only a recovery path for explicit mount errors', () => {
  assert.equal(isMediaDirectoryUnavailableError(new Error('当前媒体目录未授权，请先在 fnOS 应用设置中授权媒体目录。')), true)
  assert.equal(isMediaDirectoryUnavailableError(new Error('当前媒体存储尚未挂载，请先在 fnOS 应用设置中配置媒体目录。')), true)
  assert.equal(isMediaDirectoryUnavailableError(new Error('服务连接超时，请稍后重试。')), false)
  assert.equal(isMediaDirectoryUnavailableError(new Error('请求被拒绝。')), false)
})
