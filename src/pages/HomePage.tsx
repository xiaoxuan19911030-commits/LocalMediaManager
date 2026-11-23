import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import DescriptionRoundedIcon from '@mui/icons-material/DescriptionRounded'
import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import FolderOffRoundedIcon from '@mui/icons-material/FolderOffRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import PlayCircleRoundedIcon from '@mui/icons-material/PlayCircleRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import TaskAltRoundedIcon from '@mui/icons-material/TaskAltRounded'
import WarningAmberRoundedIcon from '@mui/icons-material/WarningAmberRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, CircularProgress, IconButton, Paper, Snackbar, Stack, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { MediaCard } from '@/components/MediaCard'
import { EmptyState, StatCard, SurfaceSection } from '@/components/ProductComponents'
import { bridge, LMM_DATA_CHANGED_EVENT, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { playMovie } from '@/services/desktopPlayback'
import { prefetchMovieImageTickets } from '@/services/imageResources'
import type { OrphanResourceSummary, DashboardPending, DashboardSummary, MediaItem, SmartOrganizationReport } from '@/types/media'

function formatDateTime(value?: string) {
  if (!value) return '暂无记录'
  if (value === 'pending') return '统计进行中（当前数字为实时口径）'
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString()
}

function normalizeDashboard(input: DashboardSummary): DashboardSummary {
  return {
    ...input,
    standardMovieCount: input.standardMovieCount ?? input.metadataHealth.totalMovies,
    localMovieCount: input.localMovieCount ?? 0,
    unassignedMovieCount: input.unassignedMovieCount ?? 0,
    completeMetadataCount: input.completeMetadataCount ?? 0,
    pendingMetadataCount: input.pendingMetadataCount ?? 0,
    unscrapedCount: input.unscrapedCount ?? 0,
    actorCount: input.actorCount ?? 0,
    directorCount: input.directorCount ?? 0,
    tagCount: input.tagCount ?? 0,
    seriesCount: input.seriesCount ?? 0,
    studioCount: input.studioCount ?? 0,
    maintenance: input.maintenance ?? {
      healthyMovies: Math.max(0, input.movieCount - (input.missingFileCount ?? 0)),
      pendingMovies: input.pendingMetadataCount ?? 0,
      unscrapedMovies: input.unscrapedCount ?? 0,
      duplicateMovies: 0,
      missingImages: 0,
      missingNfo: 0,
      cacheProblems: 0,
      invalidResourceRecords: 0,
      unregisteredResources: 0,
    },
    metadataHealth: input.metadataHealth,
    metadataCompletion: input.metadataCompletion ?? {
      pendingCompletion: undefined,
      providerAllFailed: undefined,
      numberAnomalies: undefined,
      offlineRepairable: undefined,
    },
    recentActivity: input.recentActivity ?? [],
    libraries: input.libraries ?? [],
    topTags: input.topTags ?? [],
    topActors: input.topActors ?? [],
    topDirectors: input.topDirectors ?? [],
    topStudios: input.topStudios ?? [],
    topSeries: input.topSeries ?? [],
    recommendations: input.recommendations ?? [],
    recentImports: input.recentImports ?? [],
    recentPlays: input.recentPlays ?? [],
  }
}

export default function HomePage() {
  const [orphans, setOrphans] = useState<OrphanResourceSummary>()
  const [dashboard, setDashboard] = useState<DashboardSummary>()
  const [organization, setOrganization] = useState<SmartOrganizationReport>()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [refreshing, setRefreshing] = useState(false)
  const [recommendationsLoading, setRecommendationsLoading] = useState(false)
  const navigate = useNavigate()
  const inFlight = useRef<Promise<void> | undefined>(undefined)
  const abortController = useRef<AbortController | undefined>(undefined)
  const organizationInFlight = useRef<Promise<void> | undefined>(undefined)
  const organizationAbortController = useRef<AbortController | undefined>(undefined)
  const recommendationViewport = useRef<HTMLDivElement>(null)
  const organizationLoadedAt = useRef(0)
  const lastDashboardLoadedAt = useRef(0)
  const [recommendationLimit, setRecommendationLimit] = useState(() => Math.max(1, Math.min(8, Math.floor((Math.max(360, window.innerWidth - 280)) / 184))))
  const disposed = useRef(false)
  const queuedForceRefresh = useRef(false)
  const queuedUserStateOnly = useRef(true)
  const consecutiveFailures = useRef(0)
  const cooldownUntil = useRef(0)
  const dashboardView = dashboard ? normalizeDashboard(dashboard) : undefined
  const recommendations = dashboardView?.recommendations ?? []

  const load = useCallback(async (showLoading = false, forceRefresh = false, userStateOnly = false, refreshOrganization = false) => {
    if (disposed.current) return
    if (inFlight.current) {
      if (forceRefresh) {
        queuedForceRefresh.current = true
        queuedUserStateOnly.current = queuedUserStateOnly.current && userStateOnly
      }
      return inFlight.current
    }
    if (!forceRefresh && Date.now() < cooldownUntil.current) return
    if (showLoading) setDashboard(undefined)
    setRefreshing(true)
    const controller = new AbortController()
    abortController.current = controller
    const run = (async () => {
      const retryDelays = [0, 750, 2000, 5000]
      let failure: unknown
      for (const delay of retryDelays) {
        if (delay) await new Promise(resolve => window.setTimeout(resolve, delay))
        if (disposed.current) return
        try {
          const value = await bridge.dashboard(forceRefresh, controller.signal, userStateOnly)
          if (isDashboardPending(value)) {
            failure = new Error(value.message)
            continue
          }
          if (disposed.current) return
          if (value.recommendations?.length) void prefetchMovieImageTickets(value.recommendations.map(item => item.item.dataId))
          lastDashboardLoadedAt.current = Date.now()
          setDashboard(value)
          if (!userStateOnly && !organizationInFlight.current && (refreshOrganization || Date.now() - organizationLoadedAt.current >= 60_000)) {
            const organizationController = new AbortController()
            organizationAbortController.current = organizationController
            const organizationRun = bridge.smartOrganization(undefined, 1, organizationController.signal, refreshOrganization).then(result => {
              if (!disposed.current) {
                organizationLoadedAt.current = Date.now()
                setOrganization(result)
              }
            }).catch(() => {
              if (!disposed.current) setOrganization(undefined)
            }).finally(() => {
              if (organizationInFlight.current === organizationRun) organizationInFlight.current = undefined
              if (organizationAbortController.current === organizationController) organizationAbortController.current = undefined
            })
            organizationInFlight.current = organizationRun
          }
          consecutiveFailures.current = 0
          cooldownUntil.current = 0
          setError('')
          return
        } catch (reason) {
          if (controller.signal.aborted || disposed.current) return
          failure = reason
        }
      }
      if (disposed.current || controller.signal.aborted) return
      consecutiveFailures.current += 1
      cooldownUntil.current = Date.now() + Math.min(60_000, 2_000 * 2 ** Math.min(consecutiveFailures.current - 1, 5))
      setError(failure instanceof Error ? failure.message : String(failure))
    })()
    inFlight.current = run
    try {
      await run
    } finally {
      if (inFlight.current === run) inFlight.current = undefined
      if (abortController.current === controller) abortController.current = undefined
      setRefreshing(false)
      if (!disposed.current && queuedForceRefresh.current) {
        queuedForceRefresh.current = false
        const onlyUserState = queuedUserStateOnly.current
        queuedUserStateOnly.current = true
        window.setTimeout(() => void load(false, true, onlyUserState), 0)
      }
    }
  }, [])

  useEffect(() => {
    disposed.current = false
    // Reuse the persisted snapshot for first paint; explicit refresh still uses the
    // force-refresh path below and avoids the cold dashboard/cleanup contention.
    void load(false, false)
    const refreshWhenVisible = () => { if (document.visibilityState === 'visible' && Date.now() - lastDashboardLoadedAt.current >= 15_000) void load() }
    const refreshAfterChange = (event: Event) => {
      const path = (event as CustomEvent<{ path?: string }>).detail?.path ?? ''
      if (path.endsWith('/playback-position')) return
      const onlyUserState = /^\/api\/videos\/(?:\d+\/state|batch\/(?:rating|favorite)|\d+\/playback-record)$/.test(path)
      if (onlyUserState) {
        if (document.visibilityState === 'visible') void load(false, true, true)
        return
      }
      organizationAbortController.current?.abort()
      organizationAbortController.current = undefined
      organizationInFlight.current = undefined
      organizationLoadedAt.current = 0
      if (document.visibilityState === 'visible') void load(false, true)
    }
    window.addEventListener('focus', refreshWhenVisible)
    window.addEventListener(LMM_DATA_CHANGED_EVENT, refreshAfterChange)
    document.addEventListener('visibilitychange', refreshWhenVisible)
    const poll = window.setInterval(refreshWhenVisible, 30_000)
    return () => {
      disposed.current = true
      abortController.current?.abort()
      organizationAbortController.current?.abort()
      window.removeEventListener('focus', refreshWhenVisible)
      window.removeEventListener(LMM_DATA_CHANGED_EVENT, refreshAfterChange)
      document.removeEventListener('visibilitychange', refreshWhenVisible)
      window.clearInterval(poll)
    }
  }, [load])

  useEffect(() => {
    let active = true
    const update = () => { void bridge.orphanSummary().then(value => { if (active) setOrphans(value) }).catch(() => undefined) }
    const deletion = () => { update(); void load(false, true) }
    update()
    window.addEventListener(LMM_DELETION_CHANGED_EVENT, deletion)
    return () => { active = false; window.removeEventListener(LMM_DELETION_CHANGED_EVENT, deletion) }
  }, [load])

  useEffect(() => {
    const viewport = recommendationViewport.current
    if (!viewport) return
    const updateLimit = () => {
      const gap = window.innerWidth >= 900 ? 12 : 10
      const minCardWidth = window.innerWidth < 600 ? 150 : 170
      const limit = Math.max(1, Math.floor((viewport.clientWidth + gap) / (minCardWidth + gap)))
      setRecommendationLimit(current => current === limit ? current : limit)
    }
    const observer = new ResizeObserver(updateLimit)
    observer.observe(viewport)
    updateLimit()
    return () => observer.disconnect()
  }, [recommendations.length])

  const play = useCallback((item: MediaItem) => {
    void playMovie(item.dataId, undefined, undefined, { code: item.code, title: item.title })
      .then(() => setNotice(`正在打开：${item.code}`))
      .catch((reason: Error) => setNotice(reason.message))
  }, [])
  const openRecommendation = useCallback((item: MediaItem) => {
    navigate(`/movies/${item.dataId}`)
  }, [navigate])
  const rateRecommendation = useCallback((item: MediaItem, value: number | null) => {
    setDashboard(current => current ? {
      ...current,
      recommendations: current.recommendations.map(rec => rec.item.dataId === item.dataId
        ? { ...rec, item: { ...rec.item, grade: value ?? 0, favorite: value !== null && value >= 1 } }
        : rec),
    } : current)
    void bridge.setUserState(item.dataId, value === null ? { clearRating: true } : { rating: value })
      .then(() => {
        window.dispatchEvent(new CustomEvent('lmm:user-state-updated', { detail: { movieId: item.dataId, rating: value ?? 0 } }))
        setNotice(value === null ? '已清除评分' : '已保存评分')
      })
      .catch((reason: Error) => {
        setNotice(reason.message)
        void load(false, true, true)
      })
  }, [load])
  const swapRecommendations = useCallback(async () => {
    if (recommendationsLoading) return
    setRecommendationsLoading(true)
    try {
      const excludeIds = recommendations.map(rec => rec.item.dataId)
      const next = await bridge.personalRecommendations(12, excludeIds)
      if (next.length) void prefetchMovieImageTickets(next.map(rec => rec.item.dataId))
      setDashboard(current => current ? { ...current, recommendations: next } : current)
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setRecommendationsLoading(false)
    }
  }, [recommendations, recommendationsLoading])
  const dismissRecommendation = useCallback(async (movieId: number) => {
    const remainingIds = recommendations.filter(rec => rec.item.dataId !== movieId).map(rec => rec.item.dataId)
    setDashboard(current => current ? {
      ...current,
      recommendations: current.recommendations.filter(rec => rec.item.dataId !== movieId),
    } : current)
    try {
      await bridge.dismissRecommendation(movieId)
      setNotice('已标记不感兴趣，后续将减少此类推荐')
      const fresh = await bridge.personalRecommendations(12, remainingIds)
      if (fresh.length) {
        void prefetchMovieImageTickets(fresh.map(rec => rec.item.dataId))
        setDashboard(current => {
          if (!current) return current
          const existing = current.recommendations.filter(rec => rec.item.dataId !== movieId)
          const haveIds = new Set(existing.map(rec => rec.item.dataId))
          const merged = [...existing, ...fresh.filter(rec => rec.item.dataId !== movieId && !haveIds.has(rec.item.dataId))].slice(0, 12)
          return { ...current, recommendations: merged }
        })
      }
    } catch (reason) {
      setNotice((reason as Error).message)
    }
  }, [recommendations])
  const organizationCount = (key: 'duplicates' | 'missing-media' | 'metadata' | 'images' | 'tasks') => organization ? (organization.categories.find(item => item.key === key)?.count ?? 0) : '—'
  const recommendationWall = recommendations.length
    ? <Box ref={recommendationViewport} sx={{ display: 'grid', gridTemplateColumns: `repeat(${Math.min(recommendations.length, recommendationLimit)}, minmax(0, 1fr))`, gap: { xs: 1.25, md: 1.5 }, overflow: 'hidden', pb: .5, '& > *': { minWidth: 0 } }}>{recommendations.slice(0, recommendationLimit).map((recommendation) => <Box key={recommendation.item.dataId} sx={{ position: 'relative' }}>
      <Tooltip title="不感兴趣">
        <IconButton
          size="small"
          aria-label="不感兴趣"
          onClick={(event) => { event.stopPropagation(); void dismissRecommendation(recommendation.item.dataId) }}
          sx={{
            position: 'absolute',
            top: 6,
            right: 6,
            zIndex: 3,
            width: 26,
            height: 26,
            bgcolor: 'rgba(15, 18, 25, 0.62)',
            color: '#fff',
            '&:hover': { bgcolor: 'rgba(15, 18, 25, 0.88)' },
          }}
        >
          <CloseRoundedIcon sx={{ fontSize: 16 }}/>
        </IconButton>
      </Tooltip>
      <MediaCard item={recommendation.item} onPlay={play} onOpen={openRecommendation} onRatingClick={rateRecommendation}/>
      <Tooltip title={recommendation.reasons.join('；')}><Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block', mt: .5, px: .25 }}>{recommendation.reasons.length > 1 ? recommendation.reasons.slice(1).join(' · ') : recommendation.reasons[0] ?? ''}</Typography></Tooltip>
    </Box>)}</Box>
    : <EmptyState title="暂无可能喜欢" description="收藏、正向评分或播放记录出现后，会按已有影片资料生成本地推荐。"/>

  const retryDashboard = () => { void load(false, true, false, true) }

  return <Box>
    {error && <Alert severity="error" action={<Button color="inherit" size="small" onClick={retryDashboard} disabled={refreshing}>{refreshing ? '重试中…' : '重新加载'}</Button>}>Dashboard 读取失败：{error}</Alert>}
    {!dashboardView && !error ? <Box sx={{ minHeight: 360, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box> : dashboardView && <Stack spacing={2.5}>
      <Paper variant="outlined" sx={{ p: { xs: 2, md: 2.75 }, borderRadius: 3 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between' }}>
          <Box>
            <Typography variant="overline" color="primary.main" sx={{ fontWeight: 850 }}>Dashboard</Typography>
            <Typography variant="h4" sx={{ fontWeight: 900, fontSize: { xs: '1.5rem', md: '2.125rem' } }}>媒体库总览</Typography>
            <Typography color="text.secondary" sx={{ mt: .75 }}>集中查看影片、资料状态与需要处理的问题。</Typography>
          </Box>
          <Stack direction="row" useFlexGap spacing={1} sx={{ flexWrap: 'wrap' }}>
            <Stack direction="row" spacing={.5} sx={{ alignItems: 'center' }}>
              <Typography variant="caption" color="text.secondary">最后统计 {formatDateTime(dashboardView.metadataHealth.analyzedAt)}</Typography>
              <Tooltip title="刷新统计"><span><IconButton size="small" aria-label="刷新统计" disabled={refreshing} onClick={() => void load(false, true, false, true)}>{refreshing ? <CircularProgress size={18}/> : <RefreshRoundedIcon/>}</IconButton></span></Tooltip>
            </Stack>
            <Button variant="contained" startIcon={<MovieRoundedIcon/>} onClick={() => navigate('/media')}>影片墙</Button>
            <Button variant="outlined" startIcon={<SearchRoundedIcon/>} onClick={() => navigate('/search')}>搜索</Button>
          </Stack>
        </Stack>
      </Paper>
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: 'repeat(2,minmax(0,1fr))' }, gridTemplateAreas: { xs: '"core" "need" "materials" "data"', lg: '"core need" "materials data"' }, gap: 2.5, alignItems: 'stretch' }}>
      <Box sx={{ gridArea: 'core', height: '100%', '& > .MuiPaper-root': { height: '100%' } }}><SurfaceSection title="核心总览" description="媒体库与个人使用情况">
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2,minmax(0,1fr))', md: 'repeat(4,minmax(0,1fr))' }, gap: 1.25 }}>
        <Box onClick={() => navigate('/media')} sx={{ cursor: 'pointer' }}><StatCard label="全部影片" value={dashboardView.movieCount} icon={<MovieRoundedIcon/>}/></Box>
        <Box onClick={() => navigate('/favorites')} sx={{ cursor: 'pointer' }}><StatCard label="收藏" value={dashboardView.favoriteCount} icon={<FavoriteRoundedIcon/>} tone="error.main"/></Box>
        <Box onClick={() => navigate('/history')} sx={{ cursor: 'pointer' }}><StatCard label="播放过" value={dashboardView.playedCount} icon={<PlayCircleRoundedIcon/>} tone="success.main"/></Box>
        <Box onClick={() => navigate('/tasks')} sx={{ cursor: 'pointer' }}><StatCard label="活动任务" value={dashboardView.activeTaskCount} icon={<SyncRoundedIcon/>} tone="warning.main"/></Box>
      </Box>
      </SurfaceSection></Box>
      <Box sx={{ gridArea: 'materials', height: '100%', '& > .MuiPaper-root': { height: '100%' } }}><SurfaceSection title="资料状态" description={`覆盖率分母：Standard ${dashboardView.standardMovieCount} 部`}>
          <Stack spacing={2}>
            <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2,minmax(0,1fr))', md: 'repeat(3,minmax(0,1fr))' }, gap: 1 }}>
              <Box onClick={() => navigate('/media?health=complete')} sx={{ cursor: 'pointer' }}><StatCard label="已同步" value={dashboardView.completeMetadataCount} icon={<TaskAltRoundedIcon/>} tone="success.main"/></Box>
              <Box onClick={() => navigate('/media?health=incomplete')} sx={{ cursor: 'pointer' }}><StatCard label="缺少信息" value={dashboardView.pendingMetadataCount} icon={<WarningAmberRoundedIcon/>} tone="warning.main"/></Box>
              <Box onClick={() => navigate('/media?health=unscraped')} sx={{ cursor: 'pointer' }}><StatCard label="未同步" value={dashboardView.unscrapedCount} icon={<SyncRoundedIcon/>} tone="error.main"/></Box>
            </Box>
            <Typography variant="caption" color="text.secondary">完整规则：{dashboardView.metadataHealth.completeRule.join('、')}</Typography>
          </Stack>
      </SurfaceSection></Box>
      <Box sx={{ gridArea: 'need', height: '100%', '& > .MuiPaper-root': { height: '100%' } }}><SurfaceSection title="需要处理" description="只读检查结果；问题数按类别累加，同一影片可能涉及多个类别。">
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2,minmax(0,1fr))', lg: 'repeat(3,minmax(0,1fr))' }, gap: 1.25 }}>
          <Box onClick={() => navigate('/smart-organization?category=duplicates')} sx={{ cursor: 'pointer' }}><StatCard label="重复影片" value={organizationCount('duplicates')} icon={<ContentCopyRoundedIcon/>} tone="warning.main"/></Box>
          <Box onClick={() => navigate('/tasks?status=attention')} sx={{ cursor: 'pointer' }}><StatCard label="失败任务" value={organizationCount('tasks')} icon={<SyncRoundedIcon/>} tone="error.main"/></Box>
          <Box onClick={() => navigate('/smart-organization?category=orphans')} sx={{ cursor: 'pointer' }}><StatCard label={`孤立资源${orphans?.stale && orphans.status !== 'Never' ? ' · 需更新' : ''}`} value={!orphans || orphans.status === 'Never' ? '待扫描' : orphans.confirmed} icon={<WarningAmberRoundedIcon/>} tone="warning.main"/></Box>
        </Box>
      </SurfaceSection></Box>
      <Box sx={{ gridArea: 'data', height: '100%', '& > .MuiPaper-root': { height: '100%' } }}><SurfaceSection title="数据问题处理" description="与数据问题处理页保持一致，点击卡片可直接查看对应问题。">
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2,minmax(0,1fr))', sm: 'repeat(3,minmax(0,1fr))' }, gap: 1.25 }}>
          <Box onClick={() => navigate('/smart-organization?category=missing-media')} sx={{ cursor: 'pointer' }}><StatCard label="缺失文件" value={organizationCount('missing-media')} icon={<FolderOffRoundedIcon/>} tone="warning.main"/></Box>
          <Box onClick={() => navigate('/smart-organization?category=metadata')} sx={{ cursor: 'pointer' }}><StatCard label="资料不完整" value={organizationCount('metadata')} icon={<DescriptionRoundedIcon/>} tone="warning.main"/></Box>
          <Box onClick={() => navigate('/smart-organization?category=images')} sx={{ cursor: 'pointer' }}><StatCard label="图片异常" value={organizationCount('images')} icon={<BrokenImageRoundedIcon/>} tone="warning.main"/></Box>
        </Box>
      </SurfaceSection></Box>
      </Box>
      <SurfaceSection title="可能喜欢" description="基于评分、播放记录和影片资料的本地智能推荐" action={<Stack direction="row" spacing={1}>
        <Button size="small" variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={recommendationsLoading} onClick={() => void swapRecommendations()}>{recommendationsLoading ? '加载中…' : '换一批'}</Button>
        <Button size="small" onClick={() => navigate('/media')}>浏览影片墙</Button>
      </Stack>}>
        {recommendationWall}
      </SurfaceSection>
    </Stack>}
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </Box>
}

function isDashboardPending(value: DashboardSummary | DashboardPending): value is DashboardPending {
  return 'status' in value && value.status === 'pending'
}
