import BlockRoundedIcon from '@mui/icons-material/BlockRounded'
import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import DescriptionRoundedIcon from '@mui/icons-material/DescriptionRounded'
import FolderOffRoundedIcon from '@mui/icons-material/FolderOffRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Checkbox, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, LinearProgress, Pagination, Paper, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Typography } from '@mui/material'
import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { HelpTip } from '@/components/HelpTip'
import { EmptyState } from '@/components/ProductComponents'
import { AutoTagBackfillDialog } from '@/components/AutoTagBackfillDialog'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge, isUserStateOrPlaybackPath, LMM_DATA_CHANGED_EVENT, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { scrollMainTo } from '@/utils/mainScroll'
import type { BatchNumberRepairPreview, MetadataRepairPreview, MetadataRepairScanCommand, OrphanResourceSummary, SmartImageRepairBreakdown, SmartImageRepairTask, SmartOrganizationCategoryKey, SmartOrganizationIssue, SmartOrganizationReport } from '@/types/media'

const OrphanResourcePanel = lazy(() => import('@/components/workspace/OrphanResourcePanel'))
const DuplicateOrganizerView = lazy(() => import('@/pages/OrganizerPage').then(module => ({ default: module.DuplicateOrganizerView })))
const MetadataCompletionPage = lazy(() => import('@/pages/MetadataCompletionPage'))
const embeddedFallback = <Box sx={{ display: 'grid', placeItems: 'center', minHeight: 160 }}><CircularProgress size={28}/></Box>

type OrganizationViewCategoryKey = SmartOrganizationCategoryKey | 'orphans'
type OrganizationViewCategory = { key: OrganizationViewCategoryKey; label: string; count: number }

const repairTerminal = new Set(['Completed', 'CompletedWithErrors', 'CompletedWithWarnings', 'Failed', 'Blocked', 'NoResult', 'Cancelled', 'Skipped'])
const repairLabel = (status: string) => status === 'Completed' ? '修复成功' : status === 'Pending' || status === 'Retrying' ? '等待修复' : status === 'Paused' ? '已暂停' : status === 'CompletedWithErrors' ? '部分修复' : status === 'Skipped' ? '已跳过' : repairTerminal.has(status) ? '修复失败' : '修复中'

const icons: Record<SmartOrganizationCategoryKey, ReactNode> = {
  duplicates: <ContentCopyRoundedIcon/>,
  'missing-media': <FolderOffRoundedIcon/>,
  metadata: <DescriptionRoundedIcon/>,
  images: <BrokenImageRoundedIcon/>,
  tasks: <BlockRoundedIcon/>,
}
const orphanIcon = <DeleteSweepRoundedIcon/>

export default function SmartOrganizationPage() {
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const [data, setData] = useState<SmartOrganizationReport>()
  const [orphanSummary, setOrphanSummary] = useState<OrphanResourceSummary>()
  const routeCategory = params.get('category')
  const category: OrganizationViewCategoryKey | undefined = routeCategory === 'orphans' ? 'orphans' : routeCategory === 'missing-media' || routeCategory === 'metadata' || routeCategory === 'images' || routeCategory === 'duplicates' ? routeCategory : undefined
  const backendCategory: SmartOrganizationCategoryKey | undefined = category === 'orphans' ? undefined : category
  const [error, setError] = useState('')
  useEffect(() => { setInlineRepairOpen(false); setInlineCompletionOpen(false) }, [category])
  const [repairNotice, setRepairNotice] = useState('')
  const [inlineRepairOpen, setInlineRepairOpen] = useState(false)
  const [inlineCompletionOpen, setInlineCompletionOpen] = useState(false)
  const [selected, setSelected] = useState<number[]>([])
  const [repairs, setRepairs] = useState<SmartImageRepairTask[]>([])
  const [submitting, setSubmitting] = useState(false)
  const [health, setHealth] = useState<Awaited<ReturnType<typeof bridge.healthCheckLatest>>>(null)
  const [healthRunning, setHealthRunning] = useState(false)
  const [numberRepairPreview, setNumberRepairPreview] = useState<BatchNumberRepairPreview>()
  const [selectedNumberRepairIds, setSelectedNumberRepairIds] = useState<number[]>([])
  const [numberRepairBusy, setNumberRepairBusy] = useState(false)
  const [suffixTagBusy, setSuffixTagBusy] = useState(false)
  const [autoTagPromptOpen, setAutoTagPromptOpen] = useState(false)
  const [toolNotice, setToolNotice] = useState('')
  const applied = useRef(new Set<number>())
  const applyRepairResults = useCallback((states: SmartImageRepairTask[]) => {
    const fresh = states.filter(item => item.status === 'Completed' && !applied.current.has(item.taskId))
    fresh.forEach(item => applied.current.add(item.taskId))
    const fixed = new Set(fresh.map(item => item.movieId))
    setData(current => current && ({ ...current,
      imageRepairBreakdown: fixed.size ? undefined : current.imageRepairBreakdown,
      categories: current.categories.map(item => item.key === 'images' ? { ...item, count: Math.max(0, item.count - fixed.size) } : item),
      issues: current.issues.filter(item => item.category !== 'images' || !fixed.has(item.movieId!)).map(item => {
        const partial = item.category === 'images' && states.find(state => state.movieId === item.movieId && state.status === 'CompletedWithErrors')
        return partial ? { ...item, title: '图片仍需修复', detail: partial.message || item.detail } : item
      }),
    }))
    if (fixed.size) setSelected(current => current.filter(id => !fixed.has(id)))
  }, [])
  const activeRepairIds = repairs.filter(item => item.taskId > 0 && !repairTerminal.has(item.status)).map(item => item.taskId).join(',')
  useEffect(() => {
    if (!activeRepairIds) return
    const controller = new AbortController()
    const stop = serialPoll(async () => {
      try {
        const states = await bridge.smartImageRepairStates(activeRepairIds.split(',').map(Number), controller.signal)
        if (controller.signal.aborted) return
        setRepairs(current => current.map(item => states.find(state => state.taskId === item.taskId) ?? item))
        applyRepairResults(states)
      } catch (reason) { if (!controller.signal.aborted) setError((reason as Error).message) }
    }, 3000)
    return () => { controller.abort(); stop() }
  }, [activeRepairIds, applyRepairResults])
  const repair = async (ids: number[], all = false) => {
    setSubmitting(true); setError(''); setRepairNotice('')
    try {
      const states = await bridge.repairSmartImages(ids, all)
      setRepairs(states); setSelected([]); applyRepairResults(states)
      const linked = states.filter(item => item.taskId > 0).length
      const skipped = states.length - linked
      setRepairNotice(`本次检查 ${states.length} 部：${linked} 部已创建或复用图片修复任务，${skipped} 部未入队${skipped ? '（请查看逐部原因）' : ''}。`)
    } catch (reason) { setError((reason as Error).message) }
    finally { setSubmitting(false) }
  }
  const controlRepairs = async (action: 'pause' | 'resume' | 'cancel') => {
    setSubmitting(true); setError('')
    try {
      const ids = repairs.filter(item => item.taskId > 0).map(item => item.taskId)
      await bridge.controlQueuedImageRepairs(ids, action)
      const states = await bridge.smartImageRepairStates(ids)
      setRepairs(current => current.map(item => states.find(state => state.taskId === item.taskId) ?? item))
      applyRepairResults(states)
    } catch (reason) { setError((reason as Error).message) }
    finally { setSubmitting(false) }
  }
  const issueLimit = category === 'orphans' || category === 'duplicates' ? 1 : 500
  const abortController = useRef<AbortController | undefined>(undefined)
  const load = useCallback((refresh = false) => {
    abortController.current?.abort()
    const controller = new AbortController()
    abortController.current = controller
    setError('')
    const request = bridge.smartOrganization(backendCategory, issueLimit, controller.signal, refresh)
    return request.then(result => {
      if (!controller.signal.aborted) setData(result)
    }).catch((reason: Error) => {
      if (!controller.signal.aborted) setError(reason.message)
    })
  }, [backendCategory, issueLimit])
  useEffect(() => {
    void load()
    return () => abortController.current?.abort()
  }, [load])
  useEffect(() => {
    const reloadOnChange = (event: Event) => {
      const path = (event as CustomEvent<{ path?: string }>).detail?.path ?? ''
      if (isUserStateOrPlaybackPath(path)) return
      void load(true)
    }
    window.addEventListener(LMM_DATA_CHANGED_EVENT, reloadOnChange)
    window.addEventListener(LMM_DELETION_CHANGED_EVENT, reloadOnChange)
    return () => {
      window.removeEventListener(LMM_DATA_CHANGED_EVENT, reloadOnChange)
      window.removeEventListener(LMM_DELETION_CHANGED_EVENT, reloadOnChange)
    }
  }, [load])
  const loadOrphanSummary = useCallback(() => {
    void bridge.orphanSummary().then(setOrphanSummary).catch(() => undefined)
  }, [])
  useEffect(() => { void bridge.healthCheckLatest().then(setHealth).catch(() => undefined) }, [])
  useEffect(() => {
    loadOrphanSummary()
    window.addEventListener('lmm:deletion-changed', loadOrphanSummary)
    return () => window.removeEventListener('lmm:deletion-changed', loadOrphanSummary)
  }, [loadOrphanSummary])
  const runHealthCheck = async () => {
    setHealthRunning(true); setError('')
    try { const result = await bridge.runHealthCheck(true); setHealth(result); await load(false); loadOrphanSummary() }
    catch (reason) { setError((reason as Error).message) }
    finally { setHealthRunning(false) }
  }
  const openNumberRepairPreview = async () => {
    setNumberRepairBusy(true); setError(''); setToolNotice('')
    try {
      const preview = await bridge.previewBatchNumberRepair(undefined, false)
      setNumberRepairPreview(preview)
      setSelectedNumberRepairIds(preview.candidates.filter(c => c.status === 'SafeUpdate').map(c => c.movieId))
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setNumberRepairBusy(false)
    }
  }
  const executeNumberRepair = async () => {
    if (!numberRepairPreview?.confirmationToken || selectedNumberRepairIds.length === 0) return
    setNumberRepairBusy(true); setError('')
    try {
      const result = await bridge.executeBatchNumberRepair(numberRepairPreview.confirmationToken, selectedNumberRepairIds, true)
      setNumberRepairPreview(undefined)
      setSelectedNumberRepairIds([])
      setToolNotice(result.message)
      await load(true)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setNumberRepairBusy(false)
    }
  }
  const safeRepairCandidates = useMemo(
    () => (numberRepairPreview?.candidates ?? []).filter(c => c.status === 'SafeUpdate'),
    [numberRepairPreview],
  )
  const selectedNumberRepairSet = useMemo(() => new Set(selectedNumberRepairIds), [selectedNumberRepairIds])
  const allSafeRepairSelected = safeRepairCandidates.length > 0 && safeRepairCandidates.every(c => selectedNumberRepairSet.has(c.movieId))
  const someSafeRepairSelected = selectedNumberRepairIds.length > 0 && !allSafeRepairSelected
  const runSuffixTagBackfill = async () => {
    setSuffixTagBusy(true); setError(''); setToolNotice('')
    try {
      const result = await bridge.backfillFilenameSuffixTags()
      setAutoTagPromptOpen(false)
      setToolNotice(result.message)
    } catch (reason) {
      setAutoTagPromptOpen(false)
      setError((reason as Error).message)
    } finally {
      setSuffixTagBusy(false)
    }
  }

  const select = (next?: OrganizationViewCategoryKey) => {
    const value = new URLSearchParams(params)
    if (!next) value.delete('category')
    else value.set('category', next)
    setParams(value)
  }
  const imageIds = data?.issues.filter(item => item.category === 'images' && item.movieId).map(item => item.movieId!) ?? []
  const visibleCategories: OrganizationViewCategory[] = data ? [...data.categories.filter(item => item.key !== 'tasks'), { key: 'orphans', label: `孤立资源${orphanSummary?.stale && orphanSummary.status !== 'Never' ? ' · 待更新' : ''}`, count: orphanSummary?.status === 'Never' ? 0 : orphanSummary?.confirmed ?? 0 }] : []
  const visibleIssues = data?.issues.filter(item => item.category !== 'tasks') ?? []
  const completed = repairs.filter(item => repairTerminal.has(item.status)).length
  const repairing = repairs.some(item => !repairTerminal.has(item.status))
  return <WorkspacePage title="数据问题处理" description="集中查看和处理缺失文件、资料、图片、重复影片与孤立资源。" primaryActions={[{ key: 'scan', label: healthRunning ? '扫描中…' : '一键扫描所有问题', variant: 'contained', disabled: healthRunning, onClick: () => void runHealthCheck() }, refreshAction(() => { void load(true); loadOrphanSummary() }, '刷新')]}
    error={error} loading={!data}>
    {data && <Stack spacing={2}>
      <Box role="tablist" aria-label="数据问题分类" sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.25 }}>
        {visibleCategories.map(item => <CategoryCard key={item.key} item={item} active={category === item.key} onClick={() => select(item.key)} imageBreakdown={item.key === 'images' ? data.imageRepairBreakdown : undefined}/>) }
      </Box>
      {toolNotice && <Alert severity="success" onClose={() => setToolNotice('')}>{toolNotice}</Alert>}
      {health?.status === 'Failed' && <Alert severity="error">最近健康检查失败：{health.errorMessage || '请重试健康检查。'}</Alert>}
      {category && category !== 'orphans' && (
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
          <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
            <Typography variant="body2" color="text.secondary" sx={{ fontWeight: 700 }}>
              正在查看：{data.categories.find(item => item.key === category)?.label}
            </Typography>
            <HelpTip title={category === 'images'
              ? '先恢复磁盘已有图片，仍缺失时才使用已配置的数据源；标准媒体库检查 Poster/Fanart，普通与文件夹媒体库只要有有效截图或封面即视为正常。'
              : '仅展示检测结果，需点击下方操作按钮才会执行修复。'}
            />
          </Stack>
          <Button size="small" startIcon={<RefreshRoundedIcon/>} onClick={() => select()}>查看全部</Button>
        </Stack>
      )}
      {category && category !== 'orphans' && <CategoryRepairActions
        category={category}
        navigate={navigate}
        inlineRepairOpen={inlineRepairOpen}
        onToggleInlineRepair={() => setInlineRepairOpen(current => !current)}
        inlineCompletionOpen={inlineCompletionOpen}
        onToggleInlineCompletion={() => setInlineCompletionOpen(current => !current)}
        numberRepairBusy={numberRepairBusy}
        onPreviewNumberRepair={() => void openNumberRepairPreview()}
        suffixTagBusy={suffixTagBusy}
        onBackfillSuffixTags={() => setAutoTagPromptOpen(true)}
      />}
      {inlineRepairOpen && category === 'images' && <InlineMetadataRepairPanel onClose={() => setInlineRepairOpen(false)}/>}
      {inlineCompletionOpen && category === 'metadata' && <Suspense fallback={embeddedFallback}><MetadataCompletionPage embedded/></Suspense>}
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
        {health && health.status !== 'Failed' && (
          <Typography variant="caption" color="text.secondary">
            最近健康检查：{health.status === 'Running' ? `正在检查 ${health.currentCheck || '准备中'}（${health.completedChecks}/${health.totalChecks}）` : `${health.finishedAtUtc ? new Date(health.finishedAtUtc).toLocaleString() : '未完成'}（${health.results.length} 项已保存，仅记录不自动修复）`}
          </Typography>
        )}
        <Box component="details" sx={{ px: 1.25, py: .5, border: 1, borderColor: 'divider', borderRadius: 1.5, color: 'text.secondary' }}>
          <Typography component="summary" variant="caption" sx={{ cursor: 'pointer', fontWeight: 700 }}>统计口径说明</Typography>
          <Typography variant="caption" sx={{ display: 'block', mt: .5 }}>“资料不完整”仅统计标准媒体库中缺少核心资料的影片；“图片异常”对标准媒体库检查 Poster 与 Fanart，对普通媒体库和文件夹媒体库仅在缺少任何有效截图或封面时提示。离线元数据修复只关联磁盘已有资源；每类最多显示前 500 项。</Typography>
        </Box>
      </Stack>
      {category === 'images' && <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
        <Button disabled={!imageIds.length || submitting} onClick={() => setSelected(selected.length ? [] : imageIds)}>{selected.length ? '取消全选' : '全选当前列表'}</Button>
        <Button variant="contained" disabled={!selected.length || submitting || repairing} onClick={() => void repair(selected)}>修复选中（{selected.length}）</Button>
        <Button disabled={submitting || repairing || !(data.imageRepairBreakdown ? (data.imageRepairBreakdown.missingPoster + data.imageRepairBreakdown.missingFanart > 0) : Boolean(data.categories.find(item => item.key === 'images')?.count))} onClick={() => void repair([], true)}>尝试修复全部标准库缺图</Button>
      </Stack>}
      {repairNotice && <Alert severity="info">{repairNotice}</Alert>}
      {repairs.length > 0 && <Stack spacing={1}>
        <Typography>处理进度 {completed}/{repairs.length} · 成功 {repairs.filter(item => item.status === 'Completed').length} · 部分修复 {repairs.filter(item => item.status === 'CompletedWithErrors').length} · 失败 {repairs.filter(item => repairTerminal.has(item.status) && !['Completed', 'CompletedWithErrors'].includes(item.status)).length}</Typography>
        <LinearProgress variant="determinate" value={completed * 100 / repairs.length}/>
        <Stack direction="row" spacing={1}>
          <Button disabled={submitting || !repairs.some(item => ['Pending', 'Retrying'].includes(item.status))} onClick={() => void controlRepairs('pause')}>暂停未开始</Button>
          <Button disabled={submitting || !repairs.some(item => item.status === 'Paused')} onClick={() => void controlRepairs('resume')}>继续排队</Button>
          <Button disabled={submitting || !repairs.some(item => ['Pending', 'Retrying', 'Paused'].includes(item.status))} onClick={() => void controlRepairs('cancel')}>取消未开始</Button>
        </Stack>
        <Button onClick={() => navigate('/tasks')}>任务中心：查看详情、暂停、取消或重试</Button>
      </Stack>}
      {category === 'orphans'
        ? <Suspense fallback={embeddedFallback}><OrphanResourcePanel /></Suspense>
        : category === 'duplicates'
          ? <Suspense fallback={embeddedFallback}><DuplicateOrganizerView embedded /></Suspense>
          : <IssueList issues={visibleIssues} onMovie={(id) => navigate(`/movies/${id}`)} onTask={() => navigate('/tasks')}
              selected={selected} onSelect={id => setSelected(current => current.includes(id) ? current.filter(value => value !== id) : [...current, id])}
              repairs={repairs} onRepair={id => void repair([id])} busy={submitting || repairing}/>}
    </Stack>}
    <Dialog open={Boolean(numberRepairPreview)} onClose={() => !numberRepairBusy && setNumberRepairPreview(undefined)} maxWidth="md" fullWidth>
      <DialogTitle>批量修复标准番号预览</DialogTitle>
      <DialogContent dividers>
        {numberRepairPreview && <Stack spacing={1.5}>
          <Typography variant="body2" color="text.secondary">
            已检查 {numberRepairPreview.checkedMovies} 部标准库影片：可安全修复 {numberRepairPreview.safeUpdateCount} 部，存在番号冲突 {numberRepairPreview.conflictCount} 部（自动跳过），已刮削跳过 {numberRepairPreview.alreadyScrapedCount} 部。执行修复时会同步补全文件名后缀自定义标签。
          </Typography>
          {numberRepairPreview.candidates.length === 0 ? (
            <Typography variant="body2" color="text.secondary">当前没有需要更新的标准番号。</Typography>
          ) : (
            <TableContainer component={Paper} variant="outlined" sx={{ maxHeight: 380 }}>
              <Table size="small" stickyHeader>
                <TableHead>
                  <TableRow>
                    <TableCell padding="checkbox">
                      <Checkbox
                        size="small"
                        disabled={safeRepairCandidates.length === 0 || numberRepairBusy}
                        checked={allSafeRepairSelected}
                        indeterminate={someSafeRepairSelected}
                        onChange={(_, checked) => setSelectedNumberRepairIds(checked ? safeRepairCandidates.map(c => c.movieId) : [])}
                        slotProps={{ input: { 'aria-label': '全选可安全修复项' } }}
                      />
                    </TableCell>
                    <TableCell>文件名</TableCell>
                    <TableCell>原番号</TableCell>
                    <TableCell>新番号</TableCell>
                    <TableCell>置信度</TableCell>
                    <TableCell>状态</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {numberRepairPreview.candidates.slice(0, 200).map(item => {
                    const isSafe = item.status === 'SafeUpdate'
                    const checked = isSafe && selectedNumberRepairSet.has(item.movieId)
                    return (
                    <TableRow key={item.movieId} hover={isSafe}>
                      <TableCell padding="checkbox">
                        <Checkbox
                          size="small"
                          disabled={!isSafe || numberRepairBusy}
                          checked={checked}
                          onChange={() => setSelectedNumberRepairIds(current => current.includes(item.movieId) ? current.filter(id => id !== item.movieId) : [...current, item.movieId])}
                          slotProps={{ input: { 'aria-label': `选择修复 ${item.fileName}` } }}
                        />
                      </TableCell>
                      <TableCell sx={{ maxWidth: 260, overflowWrap: 'anywhere' }}>{item.fileName}</TableCell>
                      <TableCell>{item.currentCode || '—'}</TableCell>
                      <TableCell sx={{ fontWeight: 700 }}>{item.proposedCode}</TableCell>
                      <TableCell>{Math.round(item.confidence * 100)}%</TableCell>
                      <TableCell>
                        <Chip
                          size="small"
                          color={item.status === 'SafeUpdate' ? 'success' : item.status === 'ConflictDuplicate' ? 'warning' : 'default'}
                          label={item.status === 'SafeUpdate' ? '可安全修复' : item.status === 'ConflictDuplicate' ? '番号冲突（跳过）' : '已刮削（跳过）'}
                        />
                      </TableCell>
                    </TableRow>
                    )
                  })}
                </TableBody>
              </Table>
            </TableContainer>
          )}
        </Stack>}
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setNumberRepairPreview(undefined)} disabled={numberRepairBusy}>关闭</Button>
        <Button variant="contained" disabled={numberRepairBusy || selectedNumberRepairIds.length === 0} onClick={() => void executeNumberRepair()}>
          {numberRepairBusy ? '修复中…' : `确认修复 ${selectedNumberRepairIds.length} 部`}
        </Button>
      </DialogActions>
    </Dialog>
    <AutoTagBackfillDialog open={autoTagPromptOpen} running={suffixTagBusy} onClose={() => setAutoTagPromptOpen(false)} onConfirm={() => void runSuffixTagBackfill()}/>
  </WorkspacePage>
}

const inlineRepairOptions: MetadataRepairScanCommand = {
  poster: true, fanart: true, preview: true, screenshot: true, nfo: true,
  repairInvalidPaths: true, registerUnregistered: true,
}

function InlineMetadataRepairPanel({ onClose }: { onClose: () => void }) {
  const [taskId, setTaskId] = useState(0)
  const [preview, setPreview] = useState<MetadataRepairPreview>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const load = useCallback(async (signal?: AbortSignal) => {
    if (!taskId) return
    try {
      const result = await bridge.metadataRepair(taskId, signal)
      if (!signal?.aborted) { setPreview(result); setError('') }
    }
    catch (reason) { if (!signal?.aborted) setError((reason as Error).message) }
  }, [taskId])
  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)
    return () => controller.abort()
  }, [load])
  useEffect(() => {
    if (!taskId || !preview || !['Pending', 'Running'].includes(preview.status)) return
    const controller = new AbortController()
    const stop = serialPoll(() => load(controller.signal), 1500)
    return () => { controller.abort(); stop() }
  }, [load, preview?.status, taskId])
  const start = async () => {
    setBusy(true); setError(''); setNotice('')
    try {
      const result = await bridge.startMetadataRepairDryRun(inlineRepairOptions)
      setTaskId(result.taskId)
      setNotice(`已创建预检任务 #${result.taskId}，只读取磁盘已有资源，不联网。`)
    } catch (reason) { setError((reason as Error).message) }
    finally { setBusy(false) }
  }
  const execute = async () => {
    if (!preview?.confirmationToken) return
    setBusy(true); setError(''); setNotice('')
    try {
      const result = await bridge.executeMetadataRepair(preview.taskId, preview.confirmationToken)
      setNotice(result.message || '安全修复任务已创建。')
      await load()
    } catch (reason) { setError((reason as Error).message) }
    finally { setBusy(false) }
  }
  const running = Boolean(preview && ['Pending', 'Running'].includes(preview.status))
  return <Card variant="outlined" sx={{ borderColor: 'primary.main' }}>
    <CardContent sx={{ display: 'flex', flexDirection: 'column', gap: 1.25 }}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
        <Box><Typography sx={{ fontWeight: 850 }}>关联已有图片/NFO</Typography><Typography variant="caption" color="text.secondary">当前页处理，不跳转；只关联磁盘已有资源。</Typography></Box>
        <Button size="small" onClick={onClose}>收起</Button>
      </Stack>
      {error && <Alert severity="error" onClose={() => setError('')}>{error}</Alert>}
      {notice && <Alert severity="info" onClose={() => setNotice('')}>{notice}</Alert>}
      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
        <Button variant="contained" disabled={busy || running} onClick={() => void start()}>{running ? '预检中…' : '开始扫描'}</Button>
        <Button variant="outlined" disabled={busy || !taskId} onClick={() => void load()}>刷新结果</Button>
        <Button variant="contained" color="success" disabled={busy || !preview?.canExecute || running} onClick={() => void execute()}>执行安全修复</Button>
      </Stack>
      {preview && <>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <Chip size="small" label={`任务 #${preview.taskId} · ${preview.status}`} color={preview.status === 'Failed' ? 'error' : 'default'}/>
          <Typography variant="body2" color="text.secondary">扫描 {preview.counts.scannedStandardMovies} · 可安全修复 {preview.counts.safeRepairs} · 冲突 {preview.counts.conflicts}</Typography>
        </Stack>
        <LinearProgress variant="determinate" value={Math.max(0, Math.min(100, preview.progress))}/>
      </>}
    </CardContent>
  </Card>
}

function CategoryCard({ item, active, onClick, imageBreakdown }: { item: OrganizationViewCategory; active: boolean; onClick: () => void; imageBreakdown?: SmartImageRepairBreakdown }) {
  const surface = active ? 'action.selected' : 'background.paper'
  return <Card variant="outlined" sx={{ borderColor: active ? 'primary.main' : 'divider', bgcolor: surface, overflow: 'hidden' }}>
    <CardActionArea role="tab" aria-selected={active} onClick={onClick} sx={{ minHeight: 112, height: '100%', bgcolor: surface, '&:hover, &:focus-visible': { bgcolor: active ? surface : 'action.hover' }, '& .MuiCardActionArea-focusHighlight': { display: 'none' } }}>
      <CardContent sx={{ bgcolor: 'transparent', '&:last-child': { pb: 2 } }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', color: item.count ? 'warning.main' : 'success.main' }}>{item.key === 'orphans' ? orphanIcon : icons[item.key]}<Typography sx={{ fontWeight: 800 }}>{item.label}</Typography></Stack>
        <Typography variant="h4" sx={{ mt: 1, fontWeight: 850 }}>{item.count}</Typography>
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>缺 Poster {imageBreakdown.missingPoster} · 缺 Fanart {imageBreakdown.missingFanart}</Typography>}
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>有番号 {imageBreakdown.withNumber} · 无番号 {imageBreakdown.noNumber}{(imageBreakdown.missingLocalCover ?? 0) > 0 ? ` · 缺截图 ${imageBreakdown.missingLocalCover}` : ''}</Typography>}
      </CardContent>
    </CardActionArea>
  </Card>
}

function CategoryRepairActions({ category, navigate, inlineRepairOpen, onToggleInlineRepair, inlineCompletionOpen, onToggleInlineCompletion, numberRepairBusy, onPreviewNumberRepair, suffixTagBusy, onBackfillSuffixTags }: {
  category: OrganizationViewCategoryKey
  navigate: ReturnType<typeof useNavigate>
  inlineRepairOpen: boolean
  onToggleInlineRepair: () => void
  inlineCompletionOpen: boolean
  onToggleInlineCompletion: () => void
  numberRepairBusy: boolean
  onPreviewNumberRepair: () => void
  suffixTagBusy: boolean
  onBackfillSuffixTags: () => void
}) {
  if (category === 'missing-media') return <RepairActionBar description="在影片墙中查看缺失文件，或前往媒体库管理执行清理。"><Button variant="contained" size="small" onClick={() => navigate('/media?health=missing-media')}>打开影片墙处理</Button><Button variant="outlined" size="small" onClick={() => navigate('/libraries')}>打开媒体库清理</Button></RepairActionBar>
  if (category === 'metadata') return <RepairActionBar description="可在本页执行定向补全、批量修复误识别番号，或补全文件名后缀自定义标签。"><Button variant={inlineCompletionOpen ? 'contained' : 'outlined'} size="small" onClick={onToggleInlineCompletion}>{inlineCompletionOpen ? '收起定向补全' : '定向元数据补全'}</Button><Button variant="outlined" size="small" disabled={numberRepairBusy} onClick={onPreviewNumberRepair}>{numberRepairBusy ? '扫描番号中…' : '批量修复番号'}</Button><Button variant="outlined" size="small" disabled={suffixTagBusy} onClick={onBackfillSuffixTags}>{suffixTagBusy ? '补全标签中…' : '补全后缀自定义标签'}</Button><Button variant="outlined" size="small" onClick={() => navigate('/media?health=incomplete-all')}>打开影片墙同步</Button></RepairActionBar>
  if (category === 'images') return <RepairActionBar description="支持勾选逐项修复，或在本页下方关联磁盘上已有的图片与 NFO。"><Button variant={inlineRepairOpen ? 'contained' : 'outlined'} size="small" onClick={onToggleInlineRepair}>{inlineRepairOpen ? '收起关联修复' : '关联已有图片/NFO'}</Button></RepairActionBar>
  return null
}

function RepairActionBar({ description, children }: { description: string; children: ReactNode }) {
  return <Paper variant="outlined" sx={{ px: 1.5, py: 1, borderRadius: 2 }}>
    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
      <Typography variant="body2" color="text.secondary">{description}</Typography>
      <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>{children}</Stack>
    </Stack>
  </Paper>
}

function IssueList({ issues, onMovie, onTask, selected, onSelect, repairs, onRepair, busy }: { issues: SmartOrganizationIssue[]; onMovie: (id: number) => void; onTask: () => void; selected: number[]; onSelect: (id: number) => void; repairs: SmartImageRepairTask[]; onRepair: (id: number) => void; busy: boolean }) {
  const [page, setPage] = useState(1)
  const pageSize = 50
  const repairsByMovieId = useMemo(() => new Map(repairs.map(state => [state.movieId, state])), [repairs])
  const selectedSet = useMemo(() => new Set(selected), [selected])
  const totalPages = Math.max(1, Math.ceil(issues.length / pageSize))
  useEffect(() => { if (page > totalPages) setPage(1) }, [page, totalPages])
  if (!issues.length) return <EmptyState title="未发现需要处理的问题" description="当前检测范围内的媒体、资料、图片和任务都没有异常。"/>
  const visible = issues.slice((page - 1) * pageSize, page * pageSize)
  return <Stack spacing={1}>
    {visible.map((item, index) => {
      const repairState = item.category === 'images' && item.movieId ? repairsByMovieId.get(item.movieId) : undefined
      return <Card key={`${item.category}-${item.movieId ?? ''}-${item.taskId ?? ''}-${(page - 1) * pageSize + index}`} variant="outlined">
      <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          {item.category === 'images' && item.movieId && <Checkbox checked={selectedSet.has(item.movieId)} onChange={() => onSelect(item.movieId!)} slotProps={{ input: { 'aria-label': '选择修复图片' } }}/ >}
          <Chip size="small" color={item.severity === 'error' ? 'error' : 'warning'} label={item.title}/>
          {item.movieId && <Button size="small" onClick={() => onMovie(item.movieId!)}>查看影片</Button>}
          {item.category === 'images' && item.movieId && <Button size="small" disabled={busy} onClick={() => onRepair(item.movieId!)}>修复图片</Button>}
          {repairState && <Chip size="small" label={repairLabel(repairState.status)}/>}
          {item.taskId && <Button size="small" onClick={onTask}>查看任务 #{item.taskId}</Button>}
        </Stack>
        <Typography variant="body2" color="text.secondary" sx={{ mt: .75 }}>{item.detail}</Typography>
        {repairState?.message && <Typography variant="body2">{repairState.message}</Typography>}
      </CardContent>
    </Card>
    })}
    {totalPages > 1 && <Stack direction="row" spacing={1.5} sx={{ pt: 1, alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
      <Typography variant="caption" color="text.secondary">显示第 {(page - 1) * pageSize + 1} - {Math.min(page * pageSize, issues.length)} 项，共 {issues.length} 项</Typography>
      <Pagination count={totalPages} page={page} onChange={(_, next) => { setPage(next); scrollMainTo(0, 'smooth') }} size="small"/>
    </Stack>}
  </Stack>
}
