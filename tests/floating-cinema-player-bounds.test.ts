import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import vm from 'node:vm'
import ts from 'typescript'

interface PlayerWindowRect {
  x: number
  y: number
  width: number
  height: number
}

interface AspectBounds {
  safeAspect: number
  availW: number
  availH: number
  minW: number
  maxW: number
}

function loadFloatingPlayerGeometry() {
  const source = readFileSync(new URL('../src/components/FloatingCinemaPlayer.tsx', import.meta.url), 'utf8')
  const start = source.indexOf('export const MIN_PLAYER_WIDTH')
  const end = source.indexOf('function readSubtitlePreference')
  assert.ok(start >= 0 && end > start, 'Failed to locate free-resize geometry helpers in FloatingCinemaPlayer.tsx')
  const slice = source
    .slice(start, end)
    .replace(/\bexport\s+/g, '')
  const compiled = ts.transpileModule(slice, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.None },
  }).outputText

  const store = new Map<string, string>()
  const context = vm.createContext({
    window: {
      innerWidth: 1536,
      innerHeight: 824,
      localStorage: {
        getItem: (k: string) => store.get(k) ?? null,
        setItem: (k: string, v: string) => { store.set(k, v) },
      },
    },
  }) as vm.Context & {
    MIN_PLAYER_WIDTH: number
    MIN_PLAYER_HEIGHT: number
    clampFreeRect: (rect: PlayerWindowRect, vw?: number, vh?: number) => PlayerWindowRect
  }

  vm.runInContext(
    `${compiled}\nglobalThis.MIN_PLAYER_WIDTH = MIN_PLAYER_WIDTH;\nglobalThis.MIN_PLAYER_HEIGHT = MIN_PLAYER_HEIGHT;\nglobalThis.clampFreeRect = clampFreeRect;`,
    context,
  )
  return { ...context, store }
}

const { MIN_PLAYER_WIDTH, MIN_PLAYER_HEIGHT, clampFreeRect } = loadFloatingPlayerGeometry()

test('player window resizes freely in width and height without aspect-ratio locking across desktop viewports', () => {
  const viewports = [
    { name: '720p (1280x720)', w: 1280, h: 720 },
    { name: '1080p@125% (1536x824)', w: 1536, h: 824 },
    { name: '1080p@150% (1280x680)', w: 1280, h: 680 },
    { name: '1440p (2560x1380)', w: 2560, h: 1380 },
  ]

  for (const vp of viewports) {
    // Wide user-chosen window stays wide regardless of portrait/landscape video content
    const wideRect = clampFreeRect({ x: 40, y: 40, width: 1080, height: 600 }, vp.w, vp.h)
    assert.ok(wideRect.width >= MIN_PLAYER_WIDTH)
    assert.ok(wideRect.height >= MIN_PLAYER_HEIGHT)
    assert.ok(wideRect.width <= vp.w - 16)
    assert.ok(wideRect.height <= vp.h - 16)
    assert.equal(wideRect.width % 2, 0)
    assert.equal(wideRect.height % 2, 0)

    // Independent horizontal shrink without altering height
    const narrowed = clampFreeRect({ x: 40, y: 40, width: 420, height: 600 }, vp.w, vp.h)
    assert.equal(narrowed.width, 420)
    assert.equal(narrowed.height, 600)

    // Independent vertical shrink without altering width
    const shortened = clampFreeRect({ x: 40, y: 40, width: 960, height: 320 }, vp.w, vp.h)
    assert.equal(shortened.width, 960)
    assert.equal(shortened.height, 320)

    // Minimum floor clamps at MIN_PLAYER_WIDTH x MIN_PLAYER_HEIGHT
    const minimum = clampFreeRect({ x: 0, y: 0, width: 120, height: 100 }, vp.w, vp.h)
    assert.equal(minimum.width, MIN_PLAYER_WIDTH)
    assert.equal(minimum.height, MIN_PLAYER_HEIGHT)
    assert.equal(minimum.x, 8)
    assert.equal(minimum.y, 8)
  }
})

test('oversized saved rect clamps cleanly into viewport bounds and keeps finite position', () => {
  const clamped = clampFreeRect({ x: 1400, y: 780, width: 1920, height: 1080 }, 1536, 824)
  assert.ok(clamped.width <= 1536 - 16)
  assert.ok(clamped.height <= 824 - 16)
  assert.ok(clamped.x >= 8 && clamped.x + clamped.width <= 1536 - 8)
  assert.ok(clamped.y >= 8 && clamped.y + clamped.height <= 824 - 8)
})
