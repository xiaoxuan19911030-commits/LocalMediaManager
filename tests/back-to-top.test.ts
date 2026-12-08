import test from 'node:test'
import assert from 'node:assert/strict'
import { BACK_TO_TOP_THRESHOLD, isBackToTopRoute, shouldShowBackToTop } from '../src/utils/backToTop.ts'

test('isBackToTopRoute matches only the 5 whitelisted long-scroll routes', () => {
  assert.equal(BACK_TO_TOP_THRESHOLD, 600)

  for (const allowed of ['/smart-organization', '/tasks', '/organizer', '/data-center', '/settings', '/tasks/']) {
    assert.equal(isBackToTopRoute(allowed), true, `Expected ${allowed} to be whitelisted`)
  }

  for (const excluded of [
    '/',
    '/media',
    '/movies/12',
    '/folder-collection/1',
    '/search',
    '/libraries',
    '/tags',
    '/tags/custom',
    '/actors',
    '/actors/42',
    '/favorites',
    '/history',
    '/ai-providers',
    '/metadata-repair',
  ]) {
    assert.equal(isBackToTopRoute(excluded), false, `Expected ${excluded} to be excluded`)
  }
})

test('shouldShowBackToTop triggers only strictly above 600px on whitelisted routes', () => {
  assert.equal(shouldShowBackToTop('/smart-organization', 0), false)
  assert.equal(shouldShowBackToTop('/smart-organization', 320), false)
  assert.equal(shouldShowBackToTop('/smart-organization', 600), false)
  assert.equal(shouldShowBackToTop('/smart-organization', 601), true)
  assert.equal(shouldShowBackToTop('/tasks', 1200), true)

  assert.equal(shouldShowBackToTop('/media', 1200), false)
  assert.equal(shouldShowBackToTop('/movies/1', 1200), false)
})
