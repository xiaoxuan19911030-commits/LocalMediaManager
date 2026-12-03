import { useCallback, useEffect, useRef, useState } from 'react'
import { Alert, Box, Button, Checkbox, Chip, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, LinearProgress, MenuItem, Pagination, Snackbar, Stack, TextField, Typography } from '@mui/material'
import { useNavigate } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { bridge, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'
import { formatBytes } from '@/utils/format'
import { scrollMainTo } from '@/utils/mainScroll'
import type { OrphanCleanPreview, OrphanResourcePage, OrphanResourceSummary, TaskItem } from '@/types/media'

const classificationTabs: { value: 'Confirmed' | 'Missing' | 'Possible' | 'Unknown'; label: string }[] = [
  { value: 'Confirmed', label: '可安全清理' },
  { value: 'Missing', label: '历史失效登记' },
  { value: 'Possible', label: '可能孤立' },
  { value: 'Unknown', label: '无法确认归属' },
]
const kinds: Record<string, string> = { Image: '图片', Poster: '海报', Fanart: '封面', Screenshot: '截图', Thumbnail: '缩略图', NFO: 'NFO', Cache: '媒体缓存', Metadata: '元数据存档', MetadataFile: '元数据文件' }
const pageSize = 50

export default function OrphanResourcePanel() {
  const navigate = useNavigate()
  useVisiblePathMappings()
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
  const autoPickedRef = useRef(false)

  const load = useCallback(async () => {
    const [snapshot, resources] = await Promise.all([bridge.orphanSummary(), bridge.orphanResources(kind, classification, pageSize, (page - 1) * pageSize)])
    setSummary(snapshot); setData(resources)
    if (!autoPickedRef.current && snapshot.status !== 'Never') {
      autoPickedRef.current = true
      if (classification === 'Confirmed' && snapshot.confirmed === 0) {
        const nextTab = (snapshot.missing ?? 0) > 0
          ? 'Missing'
          : snapshot.possible > 0
            ? 'Possible'
            : snapshot.unknown > 0
              ? 'Unknown'
              : ''
        if (nextTab) {
          setPage(1)
          setClassification(nextTab)
        }
      }
    }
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
  const feedbackRef = useRef<HTMLDivElement | null>(null)
  const [toastMessage, setToastMessage] = useState('')
  useEffect(() => {
    const activeMessage = error || notice
    if (!activeMessage) return
    setToastMessage(activeMessage)
    feedbackRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' })
  }, [error, notice])
  const isConfirmedTab = classification === 'Confirmed'
  const isPossibleTab = classification === 'Possible'
  const isMissingTab = classification === 'Missing'
  const isUnknownTab = classification === 'Unknown'
  const isHistoryCleanTab = isMissingTab || isUnknownTab
  const canSelectTab = isConfirmedTab || isPossibleTab || isHistoryCleanTab
  const selectedCount = allMatching ? Math.max(0, (data?.total ?? 0) - excluded.length) : selected.length

  const tabCount = (tab: 'Confirmed' | 'Possible' | 'Unknown' | 'Missing') => {
    if (!summary || summary.status === 'Never') return 0
    if (tab === 'Confirmed') return summary.confirmed
    if (tab === 'Possible') return summary.possible
    if (tab === 'Unknown') return summary.unknown
    return summary.missing ?? 0
  }

  return <Stack spacing={1.5}>
    <Box ref={feedbackRef}>
      {error && <Alert severity="error" onClose={() => setError('')} sx={{ mb: notice ? 1 : 0 }}>{error}</Alert>}
      {notice && <Alert severity="info" onClose={() => setNotice('')}>{notice}</Alert>}
    </Box>
    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
      <Typography variant="body2" color="text.secondary">
        {!summary || summary.status === 'Never'
          ? '尚未扫描孤立资源，点击右侧「重新扫描」可安全盘点未引用的图片与缓存。'
          : `最近扫描：${summary.completedAt ? new Date(summary.completedAt).toLocaleString() : '尚未完成'} · 可清理 ${summary.confirmed} 项（预计释放 ${formatBytes(summary.estimatedBytes, { empty: '0 MB' })}） · 正常在用 ${summary.referenced ?? 0} 项已受保护`}
      </Typography>
      <Stack direction="row" spacing={1} sx={{ flexShrink: 0 }}>
        <Button variant="contained" size="small" disabled={busy} onClick={() => void action(async () => { const result = await bridge.scanOrphans(); setTask(await bridge.orphanTask(result.taskId)); await load() })}>
          重新扫描
        </Button>
        <Button variant="outlined" size="small" disabled={busy} onClick={() => navigate('/tasks')}>任务中心</Button>
      </Stack>
    </Stack>
    {summary?.stale && summary.status !== 'Never' && <Alert severity="warning">上次扫描后影片或图片库有变化，建议先点击「重新扫描」再清理；清理前也会自动二次核对最新引用。</Alert>}
    {task && <Stack spacing={0.75}>
      <Typography variant="body2">任务 #{task.id} · {task.status} · {task.completedItems}/{task.totalItems} · {task.resultSummary}</Typography>
      <LinearProgress variant="determinate" value={Math.min(100, task.progress)}/>
      <Stack direction="row" spacing={1}>
        {['Pending', 'Running'].includes(task.status) && <Button size="small" disabled={busy} onClick={() => void action(async () => { await bridge.pauseTask(task.id, true); setTask(await bridge.orphanTask(task.id)) })}>暂停</Button>}
        {task.status === 'Paused' && <Button size="small" disabled={busy} onClick={() => void action(async () => { await bridge.resumeTask(task.id, true); setTask(await bridge.orphanTask(task.id)) })}>继续</Button>}
        {['Pending', 'Running', 'Paused'].includes(task.status) && <Button size="small" disabled={busy} onClick={() => void action(async () => { await bridge.cancelTask(task.id, true); setTask(await bridge.orphanTask(task.id)); await load() })}>取消</Button>}
        {['Failed', 'Cancelled', 'CompletedWithErrors'].includes(task.status) && <Button size="small" disabled={busy} onClick={() => void action(async () => { await bridge.retryTask(task.id, true); setTask(await bridge.orphanTask(task.id)) })}>安全重试</Button>}
      </Stack>
    </Stack>}
    <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.25} sx={{ alignItems: { md: 'center' }, justifyContent: 'space-between' }}>
      <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
        {classificationTabs.map((tab) => {
          const count = tabCount(tab.value)
          const active = classification === tab.value
          return (
            <Chip
              key={tab.value}
              clickable
              color={active ? 'primary' : 'default'}
              variant={active ? 'filled' : 'outlined'}
              label={`${tab.label} (${count})`}
              onClick={() => { setPage(1); setClassification(tab.value) }}
              sx={{ fontWeight: active ? 700 : 500 }}
            />
          )
        })}
      </Box>
      <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
        <TextField select label="资源类型" size="small" value={kind} onChange={e => { setPage(1); setKind(e.target.value) }} sx={{ minWidth: 132 }}>
          <MenuItem value="">全部类型</MenuItem>{Object.entries(kinds).map(([value, label]) => <MenuItem key={value} value={value}>{label}</MenuItem>)}
        </TextField>
        {isHistoryCleanTab ? (
          <Button variant="contained" size="small" disabled={busy || !selectedCount} color="warning" onClick={() => setConfirmMissingOpen(true)}>
            {isUnknownTab ? `清理历史登记 (${selectedCount})` : `清理失效记录 (${selectedCount})`}
          </Button>
        ) : (
          <Button variant="contained" size="small" disabled={busy || !selectedCount || !canSelectTab} color="error" onClick={() => void action(async () => { setPreview(await bridge.previewOrphanCleanup(allMatching ? [] : selected, allMatching, kind, excluded, isPossibleTab)) })}>
            {isPossibleTab ? `手工清理所选 (${selectedCount})` : `清理所选 (${selectedCount})`}
          </Button>
        )}
      </Stack>
    </Stack>
    {isUnknownTab && <Alert severity="info">「无法确认归属」多为历史迁移前的旧目录登记。可在此仅移除数据库历史登记（绝不删除或触碰任何磁盘文件）。</Alert>}
    {isPossibleTab && <Alert severity="warning">「可能孤立」缺少原影片归属登记，禁止自动清理；如需清理受控图片目录内冗余文件，请核对路径后再手工勾选清理。</Alert>}
    {canSelectTab && (
      <FormControlLabel
        label={isMissingTab
          ? `全选当前筛选下全部失效历史记录（${data?.total ?? 0} 项）`
          : isUnknownTab
            ? `全选当前筛选下全部无法确认归属历史登记（${data?.total ?? 0} 项）`
            : isPossibleTab
              ? `全选当前筛选下全部受控目录可能孤立资源（${data?.total ?? 0} 项）`
              : `全选当前筛选下全部可清理资源（${isConfirmedTab ? data?.total ?? 0 : 0} 项）`}
        control={<Checkbox size="small" disabled={busy || !canSelectTab || !data?.total} checked={allMatching} onChange={(_, checked) => { setAllMatching(checked); setSelected([]); setExcluded([]) }}/>}
      />
    )}
    {!data?.items.length ? <EmptyState title="暂无对应资源" description="当前分组下没有记录。仍被有效影片引用的资源不会显示为可清理。"/> : data.items.map(item => <Stack key={item.id} direction="row" spacing={1}>
      <Checkbox checked={allMatching ? !excluded.includes(item.id) : selected.includes(item.id)} disabled={item.classification === 'Referenced' || busy} onChange={(_, checked) => allMatching
        ? setExcluded(ids => checked ? ids.filter(id => id !== item.id) : [...ids, item.id])
        : setSelected(ids => checked ? [...ids, item.id] : ids.filter(id => id !== item.id))}/>
      <Stack sx={{ minWidth: 0 }}><Typography sx={{ overflowWrap: 'anywhere' }}>{item.path ? formatVisiblePath(item.path) : `影片 ${item.originalMovieId} 的元数据存档`}</Typography><Typography variant="body2" color="text.secondary">{kinds[item.kind] || item.kind} · {formatBytes(item.size, { empty: '0 MB' })} · {item.reason}</Typography></Stack>
    </Stack>)}
    {data && <Pagination count={Math.max(1, Math.ceil(data.total / pageSize))} page={page} onChange={(_, value) => { setPage(value); scrollMainTo(0, 'smooth') }}/>}
    <Dialog open={Boolean(preview)} onClose={busy ? undefined : () => setPreview(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>{isPossibleTab ? '确认手工清理受控目录资源？' : '永久清理孤立资源？'}</DialogTitle><DialogContent dividers><Stack spacing={1}>
        <Typography>确定永久清理本次选中的 {preview?.items.length ?? 0} 项{isPossibleTab ? '受控图片目录内' : '孤立'}资源吗？预计释放 {formatBytes(preview?.estimatedBytes ?? 0, { empty: '0 MB' })}。{isPossibleTab ? '清理前仍会核对是否被任何有效影片、演员或进行中任务引用，一旦删除不可撤销。' : '此操作不可撤销。'}</Typography>
        {error && <Alert severity="error">{error}</Alert>}
      </Stack></DialogContent><DialogActions><Button disabled={busy} onClick={() => setPreview(undefined)}>取消</Button><Button color="error" disabled={busy || !preview} onClick={() => void action(async () => { if (!preview) return; const result = await bridge.executeOrphanCleanup(preview.confirmationToken, preview.items.length); setTrackedIds(result.taskId > 0 ? result.taskIds ?? [result.taskId] : []); setTask(result.taskId > 0 ? await bridge.orphanTask(result.taskId) : undefined); setNotice(result.message); setPreview(undefined); setSelected([]); setAllMatching(false); setExcluded([]); await load() })}>确认清理</Button></DialogActions>
    </Dialog>
    <Dialog open={confirmMissingOpen} onClose={busy ? undefined : () => setConfirmMissingOpen(false)} fullWidth maxWidth="sm">
      <DialogTitle>{isUnknownTab ? '清理无法确认归属的历史登记？' : '清理缺失历史记录？'}</DialogTitle><DialogContent dividers><Stack spacing={1}>
        <Typography>确定从列表中移除本次选中的 {selectedCount} 条{isUnknownTab ? '无法确认归属历史登记' : '缺失或离线历史记录'}吗？此操作仅清理数据库中的失效登记，不会删除或触碰任何磁盘文件。</Typography>
        {error && <Alert severity="error">{error}</Alert>}
      </Stack></DialogContent><DialogActions><Button disabled={busy} onClick={() => setConfirmMissingOpen(false)}>取消</Button><Button color="warning" disabled={busy || !selectedCount} onClick={() => void action(async () => { const result = await bridge.cleanMissingOrphanHistory(allMatching ? [] : selected, allMatching, kind, excluded, isUnknownTab ? 'Unknown' : 'Missing'); setNotice(result.message); setConfirmMissingOpen(false); setSelected([]); setAllMatching(false); setExcluded([]); await load() })}>{isUnknownTab ? '确认清理登记' : '确认清理记录'}</Button></DialogActions>
    </Dialog>
    <Snackbar open={Boolean(toastMessage)} autoHideDuration={4500} onClose={() => setToastMessage('')} anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }} message={toastMessage}/>
  </Stack>
}
