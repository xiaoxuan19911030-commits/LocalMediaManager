import { CssBaseline, ThemeProvider } from '@mui/material'
import { createContext, type PropsWithChildren, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import { bridge } from '@/services/bridge'
import { createLmmTheme, type UiAccentPreset, type UiSurfacePreset } from './theme'

type ColorMode = 'light' | 'dark'
const ColorModeContext = createContext<{
  mode: ColorMode
  setMode: (mode: ColorMode) => void
  surfacePreset: UiSurfacePreset
  setSurfacePreset: (preset: UiSurfacePreset) => void
  accentPreset: UiAccentPreset
  setAccentPreset: (accent: UiAccentPreset) => void
} | null>(null)
const themeModeStorageKey = 'lmm-theme-mode'
const surfacePresetStorageKey = 'lmm-ui-surface-preset'
const accentPresetStorageKey = 'lmm-ui-accent-preset'

function readStoredMode(): ColorMode {
  try {
    const stored = window.localStorage.getItem(themeModeStorageKey)
    return stored === 'light' || stored === 'dark' ? stored : 'dark'
  } catch {
    return 'dark'
  }
}

function readStoredSurface(fallbackMode: ColorMode): UiSurfacePreset {
  try {
    const stored = window.localStorage.getItem(surfacePresetStorageKey)
    if (stored === 'light-classic' || stored === 'light-ivory' || stored === 'dark-cinema' || stored === 'dark-navy') return stored
  } catch {
    // ignore storage errors
  }
  return fallbackMode === 'light' ? 'light-classic' : 'dark-navy'
}

function readStoredAccent(): UiAccentPreset {
  try {
    const stored = window.localStorage.getItem(accentPresetStorageKey)
    if (
      stored === 'blue' || stored === 'cyan' || stored === 'indigo' || stored === 'violet'
      || stored === 'pink' || stored === 'rose' || stored === 'orange' || stored === 'amber'
      || stored === 'emerald' || stored === 'teal'
    ) return stored
  } catch {
    // ignore storage errors
  }
  return 'blue'
}

export function LmmThemeProvider({ children }: PropsWithChildren) {
  const [mode, setModeState] = useState<ColorMode>(readStoredMode)
  const [surfacePreset, setSurfacePresetState] = useState<UiSurfacePreset>(() => readStoredSurface(readStoredMode()))
  const [accentPreset, setAccentPresetState] = useState<UiAccentPreset>(readStoredAccent)

  const setMode = useCallback((next: ColorMode) => {
    setModeState(next)
    setSurfacePresetState(prev => {
      const aligned: UiSurfacePreset = next === 'light'
        ? (prev.startsWith('light-') ? prev : 'light-classic')
        : (prev.startsWith('dark-') ? prev : 'dark-navy')
      try { window.localStorage.setItem(surfacePresetStorageKey, aligned) } catch { /* best effort */ }
      return aligned
    })
    try { window.localStorage.setItem(themeModeStorageKey, next) } catch { /* best effort */ }
  }, [])

  const setSurfacePreset = useCallback((next: UiSurfacePreset) => {
    setSurfacePresetState(next)
    const nextMode: ColorMode = next.startsWith('light-') ? 'light' : 'dark'
    setModeState(nextMode)
    try {
      window.localStorage.setItem(surfacePresetStorageKey, next)
      window.localStorage.setItem(themeModeStorageKey, nextMode)
    } catch { /* best effort */ }
  }, [])

  const setAccentPreset = useCallback((next: UiAccentPreset) => {
    setAccentPresetState(next)
    try { window.localStorage.setItem(accentPresetStorageKey, next) } catch { /* best effort */ }
  }, [])

  useEffect(() => {
    void bridge.allSettings().then(settings => {
      const next = settings.appearance.themeMode
      let hasUserSurface = false
      try { hasUserSurface = Boolean(window.localStorage.getItem(surfacePresetStorageKey)) } catch { /* ignore */ }
      if (!hasUserSurface) {
        setModeState(next)
        setSurfacePresetState(next === 'light' ? 'light-classic' : 'dark-navy')
        try { window.localStorage.setItem(themeModeStorageKey, next) } catch { /* best effort */ }
      }
    }).catch(() => undefined)
  }, [])

  const value = useMemo(
    () => ({ mode, setMode, surfacePreset, setSurfacePreset, accentPreset, setAccentPreset }),
    [mode, setMode, surfacePreset, setSurfacePreset, accentPreset, setAccentPreset],
  )
  const theme = useMemo(() => createLmmTheme(mode, surfacePreset, accentPreset), [mode, surfacePreset, accentPreset])
  return <ColorModeContext.Provider value={value}>
    <ThemeProvider theme={theme}><CssBaseline />{children}</ThemeProvider>
  </ColorModeContext.Provider>
}

export function useColorMode() {
  const value = useContext(ColorModeContext)
  if (!value) throw new Error('Color mode provider is missing')
  return value
}
