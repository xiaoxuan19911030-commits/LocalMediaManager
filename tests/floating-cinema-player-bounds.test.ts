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
  const start = source.indexOf('const PLAYBACK_RATES')
  const end = source.indexOf('export function FloatingCinemaPlayer')
  assert.ok(start >= 0 && end > start, 'Failed to locate geometry helpers in FloatingCinemaPlayer.tsx')
  const slice = source
    .slice(start, end)
    .replace(/\bexport\s+/g, '')
    .replace(/const PLAYBACK_RATES[\s\S]*?as const\s*\r?\n/, '')
    .replace(/export interface FloatingCinemaPlayerProps[\s\S]*?\r?\n\}\r?\n/, '')
    .replace(/function formatMediaTime[\s\S]*?\r?\n\}\r?\n/, '')
    .replace(/function buildStreamSrc[\s\S]*?\r?\n\}\r?\n/, '')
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
    computeAspectBounds: (aspect: number, vw?: number, vh?: number) => AspectBounds
    fitAspectRect: (rect: PlayerWindowRect, aspect: number, vw?: number, vh?: number) => PlayerWindowRect
    computeInitialRectForAspect: (
      aspect: number,
      landscapeRect: PlayerWindowRect,
      rememberSize: boolean,
      rememberPosition: boolean,
      vw?: number,
      vh?: number,
    ) => PlayerWindowRect
  }

  vm.runInContext(
    `${compiled}\nglobalThis.computeAspectBounds = computeAspectBounds;\nglobalThis.fitAspectRect = fitAspectRect;\nglobalThis.computeInitialRectForAspect = computeInitialRectForAspect;`,
    context,
  )
  return { ...context, store }
}

const { computeAspectBounds, fitAspectRect, computeInitialRectForAspect, store } = loadFloatingPlayerGeometry()

test('portrait, square, landscape, and ultrawide videos remain freely resizable across desktop viewports', () => {
  const aspects = [
    { name: 'portrait 9:16', ratio: 1078 / 1920 },
    { name: 'ultra-tall 9:20', ratio: 0.45 },
    { name: 'square 1:1', ratio: 1 },
    { name: 'landscape 16:9', ratio: 16 / 9 },
    { name: 'ultrawide 21:9', ratio: 21 / 9 },
  ]
  const viewports = [
    { name: '720p (1280x720)', w: 1280, h: 720 },
    { name: '1080p@125% (1536x824)', w: 1536, h: 824 },
    { name: '1080p@150% (1280x680)', w: 1280, h: 680 },
    { name: '1440p (2560x1380)', w: 2560, h: 1380 },
  ]

  for (const vp of viewports) {
    for (const aspect of aspects) {
      const bounds = computeAspectBounds(aspect.ratio, vp.w, vp.h)
      assert.ok(
        bounds.minW < bounds.maxW,
        `${aspect.name} @ ${vp.name}: minW (${bounds.minW}) must be strictly smaller than maxW (${bounds.maxW})`,
      )

      const smallest = fitAspectRect({ x: 40, y: 40, width: bounds.minW, height: bounds.minW / aspect.ratio }, aspect.ratio, vp.w, vp.h)
      const largest = fitAspectRect({ x: 40, y: 40, width: bounds.maxW, height: bounds.maxW / aspect.ratio }, aspect.ratio, vp.w, vp.h)

      assert.ok(largest.width > smallest.width, `${aspect.name} @ ${vp.name}: largest.width must exceed smallest.width`)
      for (const rect of [smallest, largest]) {
        assert.equal(rect.width % 2, 0, `${aspect.name} @ ${vp.name}: even width required`)
        assert.equal(rect.height % 2, 0, `${aspect.name} @ ${vp.name}: even height required`)
        assert.ok(rect.width <= vp.w - 16, `${aspect.name} @ ${vp.name}: width exceeds viewport`)
        assert.ok(rect.height <= vp.h - 16, `${aspect.name} @ ${vp.name}: height exceeds viewport`)
        const actualRatio = rect.width / rect.height
        assert.ok(
          Math.abs(actualRatio - bounds.safeAspect) <= 0.03,
          `${aspect.name} @ ${vp.name}: aspect drift ${actualRatio} vs ${bounds.safeAspect}`,
        )
      }
    }
  }
})

test('portrait and landscape remembered window sizes remain isolated', () => {
  store.clear()
  const landscapeRect = { x: 100, y: 80, width: 960, height: 540 }

  // First portrait open centers cleanly without inheriting 960px landscape width
  const portraitDefault = computeInitialRectForAspect(1078 / 1920, landscapeRect, true, true, 1536, 824)
  assert.ok(portraitDefault.height <= 824 - 16)
  assert.ok(portraitDefault.width < 460)

  // Saving custom portrait size restores only for portrait, while landscape keeps 960x540
  store.set('lmm.portraitPlayerRect.v1', JSON.stringify({ x: 120, y: 60, width: 300, height: 534 }))
  const portraitRestored = computeInitialRectForAspect(1078 / 1920, landscapeRect, true, true, 1536, 824)
  assert.equal(portraitRestored.width, 300)
  assert.equal(portraitRestored.height, 534)

  const landscapeRestored = computeInitialRectForAspect(16 / 9, landscapeRect, true, true, 1536, 824)
  assert.equal(landscapeRestored.width, 960)
  assert.equal(landscapeRestored.height, 540)
})
