import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import ts from 'typescript'

type CoverCrop = { mode: string; focusX: number; focusY: number; manual: boolean }
type Scope = { coverCropForMovie: (id: number) => Promise<CoverCrop>; cancelPendingCoverCrops: () => void }

function harness() {
  const timers = new Map<number, () => void>()
  const requests: { ids: number[]; signal: AbortSignal; resolve: (value: Record<string, CoverCrop>) => void; reject: (error: Error) => void }[] = []
  let nextTimer = 0
  const fakeWindow = {
    setTimeout(callback: () => void, delay: number) {
      assert.equal(delay, 16)
      const id = ++nextTimer
      timers.set(id, callback)
      return id
    },
    clearTimeout(id: number) { timers.delete(id) },
  }
  const bridge = {
    coverCrops(ids: number[], signal: AbortSignal) {
      return new Promise<Record<string, CoverCrop>>((resolve, reject) => {
        requests.push({ ids, signal, resolve, reject })
        signal.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')), { once: true })
      })
    },
  }
  const source = readFileSync(resolve(import.meta.dirname, '../src/services/coverCropBatch.ts'), 'utf8')
  const compiled = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } }).outputText
  const module = {
    exports: {} as {
      createCoverCropScope: () => Scope
      getCachedCoverCrop: (id: number) => CoverCrop | undefined
      invalidateCoverCrop: (id: number) => void
      clearCoverCropCache: () => void
    },
  }
  const requireBridge = (name: string) => {
    assert.equal(name, '@/services/bridge')
    return { bridge }
  }
  new Function('require', 'module', 'exports', 'window', compiled)(requireBridge, module, module.exports, fakeWindow)
  const tick = () => {
    const callbacks = [...timers.values()]
    timers.clear()
    for (const callback of callbacks) callback()
  }
  return {
    createScope: module.exports.createCoverCropScope,
    getCachedCoverCrop: module.exports.getCachedCoverCrop,
    invalidateCoverCrop: module.exports.invalidateCoverCrop,
    clearCoverCropCache: module.exports.clearCoverCropCache,
    requests,
    timers,
    tick,
  }
}

const crop: CoverCrop = { mode: 'AutoFace', focusX: 0.4, focusY: 0.6, manual: false }

test('twenty rapid page changes discard old IDs and complete the latest page', async () => {
  const { createScope, requests, timers, tick } = harness()
  let previous: Scope | undefined
  const abandoned: Promise<unknown>[] = []
  for (let page = 1; page <= 20; page++) {
    previous?.cancelPendingCoverCrops()
    const scope = createScope()
    const pending = scope.coverCropForMovie(page)
    if (page < 20) abandoned.push(assert.rejects(pending, { name: 'AbortError' }))
    else {
      tick()
      assert.deepEqual(requests.map(request => request.ids), [[20]])
      requests[0].resolve({ '20': crop })
      assert.deepEqual(await pending, crop)
    }
    previous = scope
  }
  await Promise.all(abandoned)
  assert.equal(timers.size, 0)
})

test('aborted in-flight IDs do not reappear at a 16ms cadence', async () => {
  const { createScope, requests, timers, tick } = harness()
  const old = createScope()
  const pending = old.coverCropForMovie(25)
  tick()
  assert.deepEqual(requests[0].ids, [25])
  old.cancelPendingCoverCrops()
  await assert.rejects(pending, { name: 'AbortError' })
  await Promise.resolve()
  await Promise.resolve()
  assert.equal(requests[0].signal.aborted, true)
  assert.equal(timers.size, 0)
  tick()
  assert.equal(requests.length, 1)
  const current = createScope()
  const replacement = current.coverCropForMovie(25)
  tick()
  assert.deepEqual(requests[1].ids, [25])
  requests[1].resolve({ '25': crop })
  assert.deepEqual(await replacement, crop)
})

test('same-movie waiters deduplicate and another component scope survives cancellation', async () => {
  const { createScope, requests, tick } = harness()
  const wall = createScope()
  const other = createScope()
  const first = wall.coverCropForMovie(101)
  const second = wall.coverCropForMovie(101)
  const unrelated = other.coverCropForMovie(202)
  tick()
  assert.deepEqual(requests.map(request => request.ids), [[101], [202]])
  wall.cancelPendingCoverCrops()
  await Promise.all([assert.rejects(first, { name: 'AbortError' }), assert.rejects(second, { name: 'AbortError' })])
  assert.equal(requests[1].signal.aborted, false)
  requests[1].resolve({ '202': crop })
  assert.deepEqual(await unrelated, crop)
  const again = other.coverCropForMovie(202)
  assert.deepEqual(await again, crop)
  assert.equal(requests.length, 2)
})

test('new IDs wait for the active batch and server errors reject without replay', async () => {
  const { createScope, requests, timers, tick } = harness()
  const scope = createScope()
  const first = scope.coverCropForMovie(301)
  tick()
  const second = scope.coverCropForMovie(302)
  assert.equal(timers.size, 0)
  requests[0].resolve({ '301': crop })
  assert.deepEqual(await first, crop)
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(timers.size, 1)
  tick()
  assert.deepEqual(requests[1].ids, [302])
  requests[1].reject(new Error('real server failure'))
  await assert.rejects(second, /real server failure/)
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(timers.size, 0)
})

test('getCachedCoverCrop synchronously reads resolved crop after page remount until invalidated', async () => {
  const { createScope, getCachedCoverCrop, invalidateCoverCrop, clearCoverCropCache, requests, tick } = harness()
  assert.equal(getCachedCoverCrop(404), undefined)
  const scope = createScope()
  const pending = scope.coverCropForMovie(404)
  tick()
  requests[0].resolve({ '404': crop })
  assert.deepEqual(await pending, crop)
  assert.deepEqual(getCachedCoverCrop(404), crop)

  invalidateCoverCrop(404)
  assert.equal(getCachedCoverCrop(404), undefined)

  const second = createScope().coverCropForMovie(405)
  tick()
  requests[1].resolve({ '405': crop })
  assert.deepEqual(await second, crop)
  assert.deepEqual(getCachedCoverCrop(405), crop)
  clearCoverCropCache()
  assert.equal(getCachedCoverCrop(405), undefined)
})
