import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import { Alert, Button, Checkbox, FormControlLabel, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, Stack, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import type { SafeDeleteLaunchResult, SafeDeletePreview, SafeDeletePreviewCommand } from '@/types/media'
import { bridge } from '@/services/bridge'

export function SafeDeleteDialog({ command, onClose, onLaunched }: {
  command?: SafeDeletePreviewCommand
  onClose: () => void
  onLaunched: (result: SafeDeleteLaunchResult) => void
}) {
  const [preview, setPreview] = useState<SafeDeletePreview>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const previewStartedAt = useRef(0)
  const executeStartedAt = useRef(0)
  const userVisibleStartedAt = useRef(0)

  useEffect(() => {
    setPreview(undefined)
    setBusy(false)
    setError('')
    setConfirmed(false)
    if (!command) return
    let active = true
    setBusy(true); setError('')
    previewStartedAt.current = performance.now()
    void bridge.previewSafeDelete(command)
      .then((result) => {
        if (!active) return
        console.debug('[Delete UI Performance]', { PreviewRequestMs: Math.round(performance.now() - previewStartedAt.current), ExecuteRequestMs: 0, AdvancedSearchMs: 0, UiUpdateMs: 0, UserVisibleTotalMs: 0 })
        setPreview(result)
      })
      .catch((reason: Error) => { if (active) setError(reason.message) })
      .finally(() => { if (active) setBusy(false) })
    return () => { active = false }
  }, [command])

  const execute = async () => {
    if (!preview || !command || (command.mode === 'permanent' && !confirmed)) return
    setBusy(true); setError('')
    executeStartedAt.current = performance.now()
    userVisibleStartedAt.current = executeStartedAt.current
    try {
      const result = await bridge.executeSafeDelete(command, preview.confirmationToken, preview.deletesOriginalMedia)
      const executeRequestMs = Math.round(performance.now() - executeStartedAt.current)
      window.dispatchEvent(new CustomEvent('lmm:delete-submitted', { detail: { taskId: result.taskId, movieIds: command.movieIds, startedAt: userVisibleStartedAt.current, executeRequestMs } }))
      onLaunched(result)
      console.debug('[Delete UI Performance]', { PreviewRequestMs: 0, ExecuteRequestMs: executeRequestMs, AdvancedSearchMs: 0, UiUpdateMs: Math.round(performance.now() - executeStartedAt.current), UserVisibleTotalMs: Math.round(performance.now() - userVisibleStartedAt.current) })
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusy(false)
    }
  }

  const permanent = command?.mode === 'permanent'
  const deletesOriginalMedia = permanent || command?.mode === 'media'
  const mediaFileCount = preview?.items.reduce((count, item) => count + item.files.filter(file => file.willDelete && file.kind === 'Video').length, 0) ?? 0
  return <Dialog open={Boolean(command)} onClose={busy ? undefined : onClose} maxWidth="sm" fullWidth>
    <DialogTitle>删除影片？</DialogTitle>
    <DialogContent dividers>
      <Stack spacing={2}>
        <Alert severity={deletesOriginalMedia ? 'error' : 'warning'} icon={<DeleteOutlineRoundedIcon/>}>
          {deletesOriginalMedia && preview
            ? permanent ? `将删除 ${mediaFileCount} 个视频文件和影片记录。图片、NFO、缓存及元数据存档保留，之后可在孤立资源中检查清理。` : `将删除 ${mediaFileCount} 个媒体文件。文件会移入系统回收站。`
            : deletesOriginalMedia
              ? '正在检查将删除的媒体文件。'
              : `将删除 ${command?.movieIds.length ?? 0} 部影片的资料，不删除媒体文件。`}
        </Alert>
        {preview && <Typography variant="body2" color="text.secondary">确认后任务将在后台执行，失败记录可在任务中心查看。</Typography>}
        {permanent && preview && <>
          <Typography>预计处理视频空间 {(preview.estimatedBytes / 1024 / 1024).toFixed(2)} MB</Typography>
          {preview.items.map(item => <Stack key={item.movieId} spacing={0.5}>
            <Typography sx={{ fontWeight: 600 }}>{item.code} · {item.title}</Typography>
            {item.files.map(file => <Typography key={file.path} variant="body2" sx={{ overflowWrap: 'anywhere' }}>
              {file.willDelete ? '删除视频' : file.status === 'Shared' ? '保留共享' : '保留待检查'} · {file.kind} · {file.path} · {file.size} 字节{file.reason ? ` · ${file.reason}` : ''}
            </Typography>)}
          </Stack>)}
          <FormControlLabel control={<Checkbox checked={confirmed} onChange={(_, value) => setConfirmed(value)} disabled={busy}/>} label="我确认删除上述所选影片的全部视频和资料库记录"/>
        </>}
        {busy && <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <CircularProgress size={18}/>
          <Typography variant="body2">{preview ? '正在提交删除任务…' : '正在检查所选影片…'}</Typography>
        </Stack>}
        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </DialogContent>
    <DialogActions>
      <Button onClick={onClose} disabled={busy}>取消</Button>
      <Button variant="contained" color="error" disabled={busy || !preview || (permanent && !confirmed)} onClick={() => void execute()}>{permanent ? '确认永久删除' : '确认删除'}</Button>
    </DialogActions>
  </Dialog>
}
