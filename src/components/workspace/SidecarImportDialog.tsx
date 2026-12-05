import CancelRoundedIcon from '@mui/icons-material/CancelRounded'
import CheckCircleRoundedIcon from '@mui/icons-material/CheckCircleRounded'
import FolderCopyRoundedIcon from '@mui/icons-material/FolderCopyRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import {
  Alert, Box, Button, Chip, Dialog, DialogActions, DialogContent, DialogTitle,
  FormControlLabel, LinearProgress, MenuItem, Paper, Stack, Switch, Table, TableBody,
  TableCell, TableContainer, TableHead, TableRow, TextField, Typography,
} from '@mui/material'
import { useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'
import type {
  MediaLibrary,
  SidecarImportOptions,
  SidecarImportPreview,
  SidecarImportTaskStatus,
} from '@/types/media'

export interface SidecarImportDialogProps {
  open: boolean
  initialLibraryId?: number | null
  initialLibraryName?: string
  onClose: () => void
  onCompleted?: () => void
}

export function SidecarImportDialog({
  open,
  initialLibraryId,
  initialLibraryName,
  onClose,
  onCompleted,
}: SidecarImportDialogProps) {
  const navigate = useNavigate()
  useVisiblePathMappings()
  const [libraries, setLibraries] = useState<MediaLibrary[]>([])
  const [libraryId, setLibraryId] = useState<string>(initialLibraryId ? String(initialLibraryId) : 'all')
  const [importNfo, setImportNfo] = useState(true)
  const [importImages, setImportImages] = useState(true)
  const [importExtrafanart, setImportExtrafanart] = useState(true)
  const [overwriteExisting, setOverwriteExisting] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [preview, setPreview] = useState<SidecarImportPreview>()
  const [statusFilter, setStatusFilter] = useState<'all' | 'Ready' | 'Skipped' | 'Conflict'>('all')
  const [taskId, setTaskId] = useState<number>()
  const [taskStatus, setTaskStatus] = useState<SidecarImportTaskStatus>()

  useEffect(() => {
    if (!open) return
    setLibraryId(initialLibraryId ? String(initialLibraryId) : 'all')
    setError('')
    void bridge.libraries()
      .then(list => setLibraries(list.filter(item => item.libraryType !== 'Folder')))
      .catch(() => undefined)
  }, [initialLibraryId, open])

  useEffect(() => {
    if (!open || !taskId) return
    const controller = new AbortController()
    const loadStatus = async () => {
      try {
        const next = await bridge.sidecarImportStatus(taskId, controller.signal)
        if (controller.signal.aborted) return
        setTaskStatus(next)
        if (['Completed', 'CompletedWithErrors', 'CompletedWithWarnings', 'Failed', 'Cancelled'].includes(next.status)) {
          if (next.importedCount > 0) onCompleted?.()
        }
      } catch (reason) {
        if (!controller.signal.aborted) setError((reason as Error).message)
      }
    }
    void loadStatus()
    if (taskStatus && !['Pending', 'Running', 'Preparing', 'Retrying'].includes(taskStatus.status)) {
      return () => controller.abort()
    }
    const stop = serialPoll(loadStatus, 1200)
    return () => {
      controller.abort()
      stop()
    }
  }, [onCompleted, open, taskId, taskStatus?.status])

  const filteredItems = useMemo(() => (preview?.items ?? []).filter(item =>
    statusFilter === 'all' ? true : item.status === statusFilter), [preview?.items, statusFilter])

  const buildOptions = (): SidecarImportOptions => ({
    libraryId: libraryId === 'all' ? null : Number(libraryId),
    importNfo,
    importImages,
    importExtrafanart,
    overwriteExisting,
  })

  const runPreview = () => {
    setBusy(true)
    setError('')
    setTaskId(undefined)
    setTaskStatus(undefined)
    void bridge.previewSidecarImport(buildOptions())
      .then(result => {
        setPreview(result)
        setStatusFilter(result.counts.readyMovies > 0 ? 'Ready' : 'all')
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setBusy(false))
  }

  const runExecute = () => {
    if (!preview || preview.counts.readyMovies === 0) return
    setBusy(true)
    setError('')
    void bridge.executeSidecarImport(preview.confirmationToken)
      .then(launched => {
        setTaskId(launched.taskId)
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setBusy(false))
  }

  const cancelTask = () => {
    if (!taskId) return
    setBusy(true)
    void bridge.cancelSidecarImport(taskId)
      .then(() => bridge.sidecarImportStatus(taskId).then(setTaskStatus))
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setBusy(false))
  }

  const running = Boolean(taskStatus && ['Pending', 'Running', 'Preparing', 'Retrying'].includes(taskStatus.status))
  const finished = Boolean(taskStatus && !running)

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="lg">
      <DialogTitle sx={{ display: 'flex', alignItems: 'center', gap: 1 }}>
        <FolderCopyRoundedIcon color="primary"/>
        <Box component="span">
          导入 MDCX / Emby / Kodi 本地资料{initialLibraryName ? ` · ${initialLibraryName}` : ''}
        </Box>
      </DialogTitle>
      <DialogContent dividers>
        <Stack spacing={2}>
          <Alert severity="info">
            仅对原影片目录执行只读扫描：原影片不复制、不移动，<strong>绝不修改、重命名或删除</strong>您原来的 .nfo、封面图或视频文件；匹配到的 .nfo（完整保留手工编辑内容）与海报/背景图/剧照会安全复制到本软件受控存储目录，原有收藏、星级、标签与手动锁定字段完整保留。
          </Alert>

          <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
            <Stack spacing={1.5}>
              <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.5} sx={{ alignItems: { md: 'center' } }}>
                <TextField select size="small" label="扫描范围" value={libraryId} onChange={e => setLibraryId(e.target.value)} sx={{ minWidth: 220 }}>
                  <MenuItem value="all">全部支持本地资料的媒体库</MenuItem>
                  {libraries.map(lib => (
                    <MenuItem key={lib.id} value={String(lib.id)}>
                      {lib.libraryType === 'Imported' ? `${lib.name}（只读资料库）` : lib.name}
                    </MenuItem>
                  ))}
                </TextField>
                <FormControlLabel control={<Switch checked={importNfo} onChange={e => setImportNfo(e.target.checked)}/>} label="导入 NFO 资料"/>
                <FormControlLabel control={<Switch checked={importImages} onChange={e => setImportImages(e.target.checked)}/>} label="导入封面与背景图"/>
                <FormControlLabel control={<Switch checked={importExtrafanart} disabled={!importImages} onChange={e => setImportExtrafanart(e.target.checked)}/>} label="导入 extrafanart 剧照"/>
                <FormControlLabel control={<Switch checked={overwriteExisting} onChange={e => setOverwriteExisting(e.target.checked)}/>} label="覆盖已有资料/未锁定图"/>
              </Stack>
              <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                <Button variant="contained" startIcon={<SearchRoundedIcon/>} disabled={busy || running || (!importNfo && !importImages)} onClick={runPreview}>
                  {busy && !taskId ? '扫描预演中…' : '扫描目录预演'}
                </Button>
                {preview && preview.counts.readyMovies > 0 && !taskId && (
                  <Button variant="contained" color="success" startIcon={<PlayArrowRoundedIcon/>} disabled={busy} onClick={runExecute}>
                    {`确认只读导入（${preview.counts.readyMovies} 部）`}
                  </Button>
                )}
              </Stack>
            </Stack>
          </Paper>

          {error && <Alert severity="error" onClose={() => setError('')}>{error}</Alert>}

          {taskStatus && (
            <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
              <Stack spacing={1}>
                <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                  <Typography variant="subtitle2" sx={{ fontWeight: 700 }}>
                    {`导入任务 #${taskStatus.taskId} · ${taskStatus.status}（${taskStatus.completedItems}/${taskStatus.totalItems}）`}
                  </Typography>
                  <Stack direction="row" spacing={1}>
                    {running && (
                      <Button size="small" color="warning" variant="outlined" startIcon={<CancelRoundedIcon/>} disabled={busy} onClick={cancelTask}>
                        取消任务
                      </Button>
                    )}
                    <Button size="small" variant="outlined" onClick={() => { onClose(); navigate('/tasks') }}>
                      前往任务中心
                    </Button>
                  </Stack>
                </Stack>
                <LinearProgress variant={taskStatus.progress > 0 ? 'determinate' : 'indeterminate'} value={Math.min(100, Math.max(0, taskStatus.progress))}/>
                {finished && (
                  <Alert severity={taskStatus.failedCount > 0 ? 'warning' : 'success'} icon={taskStatus.failedCount === 0 ? <CheckCircleRoundedIcon/> : undefined}>
                    {taskStatus.resultSummary || taskStatus.errorMessage || '导入任务已结束。'}
                  </Alert>
                )}
                {taskStatus.warnings.length > 0 && (
                  <Alert severity="warning">
                    {taskStatus.warnings.slice(0, 5).join('；')}
                  </Alert>
                )}
              </Stack>
            </Paper>
          )}

          {preview && (
            <Stack spacing={1.25}>
              <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                <Chip label={`已扫描影片 ${preview.counts.scannedMovies}`} size="small" variant={statusFilter === 'all' ? 'filled' : 'outlined'} onClick={() => setStatusFilter('all')}/>
                <Chip label={`可导入 ${preview.counts.readyMovies}`} size="small" color="success" variant={statusFilter === 'Ready' ? 'filled' : 'outlined'} onClick={() => setStatusFilter('Ready')}/>
                <Chip label={`跳过 ${preview.counts.skippedMovies}`} size="small" variant={statusFilter === 'Skipped' ? 'filled' : 'outlined'} onClick={() => setStatusFilter('Skipped')}/>
                <Chip label={`冲突/格式异常 ${preview.counts.conflictMovies}`} size="small" color="warning" variant={statusFilter === 'Conflict' ? 'filled' : 'outlined'} onClick={() => setStatusFilter('Conflict')}/>
                <Chip label={`命中 NFO ${preview.counts.nfoMatchedCount}`} size="small" variant="outlined"/>
                <Chip label={`命中 Poster ${preview.counts.posterMatchedCount}`} size="small" variant="outlined"/>
                <Chip label={`命中 Fanart ${preview.counts.fanartMatchedCount}`} size="small" variant="outlined"/>
                <Chip label={`命中剧照 ${preview.counts.extrafanartMatchedCount}`} size="small" variant="outlined"/>
              </Stack>

              {preview.itemsTruncated && (
                <Typography variant="caption" color="text.secondary">
                  预演列表仅展示前 {preview.items.length} 条记录，确认执行时会按完整计划处理全部 {preview.counts.readyMovies} 部可导入影片。
                </Typography>
              )}

              <TableContainer component={Paper} variant="outlined" sx={{ maxHeight: 360 }}>
                <Table size="small" stickyHeader>
                  <TableHead>
                    <TableRow>
                      <TableCell>番号 / 影片</TableCell>
                      <TableCell>识别格式</TableCell>
                      <TableCell>状态</TableCell>
                      <TableCell>将写入内容</TableCell>
                      <TableCell>目录与说明</TableCell>
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {filteredItems.slice(0, 150).map(item => (
                      <TableRow key={item.movieId}>
                        <TableCell sx={{ minWidth: 130 }}>
                          <Typography variant="body2" sx={{ fontWeight: 700 }}>{item.code || `#${item.movieId}`}</Typography>
                          <Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block', maxWidth: 200 }}>
                            {item.title || '—'}
                          </Typography>
                        </TableCell>
                        <TableCell sx={{ whiteSpace: 'nowrap' }}>
                          <Typography variant="caption">{item.sourceFlavor}</Typography>
                        </TableCell>
                        <TableCell sx={{ whiteSpace: 'nowrap' }}>
                          <StatusBadge
                            tone={item.status === 'Ready' ? 'success' : item.status === 'Conflict' ? 'warning' : 'neutral'}
                            label={item.status === 'Ready' ? '可导入' : item.status === 'Conflict' ? '异常' : '跳过'}
                          />
                        </TableCell>
                        <TableCell sx={{ minWidth: 160 }}>
                          <Typography variant="caption" color="text.secondary">
                            {item.willWriteFields.concat(item.willWriteImages).join('、') || '—'}
                          </Typography>
                        </TableCell>
                        <TableCell>
                          <Typography variant="caption" sx={{ display: 'block' }}>{item.reason}</Typography>
                          <Typography variant="caption" color="text.secondary" sx={{ wordBreak: 'break-all' }}>
                            {formatVisiblePath(item.directoryPath)}
                          </Typography>
                        </TableCell>
                      </TableRow>
                    ))}
                    {filteredItems.length === 0 && (
                      <TableRow>
                        <TableCell colSpan={5}>
                          <Typography variant="body2" color="text.secondary" sx={{ py: 2, textAlign: 'center' }}>
                            当前筛选条件下没有记录。
                          </Typography>
                        </TableCell>
                      </TableRow>
                    )}
                  </TableBody>
                </Table>
              </TableContainer>
            </Stack>
          )}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>关闭</Button>
      </DialogActions>
    </Dialog>
  )
}
