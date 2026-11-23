import NavigateBeforeRoundedIcon from '@mui/icons-material/NavigateBeforeRounded'
import NavigateNextRoundedIcon from '@mui/icons-material/NavigateNextRounded'
import { Button, IconButton, Paper, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'

export function FloatingPagination({ page, totalPages, onPageChange, focusSignal = 0 }: { page: number; totalPages: number; onPageChange: (page: number) => void; focusSignal?: number }) {
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState(String(page))
  const inputRef = useRef<HTMLInputElement | null>(null)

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

  return <Paper elevation={8} sx={{
    position: 'fixed',
    right: { xs: 12, md: 24 },
    bottom: { xs: 'calc(68px + env(safe-area-inset-bottom))', md: 24 },
    zIndex: theme => theme.zIndex.appBar - 1,
    borderRadius: 999,
    px: 0.75,
    py: 0.5,
    bgcolor: theme => theme.palette.mode === 'dark' ? 'rgba(18,22,31,.82)' : 'rgba(255,255,255,.86)',
    border: 1,
    borderColor: 'divider',
    backdropFilter: 'blur(14px)',
  }}>
    <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
      <Tooltip title="上一页">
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
          <Button color="inherit" size="small" onClick={() => setEditing(true)} sx={{ minWidth: 82, px: 1, borderRadius: 999, fontWeight: 850 }}>
            <Typography component="span" variant="body2" sx={{ fontWeight: 850 }}>{page}</Typography>
            <Typography component="span" variant="body2" color="text.secondary" sx={{ mx: 0.5 }}>/</Typography>
            <Typography component="span" variant="body2" color="text.secondary">{totalPages}</Typography>
          </Button>
        </Tooltip>
      )}
      <Tooltip title="下一页">
        <span><IconButton size="small" disabled={page >= totalPages} onClick={() => onPageChange(page + 1)}><NavigateNextRoundedIcon fontSize="small"/></IconButton></span>
      </Tooltip>
    </Stack>
  </Paper>
}
