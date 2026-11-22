import { CssBaseline, ThemeProvider } from '@mui/material'
import { createContext, type PropsWithChildren, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import { bridge } from '@/services/bridge'
import { createLmmTheme } from './theme'

type ColorMode = 'light' | 'dark'
const ColorModeContext = createContext<{ mode: ColorMode; setMode: (mode: ColorMode) => void } | null>(null)
const themeModeStorageKey = 'lmm-theme-mode'

function readStoredMode(): ColorMode {
  try {
    const stored = window.localStorage.getItem(themeModeStorageKey)
    return stored === 'light' || stored === 'dark' ? stored : 'dark'
  } catch {
    return 'dark'
  }
}

export function LmmThemeProvider({ children }: PropsWithChildren) {
  const [mode, setModeState] = useState<ColorMode>(readStoredMode)
  const setMode = useCallback((next: ColorMode) => {
    setModeState(next)
    try { window.localStorage.setItem(themeModeStorageKey, next) } catch { /* best effort */ }
  }, [])
  useEffect(() => {
    void bridge.allSettings().then(settings => {
      const next = settings.appearance.themeMode
      setModeState(next)
      try { window.localStorage.setItem(themeModeStorageKey, next) } catch { /* best effort */ }
    }).catch(() => undefined)
  }, [])
  const value = useMemo(() => ({ mode, setMode }), [mode, setMode])
  const theme = useMemo(() => createLmmTheme(mode), [mode])
  return <ColorModeContext.Provider value={value}>
    <ThemeProvider theme={theme}><CssBaseline />{children}</ThemeProvider>
  </ColorModeContext.Provider>
}

export function useColorMode() {
  const value = useContext(ColorModeContext)
  if (!value) throw new Error('Color mode provider is missing')
  return value
}
