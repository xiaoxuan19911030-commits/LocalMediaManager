import { alpha, createTheme, type PaletteMode } from '@mui/material/styles'

export type UiSurfacePreset = 'light-classic' | 'light-ivory' | 'dark-cinema' | 'dark-navy'
export type UiAccentPreset = 'blue' | 'cyan' | 'indigo' | 'violet' | 'pink' | 'rose' | 'orange' | 'amber' | 'emerald' | 'teal'

export const UI_SURFACE_OPTIONS: readonly { value: UiSurfacePreset; label: string; mode: PaletteMode; bg: string; paper: string }[] = [
  { value: 'light-classic', label: '经典浅色', mode: 'light', bg: '#eff2f8', paper: '#ffffff' },
  { value: 'light-ivory', label: '温润暖白', mode: 'light', bg: '#f4f3ef', paper: '#ffffff' },
  { value: 'dark-cinema', label: '深邃影院', mode: 'dark', bg: '#0b0d12', paper: '#141824' },
  { value: 'dark-navy', label: '深海蓝调', mode: 'dark', bg: '#0a101d', paper: '#131d33' },
]

export const UI_ACCENT_OPTIONS: readonly { value: UiAccentPreset; label: string; light: string; dark: string; darkContrastText?: string }[] = [
  { value: 'blue', label: '科技蓝', light: '#007AFF', dark: '#2E86FF' },
  { value: 'cyan', label: '天青蓝', light: '#0891B2', dark: '#06B6D4', darkContrastText: '#06151a' },
  { value: 'indigo', label: '靛蓝紫', light: '#4F46E5', dark: '#6366F1' },
  { value: 'violet', label: '魅影紫', light: '#7C3AED', dark: '#8B5CF6' },
  { value: 'pink', label: '樱花粉', light: '#DB2777', dark: '#EC4899' },
  { value: 'rose', label: '玫瑰红', light: '#E11D48', dark: '#F43F5E' },
  { value: 'orange', label: '活力橙', light: '#EA580C', dark: '#F97316' },
  { value: 'amber', label: '琥珀金', light: '#D97706', dark: '#F59E0B', darkContrastText: '#111318' },
  { value: 'emerald', label: '翡翠绿', light: '#059669', dark: '#10B981', darkContrastText: '#071510' },
  { value: 'teal', label: '青柠绿', light: '#0D9488', dark: '#14B8A6', darkContrastText: '#061614' },
]

export function createLmmTheme(mode: PaletteMode, surfacePreset?: UiSurfacePreset, accentPreset: UiAccentPreset = 'blue') {
  const surface: UiSurfacePreset = surfacePreset ?? (mode === 'dark' ? 'dark-navy' : 'light-classic')
  const dark = mode === 'dark'
  const mobileMq = '@media (max-width: 899.95px), (orientation: landscape) and (max-height: 540px) and (max-width: 1024px)'
  const isCinema = surface === 'dark-cinema' && dark
  const isIvory = surface === 'light-ivory' && !dark
  const accentDef = UI_ACCENT_OPTIONS.find(item => item.value === accentPreset) ?? UI_ACCENT_OPTIONS[0]
  const primaryMain = dark ? accentDef.dark : accentDef.light
  const primaryContrastText = dark ? (accentDef.darkContrastText ?? '#ffffff') : '#ffffff'
  const secondaryMain = accentPreset === 'amber' || accentPreset === 'orange'
    ? (dark ? '#3B82F6' : '#2563EB')
    : (dark ? '#FF9F0A' : '#F59E0B')
  const surfaceBorder = isCinema
    ? 'rgba(255,255,255,.085)'
    : isIvory
      ? 'rgba(28,25,23,.09)'
      : (dark ? 'rgba(148,163,184,.14)' : 'rgba(15,23,42,.085)')
  const bgDefault = isCinema ? '#0b0d12' : isIvory ? '#f4f3ef' : (dark ? '#0a101d' : '#eff2f8')
  const bgPaper = isCinema ? '#141824' : isIvory ? '#ffffff' : (dark ? '#131d33' : '#ffffff')
  return createTheme({
    palette: {
      mode,
      primary: { main: primaryMain, contrastText: primaryContrastText },
      secondary: { main: secondaryMain },
      success: { main: dark ? '#30D158' : '#06943D' },
      error: { main: dark ? '#FF453A' : '#FF3B30' },
      divider: isIvory ? 'rgba(28,25,23,.085)' : (dark ? 'rgba(255,255,255,.08)' : 'rgba(15,23,42,.08)'),
      background: {
        default: bgDefault,
        paper: bgPaper,
      },
      ...(isIvory ? { text: { primary: '#1c1917', secondary: '#6b655e' } } : {}),
    },
    shape: { borderRadius: 12 },
    typography: {
      fontFamily:
        '-apple-system, BlinkMacSystemFont, "Microsoft YaHei UI", "Microsoft YaHei", Roboto, sans-serif',
      h4: { [mobileMq]: { fontSize: '1.3rem', lineHeight: 1.25 } },
      h5: { [mobileMq]: { fontSize: '1.08rem', lineHeight: 1.3, fontWeight: 750 } },
      h6: { [mobileMq]: { fontSize: '0.96rem', lineHeight: 1.3, fontWeight: 700 } },
      subtitle1: { [mobileMq]: { fontSize: '0.9rem', lineHeight: 1.35 } },
      subtitle2: { [mobileMq]: { fontSize: '0.82rem', lineHeight: 1.35 } },
      body1: { [mobileMq]: { fontSize: '0.875rem', lineHeight: 1.45 } },
      body2: { [mobileMq]: { fontSize: '0.8rem', lineHeight: 1.45 } },
      caption: { [mobileMq]: { fontSize: '0.7rem', lineHeight: 1.35 } },
      button: { textTransform: 'none', fontWeight: 600, [mobileMq]: { fontSize: '0.8rem' } },
    },
    components: {
      MuiCssBaseline: {
        styleOverrides: {
          '::-webkit-scrollbar': { width: 10, height: 10 },
          '::-webkit-scrollbar-track': {
            backgroundColor: dark ? 'rgba(255,255,255,.06)' : 'rgba(15,23,42,.06)',
          },
          '::-webkit-scrollbar-thumb': {
            backgroundColor: dark ? 'rgba(148,163,184,.50)' : 'rgba(71,85,105,.48)',
            borderRadius: 999,
            border: '2px solid transparent',
            backgroundClip: 'content-box',
            minHeight: 36,
          },
          '::-webkit-scrollbar-thumb:hover': {
            backgroundColor: dark ? 'rgba(203,213,225,.74)' : 'rgba(51,65,85,.72)',
          },
          '::-webkit-scrollbar-thumb:active': {
            backgroundColor: dark ? 'rgba(226,232,240,.90)' : 'rgba(30,41,59,.88)',
          },
        },
      },
      MuiButton: {
        defaultProps: { disableElevation: true },
        styleOverrides: {
          root: {
            borderRadius: 10,
            transition: 'transform .15s cubic-bezier(.2,.8,.2,1), scale .15s cubic-bezier(.2,.8,.2,1), box-shadow .2s ease, background-color .18s ease, border-color .18s ease',
            '&:active:not(:disabled)': { scale: '0.97' },
            '&.MuiButton-containedPrimary': {
              boxShadow: dark ? `0 4px 14px ${alpha(primaryMain, 0.28)}` : `0 4px 12px ${alpha(primaryMain, 0.22)}`,
              '&:hover': {
                boxShadow: dark ? `0 6px 20px ${alpha(primaryMain, 0.42)}` : `0 6px 18px ${alpha(primaryMain, 0.3)}`,
              },
            },
            '@media (prefers-reduced-motion: reduce)': { transition: 'none', '&:active:not(:disabled)': { scale: 'none' } },
            [mobileMq]: { padding: '4px 10px', minHeight: 32 },
          },
          sizeSmall: { [mobileMq]: { padding: '3px 8px', minHeight: 28, fontSize: '0.78rem' } },
        },
      },
      MuiIconButton: {
        styleOverrides: {
          root: {
            transition: 'transform .14s cubic-bezier(.2,.8,.2,1), scale .14s cubic-bezier(.2,.8,.2,1), background-color .18s ease, color .18s ease',
            '&:active:not(:disabled)': { scale: '0.92' },
            '@media (prefers-reduced-motion: reduce)': { transition: 'none', '&:active:not(:disabled)': { scale: 'none' } },
          },
        },
      },
      MuiPaper: {
        styleOverrides: {
          root: {
            backgroundImage: 'none',
            transition: 'border-color .2s ease, box-shadow .2s ease',
          },
          outlined: {
            borderColor: surfaceBorder,
            boxShadow: dark ? '0 4px 18px rgba(0,0,0,.22)' : '0 2px 10px rgba(15,23,42,.04)',
          },
        },
      },
      MuiCard: {
        styleOverrides: {
          root: {
            border: `1px solid ${surfaceBorder}`,
            boxShadow: dark ? '0 6px 22px rgba(0,0,0,.3)' : '0 3px 14px rgba(15,23,42,.05)',
          },
        },
      },
      MuiCardContent: {
        styleOverrides: {
          root: { [mobileMq]: { padding: 10, '&:last-child': { paddingBottom: 10 } } },
        },
      },
      MuiOutlinedInput: {
        styleOverrides: {
          root: {
            borderRadius: 10,
            backgroundColor: dark ? 'rgba(255,255,255,.035)' : 'rgba(15,23,42,.025)',
            transition: 'box-shadow .18s ease, border-color .18s ease, background-color .18s ease',
            '&:hover .MuiOutlinedInput-notchedOutline': {
              borderColor: dark ? 'rgba(255,255,255,.24)' : 'rgba(15,23,42,.24)',
            },
            '&.Mui-focused': {
              backgroundColor: dark ? 'rgba(255,255,255,.05)' : '#ffffff',
              boxShadow: `0 0 0 3px ${alpha(primaryMain, dark ? 0.22 : 0.14)}`,
            },
          },
          notchedOutline: {
            borderColor: surfaceBorder,
            transition: 'border-color .18s ease',
          },
        },
      },
      MuiChip: {
        styleOverrides: {
          root: {
            transition: 'background-color .18s ease, border-color .18s ease',
          },
          sizeSmall: { [mobileMq]: { height: 22, fontSize: '0.7rem' } },
        },
      },
      MuiDialog: {
        styleOverrides: {
          paper: {
            borderRadius: 16,
            border: `1px solid ${surfaceBorder}`,
            boxShadow: dark ? '0 24px 64px rgba(0,0,0,.62)' : '0 20px 50px rgba(15,23,42,.18)',
          },
        },
      },
      MuiBackdrop: {
        styleOverrides: {
          root: {
            backdropFilter: 'blur(5px)',
            WebkitBackdropFilter: 'blur(5px)',
          },
        },
      },
      MuiMenu: {
        styleOverrides: {
          paper: {
            borderRadius: 12,
            border: `1px solid ${surfaceBorder}`,
            backgroundColor: dark ? 'rgba(20,25,36,.92)' : 'rgba(255,255,255,.94)',
            backdropFilter: 'blur(14px)',
            WebkitBackdropFilter: 'blur(14px)',
            boxShadow: dark ? '0 14px 36px rgba(0,0,0,.5)' : '0 12px 30px rgba(15,23,42,.14)',
          },
        },
      },
      MuiMenuItem: {
        styleOverrides: {
          root: {
            borderRadius: 8,
            margin: '2px 6px',
            transition: 'background-color .14s ease',
          },
        },
      },
      MuiLinearProgress: {
        styleOverrides: {
          root: { borderRadius: 999 },
          bar: { borderRadius: 999 },
        },
      },
      MuiListItemButton: {
        styleOverrides: {
          root: {
            transition: 'background-color .16s ease, color .16s ease, transform .15s ease',
          },
        },
      },
      MuiTooltip: {
        styleOverrides: {
          tooltip: {
            borderRadius: 8,
            fontSize: '0.75rem',
            padding: '5px 10px',
            boxShadow: '0 6px 18px rgba(0,0,0,.28)',
          },
        },
      },
      MuiToggleButton: {
        styleOverrides: {
          sizeSmall: { [mobileMq]: { padding: '3px 8px', fontSize: '0.76rem' } },
        },
      },
      MuiDialogTitle: {
        styleOverrides: {
          root: { [mobileMq]: { padding: '12px 16px', fontSize: '1rem' } },
        },
      },
      MuiDialogContent: {
        styleOverrides: {
          root: { [mobileMq]: { padding: '12px 16px' } },
        },
      },
      MuiDialogActions: {
        styleOverrides: {
          root: { [mobileMq]: { padding: '8px 16px' } },
        },
      },
      MuiAlert: {
        styleOverrides: {
          root: { borderRadius: 10, [mobileMq]: { padding: '4px 10px', fontSize: '0.78rem' } },
        },
      },
      MuiBottomNavigationAction: {
        styleOverrides: {
          label: { [mobileMq]: { fontSize: '0.68rem', '&.Mui-selected': { fontSize: '0.7rem' } } },
        },
      },
      MuiSnackbar: {
        defaultProps: {
          anchorOrigin: { vertical: 'top', horizontal: 'center' },
        },
      },
    },
  })
}

