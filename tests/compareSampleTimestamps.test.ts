import assert from 'node:assert/strict'
import test from 'node:test'
import { computeAlignedCompareTimestamps, computeSampleTimestamps } from '../src/utils/compareSampleTimestamps.ts'

test('computeSampleTimestamps distributes 3 distinct ratios across duration and handles 0 duration', () => {
  assert.deepEqual(computeSampleTimestamps(1000, 0), [200, 500, 800])
  assert.deepEqual(computeSampleTimestamps(0, 0), [null])
})

test('computeAlignedCompareTimestamps aligns frame offsets when >=2 entries matched on matchedSecond > 0', () => {
  const result = computeAlignedCompareTimestamps([
    { id: 1, durationSeconds: 1000, matchedSecond: 300, recommendedKeep: true },
    { id: 2, durationSeconds: 1200, matchedSecond: 320 },
  ])
  // Anchor starts at matchedSecond (300) then ratios [0.2, 0.5], entry 2 shifts by +20s -> [320, 220, 520]
  assert.deepEqual(result.get(1), [300, 200, 500])
  assert.deepEqual(result.get(2), [320, 220, 520])
})

test('computeAlignedCompareTimestamps falls back to independent ratios when distinct or unmatched', () => {
  const onlyOneMatched = computeAlignedCompareTimestamps([
    { id: 10, durationSeconds: 1000, matchedSecond: 300 },
    { id: 11, durationSeconds: 1000, matchedSecond: 0 },
  ])
  assert.deepEqual(onlyOneMatched.get(10), [300, 200, 500])
  assert.deepEqual(onlyOneMatched.get(11), [200, 500, 800])

  const allUnmatched = computeAlignedCompareTimestamps([
    { id: 20, durationSeconds: 1000, matchedSecond: null },
    { id: 21, durationSeconds: 2000, matchedSecond: undefined },
  ])
  assert.deepEqual(allUnmatched.get(20), [200, 500, 800])
  assert.deepEqual(allUnmatched.get(21), [400, 1000, 1600])
})
