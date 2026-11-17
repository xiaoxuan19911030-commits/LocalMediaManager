import BlockRoundedIcon from '@mui/icons-material/BlockRounded'
import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import DescriptionRoundedIcon from '@mui/icons-material/DescriptionRounded'
import FolderOffRoundedIcon from '@mui/icons-material/FolderOffRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Checkbox, Chip, LinearProgress, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import OrphanResourcePanel from '@/components/workspace/OrphanResourcePanel'
import { DuplicateOrganizerView } from '@/pages/OrganizerPage'
import MetadataCompletionPage from '@/pages/MetadataCompletionPage'
import { bridge } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import type { MetadataRepairPreview, MetadataRepairScanCommand, OrphanResourceSummary, SmartImageRepairBreakdown, SmartImageRepairTask, SmartOrganizationCategoryKey, SmartOrganizationIssue, SmartOrganizationReport } from '@/types/media'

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
  const abortController = useRef<AbortController | undefined>(undefined)
  const load = useCallback((refresh = false) => {
    abortController.current?.abort()
    const controller = new AbortController()
    abortController.current = controller
    setError('')
    const request = bridge.smartOrganization(backendCategory, 500, controller.signal, refresh)
    request.then(result => {
      if (!controller.signal.aborted) setData(result)
    }).catch((reason: Error) => {
      if (!controller.signal.aborted) setError(reason.message)
    })
  }, [backendCategory])
  useEffect(() => {
    void load()
    return () => abortController.current?.abort()
  }, [load])
  useEffect(() => { void bridge.healthCheckLatest().then(setHealth).catch(() => undefined) }, [])
  useEffect(() => { void bridge.orphanSummary().then(setOrphanSummary).catch(() => undefined) }, [data])
  const runHealthCheck = async () => {
    setHealthRunning(true); setError('')
    try { const result = await bridge.runHealthCheck(true); setHealth(result); await load(true) }
    catch (reason) { setError((reason as Error).message) }
    finally { setHealthRunning(false) }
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
  return <WorkspacePage title="数据问题处理" description="集中查看和处理缺失文件、资料、图片、重复影片与孤立资源。" primaryActions={[{ key: 'scan', label: healthRunning ? '扫描中…' : '一键扫描所有问题', variant: 'contained', disabled: healthRunning, onClick: () => void runHealthCheck() }, refreshAction(() => load(true), '刷新')]}
    error={error} loading={!data}>
    {data && <Stack spacing={2}>
      <Box role="tablist" aria-label="数据问题分类" sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.25 }}>
        {visibleCategories.map(item => <CategoryCard key={item.key} item={item} active={category === item.key} onClick={() => select(item.key)} imageBreakdown={item.key === 'images' ? data.imageRepairBreakdown : undefined}/>) }
      </Box>
      {category && category !== 'orphans' && <Alert severity="info" action={<Button color="inherit" size="small" startIcon={<RefreshRoundedIcon/>} onClick={() => select()}>查看全部</Button>}>
        正在查看：{data.categories.find(item => item.key === category)?.label}。{category === 'images' ? '先恢复已有图片，仍缺失时才使用已配置的数据源；未保存番号的影片会被此入口跳过，可在详情核对番号或上传图片。' : '仅展示检测结果，不执行修复。'}
      </Alert>}
      {category && category !== 'orphans' && <CategoryRepairActions category={category} navigate={navigate} inlineRepairOpen={inlineRepairOpen} onToggleInlineRepair={() => setInlineRepairOpen(current => !current)} inlineCompletionOpen={inlineCompletionOpen} onToggleInlineCompletion={() => setInlineCompletionOpen(current => !current)}/>}
      {inlineRepairOpen && category === 'images' && <InlineMetadataRepairPanel onClose={() => setInlineRepairOpen(false)}/>}
      {inlineCompletionOpen && category === 'metadata' && <MetadataCompletionPage embedded/>}
      {health && <Alert severity={health.status === 'Failed' ? 'error' : 'info'}>最近健康检查：{health.status === 'Running' ? `正在检查 ${health.currentCheck || '准备中'}（${health.completedChecks}/${health.totalChecks}）` : `${health.finishedAtUtc ? new Date(health.finishedAtUtc).toLocaleString() : '未完成'}，${health.results.length} 项检查已保存`}。扫描只记录问题，不自动修复。</Alert>}
      <Alert severity="info">“资料不完整”按缺少核心资料的影片计数；“图片异常”按缺少可访问 Poster 或 Fanart 的影片计数，同一影片可同时出现在两类。只补齐其中一张图片时，该影片仍计入图片异常。有番号也不保证来源有结果或图片可下载。离线元数据修复只关联磁盘上已有的资源，不能凭空补图；定向元数据补全每次最多处理 20 部。每类最多显示前 500 项。</Alert>
      {category === 'images' && <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
        <Button disabled={!imageIds.length || submitting} onClick={() => setSelected(selected.length ? [] : imageIds)}>{selected.length ? '取消全选' : '全选当前列表'}</Button>
        <Button variant="contained" disabled={!selected.length || submitting || repairing} onClick={() => void repair(selected)}>修复选中（{selected.length}）</Button>
        <Button disabled={submitting || repairing || !data.categories.find(item => item.key === 'images')?.count} onClick={() => void repair([], true)}>尝试修复全部缺图</Button>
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
      {category === 'orphans' ? <OrphanResourcePanel /> : category === 'duplicates' ? <DuplicateOrganizerView embedded /> : <IssueList issues={visibleIssues} onMovie={(id) => navigate(`/movies/${id}`)} onTask={() => navigate('/tasks')}
        selected={selected} onSelect={id => setSelected(current => current.includes(id) ? current.filter(value => value !== id) : [...current, id])}
        repairs={repairs} onRepair={id => void repair([id])} busy={submitting || repairing}/>}
    </Stack>}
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
  const load = useCallback(async () => {
    if (!taskId) return
    try { setPreview(await bridge.metadataRepair(taskId)); setError('') }
    catch (reason) { setError((reason as Error).message) }
  }, [taskId])
  useEffect(() => { void load() }, [load])
  useEffect(() => {
    if (!taskId || !preview || !['Pending', 'Running'].includes(preview.status)) return
    const timer = window.setInterval(() => { void load() }, 1200)
    return () => window.clearInterval(timer)
  }, [load, preview, taskId])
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
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>有番号 {imageBreakdown.withNumber} · 无番号 {imageBreakdown.noNumber}</Typography>}
      </CardContent>
    </CardActionArea>
  </Card>
}

function CategoryRepairActions({ category, navigate, inlineRepairOpen, onToggleInlineRepair, inlineCompletionOpen, onToggleInlineCompletion }: { category: OrganizationViewCategoryKey; navigate: ReturnType<typeof useNavigate>; inlineRepairOpen: boolean; onToggleInlineRepair: () => void; inlineCompletionOpen: boolean; onToggleInlineCompletion: () => void }) {
  if (category === 'missing-media') return <RepairActionBar description="影片墙支持查看缺失原始媒体并继续使用现有的影片操作和安全删除流程。"><Button variant="contained" onClick={() => navigate('/media?health=missing-media')}>打开影片墙处理</Button><Button variant="outlined" onClick={() => navigate('/libraries')}>打开媒体库清理</Button></RepairActionBar>
  if (category === 'metadata') return <RepairActionBar description="复用现有定向补全、影片墙批量同步和 Provider 路由，不在问题页另建修复逻辑。"><Button variant={inlineCompletionOpen ? 'contained' : 'outlined'} onClick={onToggleInlineCompletion}>{inlineCompletionOpen ? '收起定向补全' : '定向元数据补全'}</Button><Button variant="outlined" onClick={() => navigate('/media?health=incomplete')}>打开影片墙同步</Button></RepairActionBar>
  if (category === 'images') return <RepairActionBar description="当前页面支持逐项或批量修复；关联磁盘上已有图片或 NFO 直接在本页下方完成。"><Button variant={inlineRepairOpen ? 'contained' : 'outlined'} onClick={onToggleInlineRepair}>{inlineRepairOpen ? '收起关联修复' : '关联已有图片/NFO'}</Button></RepairActionBar>
  return null
}

function RepairActionBar({ description, children }: { description: string; children: ReactNode }) {
  return <Alert severity="info" action={<Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>{children}</Stack>}>{description}</Alert>
}

function IssueList({ issues, onMovie, onTask, selected, onSelect, repairs, onRepair, busy }: { issues: SmartOrganizationIssue[]; onMovie: (id: number) => void; onTask: () => void; selected: number[]; onSelect: (id: number) => void; repairs: SmartImageRepairTask[]; onRepair: (id: number) => void; busy: boolean }) {
  if (!issues.length) return <EmptyState title="未发现需要处理的问题" description="当前检测范围内的媒体、资料、图片和任务都没有异常。"/>
  return <Stack spacing={1}>
    {issues.map((item, index) => <Card key={`${item.category}-${item.movieId ?? ''}-${item.taskId ?? ''}-${index}`} variant="outlined">
      <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          {item.category === 'images' && item.movieId && <Checkbox checked={selected.includes(item.movieId)} onChange={() => onSelect(item.movieId!)} slotProps={{ input: { 'aria-label': '选择修复图片' } }}/ >}
          <Chip size="small" color={item.severity === 'error' ? 'error' : 'warning'} label={item.title}/>
          {item.movieId && <Button size="small" onClick={() => onMovie(item.movieId!)}>查看影片</Button>}
          {item.category === 'images' && item.movieId && <Button size="small" disabled={busy} onClick={() => onRepair(item.movieId!)}>修复图片</Button>}
          {item.category === 'images' && repairs.find(state => state.movieId === item.movieId) && <Chip size="small" label={repairLabel(repairs.find(state => state.movieId === item.movieId)!.status)}/>}
          {item.taskId && <Button size="small" onClick={onTask}>查看任务 #{item.taskId}</Button>}
        </Stack>
        <Typography variant="body2" color="text.secondary" sx={{ mt: .75 }}>{item.detail}</Typography>
        {item.category === 'images' && repairs.find(state => state.movieId === item.movieId)?.message && <Typography variant="body2">{repairs.find(state => state.movieId === item.movieId)!.message}</Typography>}
      </CardContent>
    </Card>)}
  </Stack>
}
