import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import vm from 'node:vm'
import ts from 'typescript'
import { resolvePlaybackSource } from '../src/services/playbackSource.ts'

function loadPlaybackUrlResolver() {
  const source = readFileSync(new URL('../src/services/desktopPlayback.ts', import.meta.url), 'utf8')
  const implementation = source.match(/export function resolvePlaybackUrl[\s\S]*?\r?\n}\r?\n/)?.[0]
  assert.ok(implementation, 'desktop playback URL resolver must exist')
  const compiled = ts.transpileModule(implementation.replace('export ', ''), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.None },
  }).outputText
  const context = vm.createContext({ URL }) as vm.Context & { resolvePlaybackUrl?: (url: string, base: string, web: boolean) => string }
  vm.runInContext(`${compiled}\nglobalThis.resolvePlaybackUrl = resolvePlaybackUrl`, context)
  assert.ok(context.resolvePlaybackUrl)
  return context.resolvePlaybackUrl
}

const resolvePlaybackUrl = loadPlaybackUrlResolver()

test('Web playback preserves the fnOS application prefix for stream-ticket URLs', () => {
  const base = 'http://192.168.3.17:5666/app/localmediamanager'
  const resolved = resolvePlaybackUrl('/api/videos/868/stream?ticket=test', base, true)
  assert.equal(resolved, `${base}/api/videos/868/stream?ticket=test`)
  assert.notEqual(new URL(resolved).pathname, '/api/videos/868/stream')
})

test('Web playback resolves stream URLs without dropping the application prefix', () => {
  const base = 'http://nas.test/app/localmediamanager'
  assert.equal(
    resolvePlaybackUrl('/api/videos/7/stream', base, true),
    'http://nas.test/app/localmediamanager/api/videos/7/stream',
  )
})

test('Desktop Local playback URL behavior remains unchanged', () => {
  const base = 'http://127.0.0.1:47831'
  assert.equal(resolvePlaybackUrl('https://nas.test/api/videos/7/stream', base, false), 'https://nas.test/api/videos/7/stream')
})

test('Remote playback keeps absolute server URLs unchanged', () => {
  const base = 'https://nas.test:47831'
  assert.equal(resolvePlaybackUrl('https://nas.test:47831/api/videos/7/stream?ticket=x', base, false), 'https://nas.test:47831/api/videos/7/stream?ticket=x')
})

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
  const source = { type: 'HttpStream' as const, url: '/api/videos/7/stream?ticket=x', mediaFileId: 9, fnosHostPath: '/vol1/1000/movies/7.mp4' }
  for (const mode of ['Remote', 'Web'] as const) {
    const resolved = resolvePlaybackSource(source, mode)
    assert.equal(resolved.type, 'RemoteStream')
    assert.equal(resolved.url, source.url)
    assert.equal(resolved.mediaFileId, 9)
    assert.equal(resolved.fnosHostPath, '/vol1/1000/movies/7.mp4')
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
