import { Alert, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, Stack, Typography } from '@mui/material'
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
  const previewStartedAt = useRef(0)
  const executeStartedAt = useRef(0)
  const userVisibleStartedAt = useRef(0)

  useEffect(() => {
    setPreview(undefined)
    setBusy(false)
    setError('')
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
    if (!preview || !command) return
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

  const deletesOriginalMedia = command?.mode === 'permanent' || command?.mode === 'media'
  const operation = command?.mode === 'permanent' ? '永久删除原始影片' : command?.mode === 'media' ? '移入系统回收站' : '仅从资料库移除'
  const plannedVideos = preview?.items.flatMap((item) => item.files.filter((file) => file.kind === 'Video' && file.willDelete)) ?? []
  const actualFileCount = new Set(plannedVideos.filter((file) => file.exists).map((file) => file.path)).size
  return <Dialog open={Boolean(command)} onClose={busy ? undefined : onClose} maxWidth="sm" fullWidth>
    <DialogTitle>{operation}？</DialogTitle>
    <DialogContent dividers>
      <Stack spacing={2}>
        <Typography>{command?.mode === 'permanent'
          ? '原始影片文件和对应资料库记录将永久删除，此操作不可恢复。'
          : command?.mode === 'media'
            ? '原始影片文件会移入系统回收站；成功后才移除资料库记录。当前 Server 不支持回收站时不会删除任何内容。'
            : '只移除资料库记录，原始影片文件保留；重新扫描可重新导入影片，但手工资料不保证恢复。'}</Typography>
        {(command?.movieIds.length ?? 0) > 1 && <Typography variant="body2" color="text.secondary">已选择 {command?.movieIds.length} 部影片</Typography>}
        {preview && deletesOriginalMedia && <Typography variant="body2" sx={{ fontWeight: 700 }}>
          预检结果：{preview.movieCount} 部影片，{actualFileCount} 个现存原始视频文件将{command?.mode === 'permanent' ? '永久删除' : '移入系统回收站'}。
        </Typography>}
        {preview?.warnings.map((warning) => <Typography key={warning} variant="body2" color="text.secondary">{warning}</Typography>)}
        {busy && <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <CircularProgress size={18}/>
          <Typography variant="body2">{preview ? '正在提交删除任务…' : '正在检查所选影片…'}</Typography>
        </Stack>}
        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </DialogContent>
    <DialogActions>
      <Button onClick={onClose} disabled={busy}>取消</Button>
      <Button variant="contained" color="error" disabled={busy || !preview} onClick={() => void execute()}>{command?.mode === 'permanent' ? `确认永久删除 ${actualFileCount} 个视频文件` : deletesOriginalMedia ? '确认移入系统回收站' : '确认仅移除资料'}</Button>
    </DialogActions>
  </Dialog>
}
