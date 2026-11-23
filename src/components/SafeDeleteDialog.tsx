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
  const executeStartedAt = useRef(0)
  const userVisibleStartedAt = useRef(0)

  useEffect(() => {
    setPreview(undefined)
    setBusy(false)
    setError('')
    if (!command) return
    let active = true
    setBusy(true); setError('')
    void bridge.previewSafeDelete(command)
      .then((result) => {
        if (!active) return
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
      if (!command.preserveMovies) {
        window.dispatchEvent(new CustomEvent('lmm:delete-submitted', { detail: { taskId: result.taskId, movieIds: command.movieIds, startedAt: userVisibleStartedAt.current, executeRequestMs } }))
      }
      onLaunched(result)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusy(false)
    }
  }

  const isSingleMediaFile = Boolean(command?.preserveMovies && command?.mediaFileIds?.length)
  const deletesOriginalMedia = command?.mode === 'permanent' || command?.mode === 'media'
  const operation = isSingleMediaFile
    ? (command?.mode === 'permanent' ? '永久删除关联文件' : '将关联文件移入系统回收站')
    : (command?.mode === 'permanent' ? '永久删除原始影片' : command?.mode === 'media' ? '移入系统回收站' : '仅从资料库移除')
  const plannedVideos = preview?.items.flatMap((item) => item.files.filter((file) => file.kind === 'Video' && file.willDelete)) ?? []
  const actualFileCount = new Set(plannedVideos.filter((file) => file.exists).map((file) => file.path)).size
  const missingRecordOnly = command?.mode === 'permanent' && Boolean(preview) && actualFileCount === 0
  return <Dialog open={Boolean(command)} onClose={busy ? undefined : onClose} maxWidth="sm" fullWidth>
    <DialogTitle>{operation}？</DialogTitle>
    <DialogContent dividers>
      <Stack spacing={2}>
        <Typography>{isSingleMediaFile
          ? (command?.mode === 'permanent'
            ? '将永久删除选中的关联视频文件及该文件记录，影片本体、评分、收藏、标签及其他关联文件均会保留。'
            : '会将选中的关联视频文件移入系统回收站并移除该文件记录，影片本体、评分、收藏与标签均会保留。')
          : command?.mode === 'permanent'
            ? '原始影片文件和对应资料库记录将永久删除，此操作不可恢复。'
            : command?.mode === 'media'
              ? '原始影片文件会移入系统回收站；成功后才移除资料库记录。当前 Server 不支持回收站时不会删除任何内容。'
              : '只移除资料库记录，原始影片文件保留；重新扫描可重新导入影片，但手工资料不保证恢复。'}</Typography>
        {(command?.movieIds.length ?? 0) > 1 && <Typography variant="body2" color="text.secondary">已选择 {command?.movieIds.length} 部影片</Typography>}
        {preview && deletesOriginalMedia && <Typography variant="body2" sx={{ fontWeight: 700 }}>
          {missingRecordOnly
            ? (isSingleMediaFile
              ? '预检结果：无现存目标视频文件（仅清理该失效关联文件记录，影片本体及评分标签保留）。'
              : `预检结果：${preview.movieCount} 部影片，无现存原始视频文件（仅彻底清理资料库记录、评分与标签，不触碰磁盘文件）。`)
            : (isSingleMediaFile
              ? `预检结果：${actualFileCount} 个目标视频文件将${command?.mode === 'permanent' ? '永久删除' : '移入系统回收站'}，影片及其他版本保留。`
              : `预检结果：${preview.movieCount} 部影片，${actualFileCount} 个现存原始视频文件将${command?.mode === 'permanent' ? '永久删除' : '移入系统回收站'}${preview.movieCount > 1 && plannedVideos.length < preview.movieCount ? '；其余已缺失记录将一并清理' : ''}。`)}
        </Typography>}
        {preview?.warnings.map((warning) => <Typography key={warning} variant="body2" color="text.secondary">{warning}</Typography>)}
        {busy && <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <CircularProgress size={18}/>
          <Typography variant="body2">{preview ? '正在提交删除任务…' : isSingleMediaFile ? '正在检查目标文件…' : '正在检查所选影片…'}</Typography>
        </Stack>}
        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </DialogContent>
    <DialogActions>
      <Button onClick={onClose} disabled={busy}>取消</Button>
      <Button variant="contained" color="error" disabled={busy || !preview} onClick={() => void execute()}>{command?.mode === 'permanent'
        ? (missingRecordOnly ? (isSingleMediaFile ? '确认清理文件记录' : `确认清理 ${preview?.movieCount ?? 0} 条资料库记录`) : `确认永久删除 ${actualFileCount} 个视频文件`)
        : deletesOriginalMedia ? '确认移入系统回收站' : '确认仅移除资料'}</Button>
    </DialogActions>
  </Dialog>
}
