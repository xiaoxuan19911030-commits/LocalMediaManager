import NavigateBeforeRoundedIcon from '@mui/icons-material/NavigateBeforeRounded'
import NavigateNextRoundedIcon from '@mui/icons-material/NavigateNextRounded'
import { Box, Button, CircularProgress, IconButton, Paper, Stack, TextField, Tooltip, Typography, useMediaQuery } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { bridge } from '@/services/bridge'

function isPaginationShortcutBlocked(event: KeyboardEvent) {
  if (document.querySelector('.MuiModal-root, .MuiPopover-root')) return true
  const target = event.target
  if (!(target instanceof HTMLElement)) return false
  if (target.isContentEditable) return true
  const tag = target.tagName.toLowerCase()
  if (tag === 'input' || tag === 'textarea' || tag === 'select') return true
  const role = target.getAttribute('role')
  if (role === 'textbox' || role === 'combobox' || role === 'spinbutton') return true
  return Boolean(target.closest('[contenteditable="true"], input, textarea, select, [role="textbox"], [role="combobox"], [role="spinbutton"]'))
}

export function FloatingPagination({
  page,
  totalPages,
  onPageChange,
  focusSignal = 0,
  enableKeyboardShortcuts = true,
  loading = false,
  inline = false,
}: {
  page: number
  totalPages: number
  onPageChange: (page: number) => void
  focusSignal?: number
  enableKeyboardShortcuts?: boolean
  loading?: boolean
  inline?: boolean
}) {
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState(String(page))
  const [shortcutsEnabled, setShortcutsEnabled] = useState(true)
  const isMobileLandscape = useMediaQuery('(orientation: landscape) and (max-height:540px) and (max-width:1024px)')
  const inputRef = useRef<HTMLInputElement | null>(null)
  const onPageChangeRef = useRef(onPageChange)
  onPageChangeRef.current = onPageChange

  useEffect(() => {
    if (!enableKeyboardShortcuts) return
    let active = true
    void bridge.allSettings()
      .then((settings) => {
        if (active) setShortcutsEnabled(settings.system?.globalShortcutsEnabled ?? true)
      })
      .catch(() => undefined)
    const onSettingsUpdated = (event: Event) => {
      const detail = (event as CustomEvent<{ system?: { globalShortcutsEnabled?: boolean } }>).detail
      if (detail?.system !== undefined) setShortcutsEnabled(detail.system.globalShortcutsEnabled ?? true)
    }
    window.addEventListener('lmm:settings-updated', onSettingsUpdated)
    return () => {
      active = false
      window.removeEventListener('lmm:settings-updated', onSettingsUpdated)
    }
  }, [enableKeyboardShortcuts])

  useEffect(() => {
    if (!enableKeyboardShortcuts || !shortcutsEnabled || editing) return
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || isPaginationShortcutBlocked(event)) return
      if (event.ctrlKey && event.key.toLowerCase() === 'g') {
        event.preventDefault()
        setEditing(true)
        return
      }
      if (event.ctrlKey || event.altKey || event.metaKey) return
      if (event.key === 'ArrowLeft' && page > 1) {
        event.preventDefault()
        onPageChangeRef.current(page - 1)
      } else if (event.key === 'ArrowRight' && page < totalPages) {
        event.preventDefault()
        onPageChangeRef.current(page + 1)
      }
    }
    window.addEventListener('keydown', handleKeyDown)
    return () => window.removeEventListener('keydown', handleKeyDown)
  }, [editing, enableKeyboardShortcuts, page, shortcutsEnabled, totalPages])

  useEffect(() => {
    if (!editing) setDraft(String(page))
  }, [editing, page])
  useEffect(() => {
    if (focusSignal <= 0) return
    setEditing(true)
  }, [focusSignal])
  useEffect(() => {
    if (!editing) return
    window.requestAnimationFrame(() => {
      inputRef.current?.focus()
      inputRef.current?.select()
    })
  }, [editing])

  const commit = () => {
    const value = Number.parseInt(draft, 10)
    if (Number.isFinite(value) && value >= 1 && value <= totalPages) onPageChange(value)
    setEditing(false)
    setDraft(String(page))
  }
  const showShortcutHints = !enableKeyboardShortcuts || shortcutsEnabled

  const pill = <Paper elevation={inline ? 2 : 8} sx={{
    ...(inline ? {
      display: 'inline-flex',
    } : {
      position: 'fixed',
      left: isMobileLandscape ? '50%' : { xs: '50%', md: 'auto' },
      right: isMobileLandscape ? 'auto' : { xs: 'auto', md: 24 },
      transform: isMobileLandscape ? 'translateX(-50%)' : { xs: 'translateX(-50%)', md: 'none' },
      bottom: isMobileLandscape ? 'calc(48px + env(safe-area-inset-bottom))' : { xs: 'calc(58px + env(safe-area-inset-bottom))', md: 24 },
      zIndex: theme => theme.zIndex.appBar - 1,
    }),
    borderRadius: 999,
    px: { xs: 0.25, md: 0.75 },
    py: { xs: 0.15, md: 0.5 },
    bgcolor: theme => theme.palette.mode === 'dark' ? 'rgba(13,17,26,.82)' : 'rgba(255,255,255,.88)',
    border: 1,
    borderColor: 'divider',
    boxShadow: theme => theme.palette.mode === 'dark' ? '0 12px 32px rgba(0,0,0,.48)' : '0 10px 26px rgba(15,23,42,.12)',
    backdropFilter: 'blur(14px)',
    WebkitBackdropFilter: 'blur(14px)',
    transition: 'border-color .18s ease, box-shadow .18s ease',
    '&:hover': { borderColor: 'primary.main' },
  }}>
    <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
      <Tooltip title={showShortcutHints ? '上一页 (←)' : '上一页'}>
        <span><IconButton size="small" disabled={page <= 1} onClick={() => onPageChange(page - 1)}><NavigateBeforeRoundedIcon fontSize="small"/></IconButton></span>
      </Tooltip>
      {editing ? (
        <TextField
          inputRef={inputRef}
          size="small"
          value={draft}
          onChange={(event) => setDraft(event.target.value.replace(/[^\d]/g, '').slice(0, 6))}
          onKeyDown={(event) => {
            if (event.key === 'Enter') { event.preventDefault(); commit() }
            else if (event.key === 'Escape') { event.preventDefault(); setEditing(false); setDraft(String(page)) }
          }}
          onBlur={commit}
          slotProps={{ input: { inputMode: 'numeric', sx: { width: 54, height: 30, px: 0.75, textAlign: 'center' } } }}
        />
      ) : (
        <Tooltip title="点击输入页码，Ctrl+G 可快速聚焦">
          <Button color="inherit" size="small" onClick={() => setEditing(true)} sx={{ minWidth: { xs: 62, md: 82 }, px: { xs: 0.75, md: 1 }, py: { xs: 0.15, md: 0.5 }, borderRadius: 999, fontWeight: 850 }}>
            <Typography component="span" variant="body2" sx={{ fontWeight: 850 }}>{page}</Typography>
            <Typography component="span" variant="body2" color="text.secondary" sx={{ mx: 0.5 }}>/</Typography>
            <Typography component="span" variant="body2" color="text.secondary">{totalPages}</Typography>
            {loading && <CircularProgress size={12} thickness={5} aria-label="翻页加载中" sx={{ ml: 0.75 }}/>}
          </Button>
        </Tooltip>
      )}
      <Tooltip title={showShortcutHints ? '下一页 (→)' : '下一页'}>
        <span><IconButton size="small" disabled={page >= totalPages} onClick={() => onPageChange(page + 1)}><NavigateNextRoundedIcon fontSize="small"/></IconButton></span>
      </Tooltip>
    </Stack>
  </Paper>

  return inline
    ? <Box sx={{ display: 'flex', justifyContent: 'center', pt: 2.25, pb: { xs: 2, md: 1.5 } }}>{pill}</Box>
    : pill
}
