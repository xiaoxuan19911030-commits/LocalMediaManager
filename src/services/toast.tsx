import { Alert, Button, Snackbar } from '@mui/material'
import { useEffect, useState } from 'react'

export type ToastSeverity = 'success' | 'info' | 'warning' | 'error'

export interface ToastPayload {
  message: string
  severity?: ToastSeverity
  durationMs?: number
  actionLabel?: string
  onAction?: () => void
}

interface ActiveToast extends ToastPayload {
  id: number
  severity: ToastSeverity
  durationMs: number
}

const TOAST_EVENT = 'lmm:toast'
let nextToastId = 1

export function showToast(payload: ToastPayload | string) {
  if (typeof window === 'undefined') return
  const normalized: ToastPayload = typeof payload === 'string' ? { message: payload } : payload
  if (!normalized.message?.trim()) return
  window.dispatchEvent(new CustomEvent<ToastPayload>(TOAST_EVENT, { detail: normalized }))
}

export function GlobalToastHost() {
  const [current, setCurrent] = useState<ActiveToast | null>(null)
  const [open, setOpen] = useState(false)

  useEffect(() => {
    const handler = (event: Event) => {
      const detail = (event as CustomEvent<ToastPayload>).detail
      if (!detail?.message) return
      setCurrent({
        ...detail,
        id: nextToastId++,
        severity: detail.severity ?? 'info',
        durationMs: detail.durationMs ?? (detail.severity === 'error' ? 6000 : detail.actionLabel ? 6500 : 3800),
      })
      setOpen(true)
    }
    window.addEventListener(TOAST_EVENT, handler)
    return () => window.removeEventListener(TOAST_EVENT, handler)
  }, [])

  const handleClose = (_?: unknown, reason?: string) => {
    if (reason === 'clickaway') return
    setOpen(false)
  }

  return (
    <Snackbar
      key={current?.id ?? 0}
      open={open && Boolean(current)}
      autoHideDuration={current?.durationMs ?? 3800}
      onClose={handleClose}
      anchorOrigin={{ vertical: 'top', horizontal: 'center' }}
      sx={{ zIndex: (theme) => theme.zIndex.modal + 120 }}
    >
      {current ? (
        <Alert
          severity={current.severity}
          variant="filled"
          onClose={handleClose}
          elevation={6}
          sx={{
            minWidth: { xs: 280, sm: 360 },
            maxWidth: 640,
            alignItems: 'center',
            fontWeight: 600,
          }}
          action={current.actionLabel && current.onAction ? (
            <Button
              size="small"
              color="inherit"
              variant="outlined"
              onClick={() => {
                const fn = current.onAction
                setOpen(false)
                fn?.()
              }}
              sx={{ borderColor: 'currentColor', fontWeight: 700, whiteSpace: 'nowrap' }}
            >
              {current.actionLabel}
            </Button>
          ) : undefined}
        >
          {current.message}
        </Alert>
      ) : undefined}
    </Snackbar>
  )
}
