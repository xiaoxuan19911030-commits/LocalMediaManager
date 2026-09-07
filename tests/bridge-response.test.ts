import assert from 'node:assert/strict'
import test from 'node:test'
import { readSuccessfulJson } from '../src/services/bridgeResponse.ts'

test('successful empty responses are accepted for management actions', async () => {
  const result = await readSuccessfulJson<void>(new Response(null, { status: 200 }))
  assert.equal(result, undefined)
})

test('successful JSON responses keep their existing behavior', async () => {
  const result = await readSuccessfulJson<{ status: string }>(Response.json({ status: 'ok' }))
  assert.deepEqual(result, { status: 'ok' })
})
