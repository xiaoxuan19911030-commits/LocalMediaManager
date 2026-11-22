import assert from 'node:assert/strict'
import test from 'node:test'
import { createOneShotRetry, ImageTicketUrlCache } from '../src/services/imageTicketCache.ts'

test('image ticket URL is reused until the refresh margin', () => {
  const cache = new ImageTicketUrlCache(15_000)
  cache.set('movie:1:image', { url: 'ticket-a', expiresAt: 120_000 })
  assert.equal(cache.get('movie:1:image', 100_000), 'ticket-a')
  assert.equal(cache.get('movie:1:image', 105_001), undefined)
})

test('expired entry is replaced by the refreshed ticket URL', () => {
  const cache = new ImageTicketUrlCache(15_000)
  cache.set('asset:9:image', { url: 'old', expiresAt: 10_000 })
  assert.equal(cache.get('asset:9:image', 10_000), undefined)
  cache.set('asset:9:image', { url: 'new', expiresAt: 40_000 })
  assert.equal(cache.get('asset:9:image', 10_000), 'new')
})

test('authentication recovery can execute only once', async () => {
  const retry = createOneShotRetry()
  let attempts = 0
  assert.equal(await retry.run(async () => { attempts++ }), true)
  assert.equal(await retry.run(async () => { attempts++ }), false)
  assert.equal(attempts, 1)
})

test('image ticket cache evicts least recently used entry beyond max capacity', () => {
  const cache = new ImageTicketUrlCache(15_000, 2)
  cache.set('a', { url: 'url-a', expiresAt: 100_000 })
  cache.set('b', { url: 'url-b', expiresAt: 100_000 })
  assert.equal(cache.get('a', 10_000), 'url-a')
  cache.set('c', { url: 'url-c', expiresAt: 100_000 })
  assert.equal(cache.size, 2)
  assert.equal(cache.get('a', 10_000), 'url-a')
  assert.equal(cache.get('b', 10_000), undefined)
  assert.equal(cache.get('c', 10_000), 'url-c')
})
