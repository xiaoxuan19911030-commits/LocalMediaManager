import BlockRoundedIcon from '@mui/icons-material/BlockRounded'
import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DescriptionRoundedIcon from '@mui/icons-material/DescriptionRounded'
import FolderOffRoundedIcon from '@mui/icons-material/FolderOffRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Checkbox, Chip, LinearProgress, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import type { SmartImageRepairBreakdown, SmartImageRepairTask, SmartOrganizationCategory, SmartOrganizationCategoryKey, SmartOrganizationIssue, SmartOrganizationReport } from '@/types/media'

const repairTerminal = new Set(['Completed', 'CompletedWithErrors', 'CompletedWithWarnings', 'Failed', 'Blocked', 'NoResult', 'Cancelled', 'Skipped'])
const repairLabel = (status: string) => status === 'Completed' ? '修复成功' : status === 'Pending' || status === 'Retrying' ? '等待修复' : status === 'Paused' ? '已暂停' : status === 'CompletedWithErrors' ? '部分修复' : status === 'Skipped' ? '已跳过' : repairTerminal.has(status) ? '修复失败' : '修复中'

const icons: Record<SmartOrganizationCategoryKey, ReactNode> = {
  duplicates: <ContentCopyRoundedIcon/>,
  'missing-media': <FolderOffRoundedIcon/>,
  metadata: <DescriptionRoundedIcon/>,
  images: <BrokenImageRoundedIcon/>,
  tasks: <BlockRoundedIcon/>,
}

export default function SmartOrganizationPage() {
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const [data, setData] = useState<SmartOrganizationReport>()
  const routeCategory = params.get('category')
  const category: SmartOrganizationCategoryKey | undefined = routeCategory === 'missing-media' || routeCategory === 'metadata' || routeCategory === 'images' || routeCategory === 'duplicates' || routeCategory === 'tasks' ? routeCategory : undefined
  const [error, setError] = useState('')
  const [repairNotice, setRepairNotice] = useState('')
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
    const request = bridge.smartOrganization(category, 500, controller.signal, refresh)
    request.then(result => {
      if (!controller.signal.aborted) setData(result)
    }).catch((reason: Error) => {
      if (!controller.signal.aborted) setError(reason.message)
    })
  }, [category])
  useEffect(() => {
    void load()
    return () => abortController.current?.abort()
  }, [load])
  useEffect(() => { void bridge.healthCheckLatest().then(setHealth).catch(() => undefined) }, [])
  const runHealthCheck = async () => {
    setHealthRunning(true); setError('')
    try { const result = await bridge.runHealthCheck(true); setHealth(result); await load(true) }
    catch (reason) { setError((reason as Error).message) }
    finally { setHealthRunning(false) }
  }

  const select = (next?: SmartOrganizationCategoryKey) => {
    const value = new URLSearchParams(params)
    if (!next || category === next) value.delete('category')
    else value.set('category', next)
    setParams(value)
  }
  const imageIds = data?.issues.filter(item => item.category === 'images' && item.movieId).map(item => item.movieId!) ?? []
  const completed = repairs.filter(item => repairTerminal.has(item.status)).length
  const repairing = repairs.some(item => !repairTerminal.has(item.status))
  return <WorkspacePage title="数据问题处理" description="集中查看和处理缺失文件、资料、图片、重复影片、孤立资源与失败任务。" primaryActions={[{ key: 'scan', label: healthRunning ? '扫描中…' : '一键扫描所有问题', variant: 'contained', disabled: healthRunning, onClick: () => void runHealthCheck() }, { key: 'orphan', label: '孤立资源', onClick: () => navigate('/orphan-resources') }, refreshAction(() => load(true), '刷新')]}
    error={error} loading={!data}>
    {data && <Stack spacing={2}>
      <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.25 }}>
        {data.categories.map(item => <CategoryCard key={item.key} item={item} active={category === item.key} onClick={() => select(item.key)} imageBreakdown={item.key === 'images' ? data.imageRepairBreakdown : undefined}/>) }
      </Box>
      {category && <Alert severity="info" action={<Button color="inherit" size="small" startIcon={<RefreshRoundedIcon/>} onClick={() => select()}>查看全部</Button>}>
        正在查看：{data.categories.find(item => item.key === category)?.label}。{category === 'images' ? '先恢复已有图片，仍缺失时才使用已配置的数据源；未保存番号的影片会被此入口跳过，可在详情核对番号或上传图片。' : '仅展示检测结果，不执行修复。'}
      </Alert>}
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
      <IssueList issues={data.issues} onMovie={(id) => navigate(`/movies/${id}`)} onTask={() => navigate('/tasks')}
        selected={selected} onSelect={id => setSelected(current => current.includes(id) ? current.filter(value => value !== id) : [...current, id])}
        repairs={repairs} onRepair={id => void repair([id])} busy={submitting || repairing}/>
    </Stack>}
  </WorkspacePage>
}

function CategoryCard({ item, active, onClick, imageBreakdown }: { item: SmartOrganizationCategory; active: boolean; onClick: () => void; imageBreakdown?: SmartImageRepairBreakdown }) {
  return <Card variant="outlined" sx={{ borderColor: active ? 'primary.main' : 'divider', bgcolor: active ? 'action.selected' : undefined }}>
    <CardActionArea onClick={onClick} sx={{ minHeight: 112 }}>
      <CardContent sx={{ '&:last-child': { pb: 2 } }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', color: item.count ? 'warning.main' : 'success.main' }}>{icons[item.key]}<Typography sx={{ fontWeight: 800 }}>{item.label}</Typography></Stack>
        <Typography variant="h4" sx={{ mt: 1, fontWeight: 850 }}>{item.count}</Typography>
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>缺 Poster {imageBreakdown.missingPoster} · 缺 Fanart {imageBreakdown.missingFanart}</Typography>}
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>有番号 {imageBreakdown.withNumber} · 无番号 {imageBreakdown.noNumber}</Typography>}
      </CardContent>
    </CardActionArea>
  </Card>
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
