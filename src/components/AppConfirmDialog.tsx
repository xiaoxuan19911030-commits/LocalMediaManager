import { Button, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle } from '@mui/material'
import { useEffect, useState } from 'react'

export type AppConfirmTone = 'primary' | 'warning' | 'error'

export interface AppConfirmOptions {
  title?: string
  message: string
  confirmText?: string
  cancelText?: string
  tone?: AppConfirmTone
}

export interface AppAlertOptions {
  title?: string
  message: string
  confirmText?: string
}

type QueueEntry =
  | {
    kind: 'confirm'
    title: string
    message: string
    confirmText: string
    cancelText: string
    tone: AppConfirmTone
    resolve: (result: boolean) => void
  }
  | {
    kind: 'alert'
    title: string
    message: string
    confirmText: string
    tone: AppConfirmTone
    resolve: () => void
  }

const queue: QueueEntry[] = []
let activeSubscriber: ((entry: QueueEntry | undefined) => void) | undefined

function dispatchNext() {
  activeSubscriber?.(queue[0])
}

export function appConfirm(options: string | AppConfirmOptions): Promise<boolean> {
  const normalized: AppConfirmOptions = typeof options === 'string' ? { message: options } : options
  if (!activeSubscriber) {
    return Promise.resolve(typeof window !== 'undefined' ? window.confirm(normalized.message) : false)
  }
  return new Promise<boolean>((resolve) => {
    queue.push({
      kind: 'confirm',
      title: normalized.title ?? '确认操作',
      message: normalized.message,
      confirmText: normalized.confirmText ?? '确定',
      cancelText: normalized.cancelText ?? '取消',
      tone: normalized.tone ?? 'primary',
      resolve,
    })
    if (queue.length === 1) dispatchNext()
  })
}

export function appAlert(options: string | AppAlertOptions): Promise<void> {
  const normalized: AppAlertOptions = typeof options === 'string' ? { message: options } : options
  if (!activeSubscriber) {
    if (typeof window !== 'undefined') window.alert(normalized.message)
    return Promise.resolve()
  }
  return new Promise<void>((resolve) => {
    queue.push({
      kind: 'alert',
      title: normalized.title ?? '提示',
      message: normalized.message,
      confirmText: normalized.confirmText ?? '知道了',
      tone: 'primary',
      resolve,
    })
    if (queue.length === 1) dispatchNext()
  })
}

export function AppConfirmDialogHost() {
  const [current, setCurrent] = useState<QueueEntry | undefined>(() => queue[0])

  useEffect(() => {
    activeSubscriber = setCurrent
    dispatchNext()
    return () => {
      if (activeSubscriber === setCurrent) activeSubscriber = undefined
    }
  }, [])

  const settle = (confirmed: boolean) => {
    const entry = queue.shift()
    dispatchNext()
    if (!entry) return
    if (entry.kind === 'confirm') entry.resolve(confirmed)
    else entry.resolve()
  }

  return (
    <Dialog open={Boolean(current)} onClose={() => settle(false)} maxWidth="xs" fullWidth>
      {current && <>
        <DialogTitle>{current.title}</DialogTitle>
        <DialogContent>
          <DialogContentText sx={{ whiteSpace: 'pre-line' }}>{current.message}</DialogContentText>
        </DialogContent>
        <DialogActions>
          {current.kind === 'confirm' && (
            <Button onClick={() => settle(false)}>{current.cancelText}</Button>
          )}
          <Button autoFocus variant="contained" color={current.tone} onClick={() => settle(true)}>
            {current.confirmText}
          </Button>
        </DialogActions>
      </>}
    </Dialog>
  )
}
