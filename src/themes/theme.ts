import { createTheme, type PaletteMode } from '@mui/material/styles'

export function createLmmTheme(mode: PaletteMode) {
  const dark = mode === 'dark'
  const mobileMq = '@media (max-width: 899.95px), (orientation: landscape) and (max-height: 540px) and (max-width: 1024px)'
  return createTheme({
    palette: {
      mode,
      primary: { main: dark ? '#0A84FF' : '#007AFF' },
      secondary: { main: dark ? '#FF9F0A' : '#FC9B76' },
      success: { main: dark ? '#30D158' : '#06943D' },
      error: { main: dark ? '#FF453A' : '#FF3B30' },
      background: {
        default: dark ? '#0f1117' : '#f5f5f7',
        paper: dark ? '#181b23' : '#ffffff',
      },
    },
    shape: { borderRadius: 10 },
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
      MuiButton: {
        defaultProps: { disableElevation: true },
        styleOverrides: {
          root: { [mobileMq]: { padding: '4px 10px', minHeight: 32 } },
          sizeSmall: { [mobileMq]: { padding: '3px 8px', minHeight: 28, fontSize: '0.78rem' } },
        },
      },
      MuiPaper: {
        styleOverrides: {
          root: { backgroundImage: 'none' },
        },
      },
      MuiCard: {
        styleOverrides: {
          root: {
            border: `1px solid ${dark ? 'rgba(255,255,255,.08)' : 'rgba(15,23,42,.09)'}`,
            boxShadow: 'none',
          },
        },
      },
      MuiCardContent: {
        styleOverrides: {
          root: { [mobileMq]: { padding: 10, '&:last-child': { paddingBottom: 10 } } },
        },
      },
      MuiChip: {
        styleOverrides: {
          sizeSmall: { [mobileMq]: { height: 22, fontSize: '0.7rem' } },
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
          root: { [mobileMq]: { padding: '4px 10px', fontSize: '0.78rem' } },
        },
      },
      MuiBottomNavigationAction: {
        styleOverrides: {
          label: { [mobileMq]: { fontSize: '0.68rem', '&.Mui-selected': { fontSize: '0.7rem' } } },
        },
      },
    },
  })
}

