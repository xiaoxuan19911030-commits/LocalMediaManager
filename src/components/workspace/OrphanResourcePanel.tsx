import { useCallback, useEffect, useState } from 'react'
import { Alert, Button, Checkbox, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, LinearProgress, MenuItem, Pagination, Stack, TextField, Typography } from '@mui/material'
import { useNavigate } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { bridge, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { formatBytes } from '@/utils/format'
import { scrollMainTo } from '@/utils/mainScroll'
import type { OrphanCleanPreview, OrphanResourcePage, OrphanResourceSummary, TaskItem } from '@/types/media'

const classifications = { Confirmed: '已确认孤立', Possible: '可能孤立', Unknown: '无法确认归属', Referenced: '仍有引用', Missing: '缺失或离线' }
const kinds: Record<string, string> = { Image: '图片', Poster: '海报', Fanart: '封面', Screenshot: '截图', Thumbnail: '缩略图', NFO: 'NFO', Cache: '媒体缓存', Metadata: '元数据存档', MetadataFile: '元数据文件' }
const pageSize = 50

export default function OrphanResourcePanel() {
  const navigate = useNavigate()
  const [summary, setSummary] = useState<OrphanResourceSummary>()
  const [data, setData] = useState<OrphanResourcePage>()
  const [classification, setClassification] = useState('Confirmed')
  const [kind, setKind] = useState('')
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState<number[]>([])
  const [allMatching, setAllMatching] = useState(false)
  const [excluded, setExcluded] = useState<number[]>([])
  const [preview, setPreview] = useState<OrphanCleanPreview>()
  const [confirmMissingOpen, setConfirmMissingOpen] = useState(false)
  const [task, setTask] = useState<TaskItem>()
  const [trackedIds, setTrackedIds] = useState<number[]>([])
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const load = useCallback(async () => {
    const [snapshot, resources] = await Promise.all([bridge.orphanSummary(), bridge.orphanResources(kind, classification, pageSize, (page - 1) * pageSize)])
    setSummary(snapshot); setData(resources)
    if (page > 1 && resources.items.length === 0) setPage(Math.max(1, Math.ceil(resources.total / pageSize)))
    if (snapshot.taskId && ['Pending', 'Running', 'Paused'].includes(snapshot.status)) setTask(await bridge.orphanTask(snapshot.taskId))
  }, [kind, classification, page])

  useEffect(() => { setSelected([]); setAllMatching(false); setExcluded([]) }, [kind, classification])
  useEffect(() => { void load().catch((e: Error) => setError(e.message)) }, [load])
  useEffect(() => { if (!allMatching) setSelected([]) }, [page])
  useEffect(() => {
    if (!task || !['Pending', 'Running', 'Paused'].includes(task.status)) return
    const controller = new AbortController()
    const stop = serialPoll(async () => {
      try {
        const results = await Promise.all((trackedIds.length ? trackedIds : [task.id]).map(id => bridge.orphanTask(id, controller.signal)))
        const next = results.find(item => ['Pending', 'Running', 'Paused'].includes(item.status)) ?? results.find(item => item.status !== 'Completed') ?? results[0]
        if (controller.signal.aborted) return
        setTask(next)
        if (!['Pending', 'Running', 'Paused'].includes(next.status)) {
          setNotice(next.resultSummary || `任务状态：${next.status}`)
          if (next.errorMessage) setError(next.errorMessage)
          setTrackedIds([])
          await load()
          window.dispatchEvent(new CustomEvent(LMM_DELETION_CHANGED_EVENT, { detail: { taskId: next.id } }))
        }
      } catch (e) { if (!controller.signal.aborted) setError((e as Error).message) }
    }, 1500)
    return () => { controller.abort(); stop() }
  }, [task?.id, task?.status, trackedIds, load])

  const action = async (run: () => Promise<void>) => {
    setBusy(true); setError('')
    try { await run() } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  const isConfirmedTab = classification === 'Confirmed'
  const isMissingTab = classification === 'Missing'
  const canSelectTab = isConfirmedTab || isMissingTab
  const selectedCount = allMatching ? Math.max(0, (data?.total ?? 0) - excluded.length) : selected.length

  return <Stack spacing={2}>
    {error && <Alert severity="error">{error}</Alert>}
    {notice && <Alert severity="info">{notice}</Alert>}
    <Typography>{!summary || summary.status === 'Never' ? '待扫描' : `最近扫描：${summary.completedAt ? new Date(summary.completedAt).toLocaleString() : '尚未完成'} · 已确认 ${summary.confirmed} 项 · 预计可释放 ${formatBytes(summary.estimatedBytes, { empty: '0 MB' })}`}</Typography>
    {summary?.stale && summary.status !== 'Never' && <Alert severity="warning">扫描结果需要更新。执行清理前会再次检查最新引用、文件身份及权限。</Alert>}
    {task && <Stack spacing={1}>
      <Typography>任务 #{task.id} · {task.status} · {task.completedItems}/{task.totalItems} · {task.resultSummary}</Typography>
      <LinearProgress variant="determinate" value={Math.min(100, task.progress)}/>
      <Stack direction="row" spacing={1}>
        {['Pending', 'Running'].includes(task.status) && <Button disabled={busy} onClick={() => void action(async () => { await bridge.pauseTask(task.id, true); setTask(await bridge.orphanTask(task.id)) })}>暂停</Button>}
        {task.status === 'Paused' && <Button disabled={busy} onClick={() => void action(async () => { await bridge.resumeTask(task.id, true); setTask(await bridge.orphanTask(task.id)) })}>继续</Button>}
        {['Pending', 'Running', 'Paused'].includes(task.status) && <Button disabled={busy} onClick={() => void action(async () => { await bridge.cancelTask(task.id, true); setTask(await bridge.orphanTask(task.id)); await load() })}>取消</Button>}
        {['Failed', 'Cancelled', 'CompletedWithErrors'].includes(task.status) && <Button disabled={busy} onClick={() => void action(async () => { await bridge.retryTask(task.id, true); setTask(await bridge.orphanTask(task.id)) })}>安全重试原任务</Button>}
      </Stack>
    </Stack>}
    <Stack direction="row" spacing={2} useFlexGap sx={{ flexWrap: 'wrap' }}>
      <Button disabled={busy} onClick={() => void action(async () => { const result = await bridge.scanOrphans(); setTask(await bridge.orphanTask(result.taskId)); await load() })}>后台扫描</Button>
      <Button disabled={busy} onClick={() => void action(load)}>读取最新结果</Button>
      <Button disabled={busy} onClick={() => navigate('/tasks')}>任务中心</Button>
      <TextField select label="状态" size="small" value={classification} onChange={e => { setPage(1); setClassification(e.target.value) }}>
        {Object.entries(classifications).map(([value, label]) => <MenuItem key={value} value={value}>{label}</MenuItem>)}
      </TextField>
      <TextField select label="分类" size="small" value={kind} onChange={e => { setPage(1); setKind(e.target.value) }} sx={{ minWidth: 140 }}>
        <MenuItem value="">全部</MenuItem>{Object.entries(kinds).map(([value, label]) => <MenuItem key={value} value={value}>{label}</MenuItem>)}
      </TextField>
      {isMissingTab ? (
        <Button disabled={busy || !selectedCount} color="warning" onClick={() => setConfirmMissingOpen(true)}>清理缺失记录 {selectedCount} 项…</Button>
      ) : (
        <Button disabled={busy || !selectedCount} color="error" onClick={() => void action(async () => { setPreview(await bridge.previewOrphanCleanup(allMatching ? [] : selected, allMatching, kind, excluded)) })}>清理所选 {selectedCount} 项…</Button>
      )}
    </Stack>
    <FormControlLabel
      label={isMissingTab
        ? `全选当前筛选下全部缺失历史记录（${data?.total ?? 0} 项）`
        : `全选当前筛选下全部已确认资源（${isConfirmedTab ? data?.total ?? 0 : 0} 项）`}
      control={<Checkbox disabled={busy || !canSelectTab || !data?.total} checked={allMatching} onChange={(_, checked) => { setAllMatching(checked); setSelected([]); setExcluded([]) }}/>}
    />
    {!data?.items.length ? <EmptyState title="暂无对应资源" description="尚未扫描时请手动发起扫描。未确认的资源不能清理。"/> : data.items.map(item => <Stack key={item.id} direction="row" spacing={1}>
      <Checkbox checked={allMatching ? !excluded.includes(item.id) : selected.includes(item.id)} disabled={(item.classification !== 'Confirmed' && item.classification !== 'Missing') || busy} onChange={(_, checked) => allMatching
        ? setExcluded(ids => checked ? ids.filter(id => id !== item.id) : [...ids, item.id])
        : setSelected(ids => checked ? [...ids, item.id] : ids.filter(id => id !== item.id))}/>
      <Stack sx={{ minWidth: 0 }}><Typography sx={{ overflowWrap: 'anywhere' }}>{item.path || `影片 ${item.originalMovieId} 的元数据存档`}</Typography><Typography variant="body2" color="text.secondary">{kinds[item.kind] || item.kind} · {formatBytes(item.size, { empty: '0 MB' })} · {item.reason}</Typography></Stack>
    </Stack>)}
    {data && <Pagination count={Math.max(1, Math.ceil(data.total / pageSize))} page={page} onChange={(_, value) => { setPage(value); scrollMainTo(0, 'smooth') }}/>}
    <Dialog open={Boolean(preview)} onClose={busy ? undefined : () => setPreview(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>永久清理孤立资源？</DialogTitle><DialogContent dividers><Stack spacing={1}>
        <Typography>确定永久清理本次选中的 {preview?.items.length ?? 0} 项孤立资源吗？预计释放 {formatBytes(preview?.estimatedBytes ?? 0, { empty: '0 MB' })}。此操作不可撤销。</Typography>
        {error && <Alert severity="error">{error}</Alert>}
      </Stack></DialogContent><DialogActions><Button disabled={busy} onClick={() => setPreview(undefined)}>取消</Button><Button color="error" disabled={busy || !preview} onClick={() => void action(async () => { if (!preview) return; const result = await bridge.executeOrphanCleanup(preview.confirmationToken, preview.items.length); setTrackedIds(result.taskId > 0 ? result.taskIds ?? [result.taskId] : []); setTask(result.taskId > 0 ? await bridge.orphanTask(result.taskId) : undefined); setNotice(result.message); setPreview(undefined); setSelected([]); setAllMatching(false); setExcluded([]); await load() })}>确认清理</Button></DialogActions>
    </Dialog>
    <Dialog open={confirmMissingOpen} onClose={busy ? undefined : () => setConfirmMissingOpen(false)} fullWidth maxWidth="sm">
      <DialogTitle>清理缺失历史记录？</DialogTitle><DialogContent dividers><Stack spacing={1}>
        <Typography>确定从列表中移除本次选中的 {selectedCount} 条缺失或离线历史记录吗？此操作仅清理数据库中的失效登记，不会删除或触碰任何磁盘文件。</Typography>
        {error && <Alert severity="error">{error}</Alert>}
      </Stack></DialogContent><DialogActions><Button disabled={busy} onClick={() => setConfirmMissingOpen(false)}>取消</Button><Button color="warning" disabled={busy || !selectedCount} onClick={() => void action(async () => { const result = await bridge.cleanMissingOrphanHistory(allMatching ? [] : selected, allMatching, kind, excluded); setNotice(result.message); setConfirmMissingOpen(false); setSelected([]); setAllMatching(false); setExcluded([]); await load() })}>确认清理记录</Button></DialogActions>
    </Dialog>
  </Stack>
}
