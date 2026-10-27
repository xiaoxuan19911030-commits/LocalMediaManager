import test from 'node:test'
import assert from 'node:assert/strict'
import { rewriteInternalBridgeAssetUrl } from '../src/services/clientPlatform.ts'

test('routes NAS container loopback image URLs through the Web Gateway prefix', () => {
  assert.equal(
    rewriteInternalBridgeAssetUrl(
      'http://127.0.0.1:47831/api/images/2632/primary?variant=thumbnail&ticket=abc#poster',
      'http://192.168.3.17:5666/app/localmediamanager',
    ),
    'http://192.168.3.17:5666/app/localmediamanager/api/images/2632/primary?variant=thumbnail&ticket=abc#poster',
  )
})

test('routes the Remote Bridge loopback port but preserves external origins', () => {
  assert.equal(
    rewriteInternalBridgeAssetUrl('http://localhost:47931/api/actors/7/image', 'https://nas.example/app/localmediamanager'),
    'https://nas.example/app/localmediamanager/api/actors/7/image',
  )
  const external = 'https://images.example/poster.jpg?size=small'
  assert.equal(rewriteInternalBridgeAssetUrl(external, 'https://nas.example/app/localmediamanager'), external)
  assert.equal(
    rewriteInternalBridgeAssetUrl('http://127.0.0.1:3000/image.png', 'https://nas.example/app/localmediamanager'),
    'http://127.0.0.1:3000/image.png',
  )
})
