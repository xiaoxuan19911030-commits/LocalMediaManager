import assert from 'node:assert/strict'
import test from 'node:test'
import { resolvePlaybackSource } from '../src/services/playbackSource.ts'

test('LocalFile is only valid for Local mode', () => {
  const source = { type: 'LocalFile' as const, path: 'D:\\Movies\\sample.mp4', extension: '.mp4' }
  const local = resolvePlaybackSource(source, 'Local')
  assert.equal(local.type, 'LocalFile')
  assert.equal(local.path, source.path)
  assert.equal(local.extension, '.mp4')
  assert.equal(resolvePlaybackSource(source, 'Remote').type, 'Unavailable')
  assert.equal((resolvePlaybackSource(source, 'Remote') as { reason: string }).reason, 'RemoteUnsupported')
})

test('HttpStream wire source normalizes to RemoteStream for Remote and Web', () => {
  const source = { type: 'HttpStream' as const, url: '/api/videos/7/stream?ticket=x', mediaFileId: 9 }
  for (const mode of ['Remote', 'Web'] as const) {
    const resolved = resolvePlaybackSource(source, mode)
    assert.equal(resolved.type, 'RemoteStream')
    assert.equal(resolved.url, source.url)
    assert.equal(resolved.mediaFileId, 9)
  }
})

test('RemoteStream remains usable as a URL fallback when Local mode receives one', () => {
  const resolved = resolvePlaybackSource({ type: 'RemoteStream', url: 'https://nas.example/video' }, 'Local')
  assert.equal(resolved.type, 'RemoteStream')
  assert.equal(resolved.url, 'https://nas.example/video')
})

test('missing and invalid sources become explicit Unavailable results', () => {
  assert.equal((resolvePlaybackSource({ type: 'LocalFile' }, 'Local') as { reason: string }).reason, 'MissingFile')
  assert.equal((resolvePlaybackSource({ type: 'HttpStream', url: 'C:\\nas\\movie.mp4' }, 'Remote') as { reason: string }).reason, 'NoSource')
  assert.equal((resolvePlaybackSource({ type: 'Unavailable', reason: 'ServerUnreachable' }, 'Remote') as { reason: string }).reason, 'ServerUnreachable')
})
