import assert from 'node:assert/strict'
import test from 'node:test'

const storage = new Map<string, string>()
Object.assign(globalThis, {
  window: {
    localStorage: { getItem: (key: string) => storage.get(key) ?? null, setItem: (key: string, value: string) => storage.set(key, value) },
    setTimeout,
    clearTimeout,
  },
})

const diagnostics = await import('../src/services/performanceDiagnostics.ts')

test('performance diagnostics are disabled by default and persist locally', () => {
  assert.equal(diagnostics.performanceDiagnosticsEnabled(), false)
  diagnostics.savePerformanceDiagnosticsPreference(true)
  assert.equal(diagnostics.performanceDiagnosticsEnabled(), true)
})

test('operation IDs link child events and sensitive extra fields are removed', async () => {
  const batches: diagnostics.PerformanceEvent[][] = []
  diagnostics.configurePerformanceEventSink(async events => { batches.push(events) })
  const operation = diagnostics.beginPerformanceOperation('MovieWall', 'Open')
  operation.event('API_RETURN', 20, 'Success', 48, { route: '/api/search', token: 'must-not-log' })
  operation.complete('Success', 48)
  await diagnostics.flushPerformanceEvents()
  assert.equal(batches.flat().length, 3)
  const operationId = batches.flat()[0].operationId
  assert.ok(operationId)
  assert.ok(batches.flat().every(item => item.operationId === operationId))
  assert.equal('token' in (batches.flat()[1].extra ?? {}), false)
})

test('disabling diagnostics stops detailed recording', async () => {
  diagnostics.savePerformanceDiagnosticsPreference(false)
  const batches: diagnostics.PerformanceEvent[][] = []
  diagnostics.configurePerformanceEventSink(async events => { batches.push(events) })
  diagnostics.beginPerformanceOperation('MovieWall', 'Open').complete()
  await diagnostics.flushPerformanceEvents()
  assert.equal(batches.length, 0)
})

test('request context is scoped to the current task and completion is idempotent', async () => {
  diagnostics.savePerformanceDiagnosticsPreference(true)
  const batches: diagnostics.PerformanceEvent[][] = []
  diagnostics.configurePerformanceEventSink(async events => { batches.push(events) })
  const operation = diagnostics.beginPerformanceOperation('MovieWall', 'Refresh')
  assert.equal(diagnostics.performanceOperationHeaders()['X-LMM-Operation-Id'], operation.operationId)
  await Promise.resolve()
  assert.deepEqual(diagnostics.performanceOperationHeaders(), {})
  operation.complete()
  operation.complete()
  await diagnostics.flushPerformanceEvents()
  assert.equal(batches.flat().filter(item => item.stage === 'UI_COMPLETE').length, 1)
})
