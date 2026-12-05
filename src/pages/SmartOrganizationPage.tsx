import BlockRoundedIcon from '@mui/icons-material/BlockRounded'
import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import CameraAltRoundedIcon from '@mui/icons-material/CameraAltRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import DescriptionRoundedIcon from '@mui/icons-material/DescriptionRounded'
import FolderOffRoundedIcon from '@mui/icons-material/FolderOffRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Checkbox, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, InputAdornment, LinearProgress, Pagination, Paper, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Typography } from '@mui/material'
import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { HelpTip } from '@/components/HelpTip'
import { EmptyState } from '@/components/ProductComponents'
import { AutoTagBackfillDialog } from '@/components/AutoTagBackfillDialog'
import { MissingMoviesCleanupDialog } from '@/components/MissingMoviesCleanupDialog'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge, isUserStateOrPlaybackPath, LMM_DATA_CHANGED_EVENT, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { scrollMainTo } from '@/utils/mainScroll'
import type { BatchNumberRepairPreview, MetadataRepairPreview, MetadataRepairScanCommand, OrphanResourceSummary, SmartImageRepairBreakdown, SmartImageRepairTask, SmartOrganizationCategoryKey, SmartOrganizationIssue, SmartOrganizationReport } from '@/types/media'

const OrphanResourcePanel = lazy(() => import('@/components/workspace/OrphanResourcePanel'))
const DuplicateOrganizerView = lazy(() => import('@/pages/OrganizerPage').then(module => ({ default: module.DuplicateOrganizerView })))
const embeddedFallback = <Box sx={{ display: 'grid', placeItems: 'center', minHeight: 160 }}><CircularProgress size={28}/></Box>

type OrganizationViewCategoryKey = SmartOrganizationCategoryKey | 'orphans'
type OrganizationViewCategory = { key: OrganizationViewCategoryKey; label: string; count: number }
type MetadataSubFilter = 'all' | 'unscraped' | 'partial' | 'ignored'
type ImageSubFilter = 'all' | 'standard' | 'local-shot' | 'no-number'

const repairTerminal = new Set(['Completed', 'CompletedWithErrors', 'CompletedWithWarnings', 'Failed', 'Blocked', 'NoResult', 'Cancelled', 'Skipped'])
const repairLabel = (status: string) => status === 'Completed' ? '修复成功' : status === 'Pending' || status === 'Retrying' ? '等待修复' : status === 'Paused' ? '已暂停' : status === 'CompletedWithErrors' ? '部分修复' : status === 'Skipped' ? '已跳过' : repairTerminal.has(status) ? '修复失败' : '修复中'

const isLocalScreenshotIssue = (item: SmartOrganizationIssue) => item.category === 'images' && item.title === '缺少截图或封面'
const isNoNumberImageIssue = (item: SmartOrganizationIssue) => item.category === 'images' && !isLocalScreenshotIssue(item) && item.detail.includes('未保存番号')
const isStandardRepairableImageIssue = (item: SmartOrganizationIssue) => item.category === 'images' && !isLocalScreenshotIssue(item) && !isNoNumberImageIssue(item)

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
  const category: OrganizationViewCategoryKey | undefined = routeCategory === 'orphans'
    ? 'orphans'
    : routeCategory === 'missing-media' || routeCategory === 'metadata' || routeCategory === 'images' || routeCategory === 'duplicates'
      ? routeCategory
      : undefined
  const backendCategory: SmartOrganizationCategoryKey | undefined = category === 'orphans' ? undefined : category
  const [error, setError] = useState('')
  const [repairNotice, setRepairNotice] = useState('')
  const [inlineRepairOpen, setInlineRepairOpen] = useState(false)
  const [missingCleanupOpen, setMissingCleanupOpen] = useState(false)
  const [selected, setSelected] = useState<number[]>([])
  const [selectedMeta, setSelectedMeta] = useState<number[]>([])
  const [metadataSubFilter, setMetadataSubFilter] = useState<MetadataSubFilter>('all')
  const [imageSubFilter, setImageSubFilter] = useState<ImageSubFilter>('all')
  const [issueQuery, setIssueQuery] = useState('')
  const [repairs, setRepairs] = useState<SmartImageRepairTask[]>([])
  const [submitting, setSubmitting] = useState(false)
  const [syncingMovieId, setSyncingMovieId] = useState<number>()
  const [batchSyncing, setBatchSyncing] = useState(false)
  const [screenshotMovieId, setScreenshotMovieId] = useState<number>()
  const [screenshotBackfilling, setScreenshotBackfilling] = useState(false)
  const [health, setHealth] = useState<Awaited<ReturnType<typeof bridge.healthCheckLatest>>>(null)
  const [healthRunning, setHealthRunning] = useState(false)
  const [numberRepairPreview, setNumberRepairPreview] = useState<BatchNumberRepairPreview>()
  const [selectedNumberRepairIds, setSelectedNumberRepairIds] = useState<number[]>([])
  const [numberRepairBusy, setNumberRepairBusy] = useState(false)
  const [suffixTagBusy, setSuffixTagBusy] = useState(false)
  const [autoTagPromptOpen, setAutoTagPromptOpen] = useState(false)
  const [ignoringMovieId, setIgnoringMovieId] = useState<number>()
  const [batchIgnoring, setBatchIgnoring] = useState(false)
  const [lastIgnoreAction, setLastIgnoreAction] = useState<{ movieIds: number[]; ignored: boolean } | null>(null)
  const [toolNotice, setToolNotice] = useState('')
  const applied = useRef(new Set<number>())

  const switchMetadataSubFilter = useCallback((next: MetadataSubFilter) => {
    setMetadataSubFilter(next)
    setSelectedMeta([])
  }, [])

  useEffect(() => {
    setInlineRepairOpen(false)
    setSelected([])
    setSelectedMeta([])
    setMetadataSubFilter('all')
    setImageSubFilter('all')
    setIssueQuery('')
  }, [category])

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
      setRepairNotice(`本次检查 ${states.length} 部：${linked} 部已创建或复用全站深度图片修复任务，${skipped} 部未入队${skipped ? '（请查看逐部原因）' : ''}。`)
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
    window.addEventListener(LMM_DELETION_CHANGED_EVENT, loadOrphanSummary)
    return () => window.removeEventListener(LMM_DELETION_CHANGED_EVENT, loadOrphanSummary)
  }, [loadOrphanSummary])

  const select = useCallback((next?: OrganizationViewCategoryKey, replace = false) => {
    const value = new URLSearchParams(params)
    if (!next) value.delete('category')
    else value.set('category', next)
    setParams(value, { replace })
  }, [params, setParams])

  const visibleCategories: OrganizationViewCategory[] = useMemo(() => (
    data
      ? [
          ...data.categories.filter(item => item.key !== 'tasks'),
          {
            key: 'orphans',
            label: `孤立资源${orphanSummary?.stale && orphanSummary.status !== 'Never' ? ' · 待更新' : ''}`,
            count: orphanSummary?.status === 'Never' ? 0 : orphanSummary?.confirmed ?? 0,
          },
        ]
      : []
  ), [data, orphanSummary])

  useEffect(() => {
    if (category || !data || visibleCategories.length === 0) return
    const firstWithIssues = visibleCategories.find(item => item.count > 0)?.key ?? 'duplicates'
    select(firstWithIssues, true)
  }, [category, data, select, visibleCategories])

  const runHealthCheck = async () => {
    setHealthRunning(true); setError(''); setToolNotice(''); setLastIgnoreAction(null)
    try {
      const [result] = await Promise.all([
        bridge.runHealthCheck(true),
        bridge.scanOrphans().catch(() => undefined),
      ])
      setHealth(result)
      await load(true)
      loadOrphanSummary()
      setToolNotice('已完成问题检查，并同步发起孤立资源扫描。')
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setHealthRunning(false)
    }
  }

  const openNumberRepairPreview = async () => {
    setNumberRepairBusy(true); setError(''); setToolNotice(''); setLastIgnoreAction(null)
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
      setLastIgnoreAction(null)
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
    setSuffixTagBusy(true); setError(''); setToolNotice(''); setLastIgnoreAction(null)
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

  const syncSingleMovie = async (movieId: number) => {
    setSyncingMovieId(movieId); setError(''); setToolNotice(''); setLastIgnoreAction(null)
    try {
      const launched = await bridge.syncMovie(movieId, undefined, true)
      setToolNotice(launched.message || `已将影片 #${movieId} 提交全站深度同步。`)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setSyncingMovieId(undefined)
    }
  }

  const syncSelectedMovies = async () => {
    if (selectedMeta.length === 0) return
    setBatchSyncing(true); setError(''); setToolNotice(''); setLastIgnoreAction(null)
    try {
      const result = await bridge.createBatchSync(selectedMeta, true)
      setSelectedMeta([])
      setToolNotice(result.message || `已将 ${result.count} 部影片加入全站深度同步队列。`)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBatchSyncing(false)
    }
  }

  const ignoreMovies = async (movieIds: number[], singleId?: number) => {
    const uniqueIds = Array.from(new Set(movieIds.filter(id => id > 0)))
    if (uniqueIds.length === 0) return
    if (singleId) setIgnoringMovieId(singleId)
    else setBatchIgnoring(true)
    setError(''); setToolNotice('')
    try {
      const result = await bridge.ignoreMetadataIssues(uniqueIds)
      setSelectedMeta(current => current.filter(id => !uniqueIds.includes(id)))
      setLastIgnoreAction(result.updatedCount > 0 ? { movieIds: uniqueIds, ignored: true } : null)
      setToolNotice(result.message)
      await load(true)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setIgnoringMovieId(undefined)
      setBatchIgnoring(false)
    }
  }

  const unignoreMovies = async (movieIds: number[], singleId?: number) => {
    const uniqueIds = Array.from(new Set(movieIds.filter(id => id > 0)))
    if (uniqueIds.length === 0) return
    if (singleId) setIgnoringMovieId(singleId)
    else setBatchIgnoring(true)
    setError(''); setToolNotice('')
    try {
      const result = await bridge.unignoreMetadataIssues(uniqueIds)
      setSelectedMeta(current => current.filter(id => !uniqueIds.includes(id)))
      setLastIgnoreAction(result.updatedCount > 0 ? { movieIds: uniqueIds, ignored: false } : null)
      setToolNotice(result.message)
      await load(true)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setIgnoringMovieId(undefined)
      setBatchIgnoring(false)
    }
  }

  const undoLastIgnore = async () => {
    if (!lastIgnoreAction || batchIgnoring) return
    const action = lastIgnoreAction
    setBatchIgnoring(true); setError(''); setToolNotice('')
    try {
      const result = action.ignored
        ? await bridge.unignoreMetadataIssues(action.movieIds)
        : await bridge.ignoreMetadataIssues(action.movieIds)
      setLastIgnoreAction(null)
      setSelectedMeta([])
      setToolNotice(`已撤销上次操作（${result.message}）`)
      await load(true)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBatchIgnoring(false)
    }
  }

  const generateSingleScreenshot = async (movieId: number) => {
    setScreenshotMovieId(movieId); setError(''); setToolNotice(''); setLastIgnoreAction(null)
    try {
      const result = await bridge.generateMovieImage(movieId, 'Screenshot', true, true)
      setToolNotice(result.message || `已为影片 #${movieId} 创建截图任务。`)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setScreenshotMovieId(undefined)
    }
  }

  const rawIssues = data?.issues.filter(item => item.category !== 'tasks') ?? []
  const ignoredMetaIssues = data?.ignoredMetadataIssues ?? []
  const metadataUnscrapedCount = useMemo(() => rawIssues.filter(item => item.category === 'metadata' && item.title === '未同步').length, [rawIssues])
  const metadataPartialCount = useMemo(() => rawIssues.filter(item => item.category === 'metadata' && item.title !== '未同步').length, [rawIssues])
  const imageStandardCount = useMemo(() => rawIssues.filter(isStandardRepairableImageIssue).length, [rawIssues])
  const localMissingShotIds = useMemo(() => rawIssues.filter(item => isLocalScreenshotIssue(item) && item.movieId).map(item => item.movieId!), [rawIssues])
  const imageNoNumberCount = useMemo(() => rawIssues.filter(isNoNumberImageIssue).length, [rawIssues])

  const filteredIssues = useMemo(() => {
    const q = issueQuery.trim().toLowerCase()
    if (category === 'metadata' && metadataSubFilter === 'ignored') {
      return ignoredMetaIssues.filter(item => !q || `${item.title} ${item.detail} ${item.movieId ?? ''}`.toLowerCase().includes(q))
    }
    return rawIssues.filter(item => {
      if (category === 'metadata') {
        if (metadataSubFilter === 'unscraped' && item.title !== '未同步') return false
        if (metadataSubFilter === 'partial' && item.title === '未同步') return false
      } else if (category === 'images') {
        if (imageSubFilter === 'standard' && !isStandardRepairableImageIssue(item)) return false
        if (imageSubFilter === 'local-shot' && !isLocalScreenshotIssue(item)) return false
        if (imageSubFilter === 'no-number' && !isNoNumberImageIssue(item)) return false
      }
      if (!q) return true
      return `${item.title} ${item.detail} ${item.movieId ?? ''}`.toLowerCase().includes(q)
    })
  }, [category, ignoredMetaIssues, imageSubFilter, issueQuery, metadataSubFilter, rawIssues])

  const selectableImageIds = useMemo(
    () => filteredIssues.filter(item => isStandardRepairableImageIssue(item) && item.movieId).map(item => item.movieId!),
    [filteredIssues],
  )
  const selectableMetaIds = useMemo(
    () => filteredIssues.filter(item => item.category === 'metadata' && item.movieId).map(item => item.movieId!),
    [filteredIssues],
  )

  const runMissingScreenshotBackfill = async () => {
    setScreenshotBackfilling(true); setError(''); setToolNotice(''); setLastIgnoreAction(null)
    try {
      const result = await bridge.backfillSmartScreenshots(localMissingShotIds)
      setToolNotice(result.message)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setScreenshotBackfilling(false)
    }
  }

  const completed = repairs.filter(item => repairTerminal.has(item.status)).length
  const repairing = repairs.some(item => !repairTerminal.has(item.status))
  const hasBatchIssues = category === 'missing-media' || category === 'metadata' || category === 'images'
  const repairableStandardCount = data?.imageRepairBreakdown ? data.imageRepairBreakdown.withNumber : imageStandardCount
  const hasRepairableStandardImages = data?.imageRepairBreakdown
    ? (data.imageRepairBreakdown.missingPoster + data.imageRepairBreakdown.missingFanart > 0 && data.imageRepairBreakdown.withNumber > 0)
    : imageStandardCount > 0

  return <WorkspacePage title="数据问题处理" description="按分类一站式排查并直接修复重复影片、缺失文件、资料缺项、图片异常与孤立资源。" primaryActions={[{ key: 'scan', label: healthRunning ? '扫描中…' : '一键扫描所有问题', variant: 'contained', disabled: healthRunning, onClick: () => void runHealthCheck() }, refreshAction(() => { void load(true); loadOrphanSummary() }, '刷新')]}
    error={error} loading={!data}>
    {data && <Stack spacing={1.75}>
      <Box role="tablist" aria-label="数据问题分类" sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.25 }}>
        {visibleCategories.map(item => <CategoryCard key={item.key} item={item} active={category === item.key} onClick={() => select(item.key)} imageBreakdown={item.key === 'images' ? data.imageRepairBreakdown : undefined}/>) }
      </Box>
      {toolNotice && (
        <Alert
          severity="success"
          onClose={() => { setToolNotice(''); setLastIgnoreAction(null) }}
          action={lastIgnoreAction ? <Button color="inherit" size="small" disabled={batchIgnoring} onClick={() => void undoLastIgnore()}>撤销</Button> : undefined}
        >
          {toolNotice}
        </Alert>
      )}
      {health?.status === 'Failed' && <Alert severity="error">最近健康检查失败：{health.errorMessage || '请重试健康检查。'}</Alert>}

      {category && category !== 'orphans' && category !== 'duplicates' && (
        <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
          <Stack spacing={1.25}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
              <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', minWidth: 0, flexWrap: 'wrap' }}>
                <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>
                  {data.categories.find(item => item.key === category)?.label}
                </Typography>
                <HelpTip title="「资料不完整」仅统计标准媒体库中缺少核心资料且未被忽略的影片；「图片异常」对标准媒体库检查封面/背景图，对普通与文件夹媒体库只要有有效截图或封面即视为正常；资料同步与缺图修复均默认开启全站深度重试。每类列表最多展示前 500 项。" />
                {health && health.status !== 'Failed' && (
                  <Typography variant="caption" color="text.secondary" sx={{ ml: { sm: 0.75 } }}>
                    · 最近检查：{health.status === 'Running' ? `检查中 (${health.completedChecks}/${health.totalChecks})` : (health.finishedAtUtc ? new Date(health.finishedAtUtc).toLocaleString() : '尚未完成')}
                  </Typography>
                )}
              </Stack>
              <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
                {category === 'missing-media' && <>
                  <Button variant="contained" color="error" size="small" disabled={(data.categories.find(c => c.key === 'missing-media')?.count ?? 0) === 0} onClick={() => setMissingCleanupOpen(true)}>一键清理缺失记录</Button>
                  <Button variant="outlined" size="small" onClick={() => navigate('/media?health=missing-media')}>在影片墙查看</Button>
                </>}
                {category === 'metadata' && <>
                  {metadataSubFilter !== 'ignored' ? (
                    <>
                      <Button variant="contained" size="small" startIcon={<SyncRoundedIcon/>} disabled={selectedMeta.length === 0 || batchSyncing || batchIgnoring} onClick={() => void syncSelectedMovies()}>{batchSyncing ? '同步入队中…' : `深度同步选中 (${selectedMeta.length})`}</Button>
                      <Button variant="outlined" color="inherit" size="small" disabled={selectedMeta.length === 0 || batchIgnoring || batchSyncing} onClick={() => void ignoreMovies(selectedMeta)} sx={{ color: 'text.secondary', borderColor: 'divider' }}>{batchIgnoring ? '忽略中…' : `忽略选中 (${selectedMeta.length})`}</Button>
                    </>
                  ) : (
                    <Button variant="contained" size="small" disabled={selectedMeta.length === 0 || batchIgnoring} onClick={() => void unignoreMovies(selectedMeta)}>{batchIgnoring ? '恢复中…' : `取消忽略选中 (${selectedMeta.length})`}</Button>
                  )}
                  <Button variant="outlined" size="small" disabled={numberRepairBusy} onClick={() => void openNumberRepairPreview()}>{numberRepairBusy ? '扫描番号中…' : '批量修复番号'}</Button>
                  <Button variant="outlined" size="small" disabled={suffixTagBusy} onClick={() => setAutoTagPromptOpen(true)}>{suffixTagBusy ? '补全标签中…' : '补全后缀自定义标签'}</Button>
                  <Button variant="text" size="small" onClick={() => navigate('/media?health=incomplete-all')}>影片墙</Button>
                </>}
                {category === 'images' && <>
                  {localMissingShotIds.length > 0 && (
                    <Button variant="contained" size="small" startIcon={<CameraAltRoundedIcon/>} disabled={screenshotBackfilling} onClick={() => void runMissingScreenshotBackfill()}>
                      {screenshotBackfilling ? '创建截图任务中…' : `一键补抽缺失截图 (${localMissingShotIds.length})`}
                    </Button>
                  )}
                  <Button
                    variant={localMissingShotIds.length === 0 ? 'contained' : 'outlined'}
                    size="small"
                    startIcon={<SyncRoundedIcon/>}
                    disabled={submitting || repairing || (selected.length === 0 && !hasRepairableStandardImages)}
                    onClick={() => void (selected.length > 0 ? repair(selected) : repair([], true))}
                  >
                    {selected.length > 0
                      ? `深度修复选中缺图 (${selected.length})`
                      : (repairableStandardCount > 0 ? `一键深度补全缺图 (${repairableStandardCount})` : '一键深度补全缺图')}
                  </Button>
                  <Button variant={inlineRepairOpen ? 'contained' : 'outlined'} size="small" onClick={() => setInlineRepairOpen(current => !current)}>{inlineRepairOpen ? '收起磁盘关联' : '关联磁盘图片/NFO'}</Button>
                </>}
              </Stack>
            </Stack>

            {hasBatchIssues && (
              <Stack direction={{ xs: 'column', md: 'row' }} spacing={1} sx={{ alignItems: { md: 'center' }, justifyContent: 'space-between', pt: 0.75, borderTop: 1, borderColor: 'divider' }}>
                <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75, alignItems: 'center' }}>
                  {category === 'metadata' && <>
                    <Chip clickable size="small" color={metadataSubFilter === 'all' ? 'primary' : 'default'} variant={metadataSubFilter === 'all' ? 'filled' : 'outlined'} label={`全部 (${metadataUnscrapedCount + metadataPartialCount})`} onClick={() => switchMetadataSubFilter('all')}/>
                    <Chip clickable size="small" color={metadataSubFilter === 'unscraped' ? 'primary' : 'default'} variant={metadataSubFilter === 'unscraped' ? 'filled' : 'outlined'} label={`未同步 (${metadataUnscrapedCount})`} onClick={() => switchMetadataSubFilter('unscraped')}/>
                    <Chip clickable size="small" color={metadataSubFilter === 'partial' ? 'primary' : 'default'} variant={metadataSubFilter === 'partial' ? 'filled' : 'outlined'} label={`缺核心资料 (${metadataPartialCount})`} onClick={() => switchMetadataSubFilter('partial')}/>
                    <Chip
                      clickable
                      size="small"
                      color={metadataSubFilter === 'ignored' ? 'primary' : 'default'}
                      variant={metadataSubFilter === 'ignored' ? 'filled' : 'outlined'}
                      label={`已忽略 (${ignoredMetaIssues.length})`}
                      onClick={() => switchMetadataSubFilter('ignored')}
                      sx={metadataSubFilter === 'ignored' ? undefined : { borderStyle: 'dashed', color: 'text.secondary' }}
                    />
                    {selectableMetaIds.length > 0 && (
                      <Button size="small" variant="text" onClick={() => setSelectedMeta(current => current.length === selectableMetaIds.length ? [] : selectableMetaIds)} sx={{ minWidth: 0, px: 0.75 }}>
                        {selectedMeta.length === selectableMetaIds.length && selectableMetaIds.length > 0 ? '取消全选' : `全选当前 (${selectableMetaIds.length})`}
                      </Button>
                    )}
                  </>}
                  {category === 'images' && <>
                    <Chip clickable size="small" color={imageSubFilter === 'all' ? 'primary' : 'default'} variant={imageSubFilter === 'all' ? 'filled' : 'outlined'} label={`全部 (${imageStandardCount + localMissingShotIds.length + imageNoNumberCount})`} onClick={() => setImageSubFilter('all')}/>
                    <Chip clickable size="small" color={imageSubFilter === 'standard' ? 'primary' : 'default'} variant={imageSubFilter === 'standard' ? 'filled' : 'outlined'} label={`标准库缺海报/背景 (${imageStandardCount})`} onClick={() => setImageSubFilter('standard')}/>
                    <Chip clickable size="small" color={imageSubFilter === 'local-shot' ? 'primary' : 'default'} variant={imageSubFilter === 'local-shot' ? 'filled' : 'outlined'} label={`普通/文件夹库缺截图 (${localMissingShotIds.length})`} onClick={() => setImageSubFilter('local-shot')}/>
                    <Chip clickable size="small" color={imageSubFilter === 'no-number' ? 'primary' : 'default'} variant={imageSubFilter === 'no-number' ? 'filled' : 'outlined'} label={`无番号需核对 (${imageNoNumberCount})`} onClick={() => setImageSubFilter('no-number')}/>
                    {selectableImageIds.length > 0 && (
                      <Button size="small" variant="text" disabled={submitting} onClick={() => setSelected(current => current.length === selectableImageIds.length ? [] : selectableImageIds)} sx={{ minWidth: 0, px: 0.75 }}>
                        {selected.length === selectableImageIds.length && selectableImageIds.length > 0 ? '取消全选' : `全选当前 (${selectableImageIds.length})`}
                      </Button>
                    )}
                  </>}
                  {category === 'missing-media' && (
                    <Typography variant="caption" color="text.secondary">可安全批量移除失效数据库记录（默认自动跳过已评分、已收藏影片，清理前自动备份数据库并可同步清理关联的受控图片/缓存）。</Typography>
                  )}
                </Box>
                <TextField
                  size="small"
                  placeholder="筛选番号 / 详情关键词"
                  value={issueQuery}
                  onChange={e => setIssueQuery(e.target.value)}
                  slotProps={{
                    input: {
                      startAdornment: <InputAdornment position="start"><SearchRoundedIcon fontSize="small"/></InputAdornment>,
                    },
                  }}
                  sx={{ width: { xs: '100%', md: 240 } }}
                />
              </Stack>
            )}
          </Stack>
        </Paper>
      )}

      {inlineRepairOpen && category === 'images' && <InlineMetadataRepairPanel onClose={() => setInlineRepairOpen(false)}/>}
      {repairNotice && <Alert severity="info" onClose={() => setRepairNotice('')}>{repairNotice}</Alert>}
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
          : <IssueList
              issues={filteredIssues}
              onMovie={(id) => navigate(`/movies/${id}`)}
              onTask={() => navigate('/tasks')}
              selectedImages={selected}
              onSelectImage={id => setSelected(current => current.includes(id) ? current.filter(value => value !== id) : [...current, id])}
              selectedMetadata={selectedMeta}
              onSelectMetadata={id => setSelectedMeta(current => current.includes(id) ? current.filter(value => value !== id) : [...current, id])}
              onSyncMovie={(id) => void syncSingleMovie(id)}
              syncingMovieId={syncingMovieId}
              isIgnoredMetadataView={category === 'metadata' && metadataSubFilter === 'ignored'}
              ignoringMovieId={ignoringMovieId}
              onIgnoreMovie={(id) => void ignoreMovies([id], id)}
              onUnignoreMovie={(id) => void unignoreMovies([id], id)}
              onScreenshot={(id) => void generateSingleScreenshot(id)}
              screenshotMovieId={screenshotMovieId}
              repairs={repairs}
              onRepair={id => void repair([id])}
              busy={submitting || repairing || batchIgnoring}
            />}
    </Stack>}

    <Dialog open={Boolean(numberRepairPreview)} onClose={() => !numberRepairBusy && setNumberRepairPreview(undefined)} maxWidth="md" fullWidth>
      <DialogTitle>批量修复标准番号预览</DialogTitle>
      <DialogContent dividers>
        {numberRepairPreview && <Stack spacing={1.5}>
          <Typography variant="body2" color="text.secondary">
            已检查 {numberRepairPreview.checkedMovies} 部标准库影片：可安全修复 {numberRepairPreview.safeUpdateCount} 部，存在番号冲突 {numberRepairPreview.conflictCount} 部（自动跳过），已同步跳过 {numberRepairPreview.alreadyScrapedCount} 部。执行修复时会同步补全文件名后缀自定义标签。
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
                          label={item.status === 'SafeUpdate' ? '可安全修复' : item.status === 'ConflictDuplicate' ? '番号冲突（跳过）' : '已同步（跳过）'}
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
    <MissingMoviesCleanupDialog
      open={missingCleanupOpen}
      onClose={() => setMissingCleanupOpen(false)}
      onCompleted={(result) => {
        setMissingCleanupOpen(false)
        setToolNotice(result.message)
        void load(true)
        loadOrphanSummary()
      }}
    />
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
    try { const next = await bridge.metadataRepair(taskId, signal); if (!signal?.aborted) setPreview(next) }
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
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>缺封面 {imageBreakdown.missingPoster} · 缺背景图 {imageBreakdown.missingFanart}</Typography>}
        {imageBreakdown && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>有番号 {imageBreakdown.withNumber} · 无番号 {imageBreakdown.noNumber}{(imageBreakdown.missingLocalCover ?? 0) > 0 ? ` · 缺截图 ${imageBreakdown.missingLocalCover}` : ''}</Typography>}
      </CardContent>
    </CardActionArea>
  </Card>
}

function IssueList({
  issues,
  onMovie,
  onTask,
  selectedImages,
  onSelectImage,
  selectedMetadata,
  onSelectMetadata,
  onSyncMovie,
  syncingMovieId,
  isIgnoredMetadataView,
  ignoringMovieId,
  onIgnoreMovie,
  onUnignoreMovie,
  onScreenshot,
  screenshotMovieId,
  repairs,
  onRepair,
  busy,
}: {
  issues: SmartOrganizationIssue[]
  onMovie: (id: number) => void
  onTask: () => void
  selectedImages: number[]
  onSelectImage: (id: number) => void
  selectedMetadata: number[]
  onSelectMetadata: (id: number) => void
  onSyncMovie: (id: number) => void
  syncingMovieId?: number
  isIgnoredMetadataView?: boolean
  ignoringMovieId?: number
  onIgnoreMovie?: (id: number) => void
  onUnignoreMovie?: (id: number) => void
  onScreenshot: (id: number) => void
  screenshotMovieId?: number
  repairs: SmartImageRepairTask[]
  onRepair: (id: number) => void
  busy: boolean
}) {
  const [page, setPage] = useState(1)
  const pageSize = 50
  const repairsByMovieId = useMemo(() => new Map(repairs.map(state => [state.movieId, state])), [repairs])
  const selectedImageSet = useMemo(() => new Set(selectedImages), [selectedImages])
  const selectedMetadataSet = useMemo(() => new Set(selectedMetadata), [selectedMetadata])
  const totalPages = Math.max(1, Math.ceil(issues.length / pageSize))
  useEffect(() => { if (page > totalPages) setPage(1) }, [page, totalPages])
  if (!issues.length) {
    return isIgnoredMetadataView
      ? <EmptyState title="暂无已忽略影片" description="在「全部」或「缺核心资料」中点击“忽略”后，对应影片会收在这里并可随时恢复。"/>
      : <EmptyState title="未发现需要处理的问题" description="当前检测范围内没有异常项。"/>
  }
  const visible = issues.slice((page - 1) * pageSize, page * pageSize)
  return <Stack spacing={1}>
    {visible.map((item, index) => {
      const repairState = item.category === 'images' && item.movieId ? repairsByMovieId.get(item.movieId) : undefined
      const canSelectImage = isStandardRepairableImageIssue(item) && Boolean(item.movieId)
      const isLocalShot = isLocalScreenshotIssue(item) && Boolean(item.movieId)
      const canSelectMetadata = item.category === 'metadata' && Boolean(item.movieId)
      return <Card key={`${item.category}-${item.movieId ?? ''}-${item.taskId ?? ''}-${(page - 1) * pageSize + index}`} variant="outlined">
      <CardContent sx={{ py: 1.15, '&:last-child': { pb: 1.15 } }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          {canSelectImage && <Checkbox size="small" checked={selectedImageSet.has(item.movieId!)} onChange={() => onSelectImage(item.movieId!)} slotProps={{ input: { 'aria-label': '选择修复图片' } }}/>}
          {canSelectMetadata && <Checkbox size="small" checked={selectedMetadataSet.has(item.movieId!)} onChange={() => onSelectMetadata(item.movieId!)} slotProps={{ input: { 'aria-label': isIgnoredMetadataView ? '选择取消忽略影片' : '选择同步影片' } }}/>}
          <Chip size="small" color={isIgnoredMetadataView ? 'default' : item.severity === 'error' ? 'error' : 'warning'} variant={isIgnoredMetadataView ? 'outlined' : 'filled'} label={item.title}/>
          {isIgnoredMetadataView && canSelectMetadata && <Chip size="small" variant="outlined" label="已忽略" sx={{ color: 'text.secondary' }}/>}
          {item.movieId && <Button size="small" onClick={() => onMovie(item.movieId!)}>查看影片</Button>}
          {canSelectMetadata && !isIgnoredMetadataView && (
            <>
              <Button size="small" disabled={busy || syncingMovieId === item.movieId} onClick={() => onSyncMovie(item.movieId!)}>{syncingMovieId === item.movieId ? '同步中…' : '深度同步'}</Button>
              {onIgnoreMovie && (
                <Button size="small" color="inherit" disabled={busy || ignoringMovieId === item.movieId} onClick={() => onIgnoreMovie(item.movieId!)} sx={{ color: 'text.secondary' }}>
                  {ignoringMovieId === item.movieId ? '忽略中…' : '忽略'}
                </Button>
              )}
            </>
          )}
          {canSelectMetadata && isIgnoredMetadataView && onUnignoreMovie && (
            <Button size="small" disabled={busy || ignoringMovieId === item.movieId} onClick={() => onUnignoreMovie(item.movieId!)}>
              {ignoringMovieId === item.movieId ? '恢复中…' : '取消忽略'}
            </Button>
          )}
          {canSelectImage && <Button size="small" disabled={busy} onClick={() => onRepair(item.movieId!)}>深度修复图片</Button>}
          {isLocalShot && <Button size="small" disabled={busy || screenshotMovieId === item.movieId} onClick={() => onScreenshot(item.movieId!)}>{screenshotMovieId === item.movieId ? '生成中…' : '生成截图'}</Button>}
          {repairState && <Chip size="small" label={repairLabel(repairState.status)}/>}
          {item.taskId && <Button size="small" onClick={onTask}>查看任务 #{item.taskId}</Button>}
        </Stack>
        <Typography variant="body2" color="text.secondary" sx={{ mt: .65 }}>{item.detail}</Typography>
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
