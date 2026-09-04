import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import BuildRoundedIcon from '@mui/icons-material/BuildRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DriveFileMoveRoundedIcon from '@mui/icons-material/DriveFileMoveRounded'
import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import HistoryRoundedIcon from '@mui/icons-material/HistoryRounded'
import ImageRoundedIcon from '@mui/icons-material/ImageRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import PlayCircleRoundedIcon from '@mui/icons-material/PlayCircleRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import SettingsRoundedIcon from '@mui/icons-material/SettingsRounded'
import ShuffleRoundedIcon from '@mui/icons-material/ShuffleRounded'
import StorageRoundedIcon from '@mui/icons-material/StorageRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import TaskAltRoundedIcon from '@mui/icons-material/TaskAltRounded'
import WarningAmberRoundedIcon from '@mui/icons-material/WarningAmberRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Chip, CircularProgress, Divider, IconButton, Paper, Snackbar, Stack, Tooltip, Typography } from '@mui/material'
import type { ReactNode } from 'react'
import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { MediaCard, MediaCardGrid } from '@/components/MediaCard'
import { EmptyState, HealthMeter, StatCard, SurfaceSection } from '@/components/ProductComponents'
import { WorkspaceLoading } from '@/components/workspace/Workspace'
import { bridge, LMM_DATA_CHANGED_EVENT } from '@/services/bridge'
import { playMovie } from '@/services/desktopPlayback'
import type { DashboardActivity, DashboardEntity, DashboardLibrary, DashboardSummary, MediaItem } from '@/types/media'

function formatBytes(value: number) {
  if (!value) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  const index = Math.min(units.length - 1, Math.floor(Math.log(value) / Math.log(1024)))
  return `${(value / 1024 ** index).toFixed(index ? 1 : 0)} ${units[index]}`
}

function formatDate(value?: string) {
  if (!value) return '暂无记录'
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? value : date.toLocaleDateString()
}

function formatDateTime(value?: string) {
  if (!value) return '暂无记录'
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString()
}

function percentage(value: number, total: number) {
  return total > 0 ? value * 100 / total : 100
}

function meterTone(value: number): 'primary' | 'success' | 'warning' | 'error' {
  if (value >= 90) return 'success'
  if (value >= 70) return 'warning'
  return 'error'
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
    recentImports: input.recentImports ?? [],
    recentPlays: input.recentPlays ?? [],
  }
}

function ActionButton({ icon, label, onClick }: { icon: ReactNode; label: string; onClick: () => void }) {
  return <Button variant="outlined" color="inherit" startIcon={icon} onClick={onClick} sx={{ justifyContent: 'flex-start', minHeight: 42, borderColor: 'divider' }}>{label}</Button>
}

function ActivityList({ items, openMovie }: { items: DashboardActivity[]; openMovie: (id?: number) => void }) {
  if (!items.length) return <EmptyState title="暂无动态" description="导入、任务和评分记录出现后会显示在这里。"/>
  return <Stack divider={<Divider flexItem/>}>
    {items.slice(0, 10).map((item, index) => <Box key={`${item.type}-${item.movieId ?? 'none'}-${item.createdAt ?? index}`} onClick={() => openMovie(item.movieId)} sx={{ py: 1.1, cursor: item.movieId ? 'pointer' : 'default' }}>
      <Typography sx={{ fontWeight: 750 }}>{item.title}</Typography>
      <Typography variant="body2" color="text.secondary" noWrap>{item.detail}</Typography>
      <Typography variant="caption" color="text.disabled">{formatDate(item.createdAt)}</Typography>
    </Box>)}
  </Stack>
}

function LibraryList({ items }: { items: DashboardLibrary[] }) {
  if (!items.length) return <EmptyState title="暂无媒体库" description="添加媒体库后会在这里显示容量和影片数量。"/>
  return <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2,minmax(0,1fr))' }, gap: 1.25 }}>
    {items.map((item) => <Paper key={item.id} variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
      <Typography sx={{ fontWeight: 800 }} noWrap>{item.name}</Typography>
      <Typography variant="body2" color="text.secondary">{item.movieCount.toLocaleString()} 部影片 · {formatBytes(item.fileBytes)}</Typography>
      <Typography variant="caption" color="text.disabled">最近更新 {formatDate(item.lastUpdatedAt)}</Typography>
    </Paper>)}
  </Box>
}

function EntityList({ title, items, onSelect }: { title: string; items: DashboardEntity[]; onSelect: (name: string) => void }) {
  return <Box>
    <Typography variant="subtitle2" sx={{ fontWeight: 850, mb: 1 }}>{title}</Typography>
    {items.length ? <Stack direction="row" useFlexGap spacing={1} sx={{ flexWrap: 'wrap' }}>
      {items.slice(0, 8).map((item) => <Chip key={item.id} clickable label={`${item.name} · ${item.movieCount}`} onClick={() => onSelect(item.name)} />)}
    </Stack> : <Typography variant="body2" color="text.secondary">暂无数据</Typography>}
  </Box>
}

export default function HomePage() {
  const [dashboard, setDashboard] = useState<DashboardSummary>()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [refreshing, setRefreshing] = useState(false)
  const navigate = useNavigate()

  const load = useCallback(async (showLoading = false, forceRefresh = false) => {
    if (showLoading) setDashboard(undefined)
    setRefreshing(true)
    setError('')
    const retryDelays = [0, 500, 1000, 2000, 4000]
    let failure: unknown
    for (const delay of retryDelays) {
      if (delay) await new Promise(resolve => window.setTimeout(resolve, delay))
      try {
        const value = await bridge.dashboard(forceRefresh)
        setDashboard(value)
        setError('')
        setRefreshing(false)
        return
      } catch (reason) {
        failure = reason
      }
    }
    setRefreshing(false)
    setError(failure instanceof Error ? failure.message : String(failure))
  }, [])

  useEffect(() => {
    void load(true, true)
    const refreshWhenVisible = () => { if (document.visibilityState === 'visible') void load() }
    const refreshAfterChange = () => { if (document.visibilityState === 'visible') void load(false, true) }
    const visibility = () => { if (document.visibilityState === 'visible') void load() }
    window.addEventListener('focus', refreshWhenVisible)
    window.addEventListener(LMM_DATA_CHANGED_EVENT, refreshAfterChange)
    document.addEventListener('visibilitychange', visibility)
    const poll = window.setInterval(refreshWhenVisible, 30_000)
    return () => {
      window.removeEventListener('focus', refreshWhenVisible)
      window.removeEventListener(LMM_DATA_CHANGED_EVENT, refreshAfterChange)
      document.removeEventListener('visibilitychange', visibility)
      window.clearInterval(poll)
    }
  }, [load])

  const play = (item: MediaItem) => playMovie(item.dataId).then(() => setNotice(`正在打开：${item.code}`)).catch((reason: Error) => setNotice(reason.message))
  const openMovie = (id?: number) => { if (id) navigate(`/movies/${id}`) }
  const searchEntity = (name: string) => navigate(`/search?q=${encodeURIComponent(name)}`)
  const openRandom = () => {
    const pool = [...(dashboardView?.recentImports ?? []), ...(dashboardView?.recentPlays ?? [])]
    const item = pool[Math.floor(Math.random() * pool.length)]
    item ? navigate(`/movies/${item.dataId}`) : navigate('/media')
  }
  const wall = (items: MediaItem[]) => items.length
    ? <MediaCardGrid>{items.map((item) => <MediaCard key={item.dataId} item={item} onPlay={play} onOpen={() => navigate(`/movies/${item.dataId}`)}/>)}</MediaCardGrid>
    : <EmptyState title="暂无影片" description="有可展示的影片后会自动出现在这里。"/>

  const dashboardView = dashboard ? normalizeDashboard(dashboard) : undefined

  return <Box>
    {error && <Alert severity="error">Dashboard 读取失败：{error}</Alert>}
    {!dashboardView && !error ? <WorkspaceLoading/> : dashboardView && <Stack spacing={2.5}>
      <Paper variant="outlined" sx={{ p: { xs: 2, md: 2.75 }, borderRadius: 3 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between' }}>
          <Box>
            <Typography variant="overline" color="primary.main" sx={{ fontWeight: 850 }}>Dashboard</Typography>
            <Typography variant="h4" sx={{ fontWeight: 900 }}>媒体库总览</Typography>
            <Typography color="text.secondary" sx={{ mt: .75 }}>从一个入口查看影片、元数据、任务、维护和最近活动。</Typography>
          </Box>
          <Stack direction="row" useFlexGap spacing={1} sx={{ flexWrap: 'wrap' }}>
            <Stack direction="row" spacing={.5} sx={{ alignItems: 'center' }}>
              <Typography variant="caption" color="text.secondary">最后统计 {formatDateTime(dashboardView.metadataHealth.analyzedAt)}</Typography>
              <Tooltip title="刷新统计"><span><IconButton size="small" aria-label="刷新统计" disabled={refreshing} onClick={() => void load(false, true)}>{refreshing ? <CircularProgress size={18}/> : <RefreshRoundedIcon/>}</IconButton></span></Tooltip>
            </Stack>
            <Button variant="contained" startIcon={<MovieRoundedIcon/>} onClick={() => navigate('/media')}>影片墙</Button>
            <Button variant="outlined" startIcon={<SearchRoundedIcon/>} onClick={() => navigate('/search')}>搜索</Button>
            <Button variant="outlined" startIcon={<ShuffleRoundedIcon/>} onClick={openRandom}>随机</Button>
          </Stack>
        </Stack>
      </Paper>

      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2,minmax(0,1fr))', md: 'repeat(4,minmax(0,1fr))', xl: 'repeat(8,minmax(0,1fr))' }, gap: 1.25 }}>
        <Box onClick={() => navigate('/media')} sx={{ cursor: 'pointer' }}><StatCard label="全部影片" value={dashboardView.movieCount} icon={<MovieRoundedIcon/>}/></Box>
        <StatCard label="Standard" value={dashboardView.standardMovieCount} icon={<TaskAltRoundedIcon/>} tone="success.main"/>
        <StatCard label="Local" value={dashboardView.localMovieCount} icon={<FolderRoundedIcon/>}/>
        <StatCard label="未分配" value={dashboardView.unassignedMovieCount} icon={<WarningAmberRoundedIcon/>} tone="warning.main"/>
        <Box onClick={() => navigate('/favorites')} sx={{ cursor: 'pointer' }}><StatCard label="收藏" value={dashboardView.favoriteCount} icon={<FavoriteRoundedIcon/>} tone="error.main"/></Box>
        <Box onClick={() => navigate('/history')} sx={{ cursor: 'pointer' }}><StatCard label="播放过" value={dashboardView.playedCount} icon={<PlayCircleRoundedIcon/>} tone="success.main"/></Box>
        <Box onClick={() => navigate('/tasks')} sx={{ cursor: 'pointer' }}><StatCard label="活动任务" value={dashboardView.activeTaskCount} icon={<SyncRoundedIcon/>} tone="warning.main"/></Box>
        <Box onClick={() => navigate('/libraries')} sx={{ cursor: 'pointer' }}><StatCard label="媒体库" value={dashboardView.libraryCount} icon={<StorageRoundedIcon/>}/></Box>
      </Box>

      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: 'minmax(0,1.35fr) minmax(320px,.65fr)' }, gap: 2 }}>
        <SurfaceSection title="元数据健康中心" description={`覆盖率分母：Standard ${dashboardView.standardMovieCount} 部`}>
          <Stack spacing={2}>
            <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2,minmax(0,1fr))', xl: 'repeat(5,minmax(0,1fr))' }, gap: 1 }}>
              <Box onClick={() => navigate('/media')} sx={{ cursor: 'pointer' }}><StatCard label="完整影片" value={`${dashboardView.metadataHealth.completeMovies} / ${dashboardView.standardMovieCount}`} icon={<TaskAltRoundedIcon/>} tone="success.main"/></Box>
              <Box onClick={() => navigate('/metadata-completion')} sx={{ cursor: 'pointer' }}><StatCard label="待补全" value={evidenceValue(dashboardView.metadataCompletion.pendingCompletion)} icon={<SyncRoundedIcon/>} tone="warning.main"/></Box>
              <Box onClick={() => navigate('/metadata-completion')} sx={{ cursor: 'pointer' }}><StatCard label="Provider 全失败" value={evidenceValue(dashboardView.metadataCompletion.providerAllFailed)} icon={<BrokenImageRoundedIcon/>} tone="error.main"/></Box>
              <Box onClick={() => navigate('/data-center?tab=issues')} sx={{ cursor: 'pointer' }}><StatCard label="番号异常" value={evidenceValue(dashboardView.metadataCompletion.numberAnomalies)} icon={<WarningAmberRoundedIcon/>} tone="warning.main"/></Box>
              <Box onClick={() => navigate('/metadata-repair')} sx={{ cursor: 'pointer' }}><StatCard label="可离线修复" value={evidenceValue(dashboardView.metadataCompletion.offlineRepairable)} icon={<BuildRoundedIcon/>}/></Box>
            </Box>
            <Typography variant="caption" color="text.secondary">
              补全证据：{dashboardView.metadataCompletion.evidenceAt ? formatDateTime(dashboardView.metadataCompletion.evidenceAt) : '尚未生成生产 Dry Run'}
              {dashboardView.metadataCompletion.eligiblePool != null && ` · 合格池 ${dashboardView.metadataCompletion.eligiblePool} · 当前批次 ${dashboardView.metadataCompletion.selectedBatch ?? 0}`}
            </Typography>
            <HealthMeter label="完整影片" value={dashboardView.metadataHealth.completeRate} detail={`${dashboardView.metadataHealth.completeMovies} / ${dashboardView.standardMovieCount}`} tone={meterTone(dashboardView.metadataHealth.completeRate)}/>
            <HealthMeter label="演员" value={percentage(dashboardView.metadataHealth.coverage.actorMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.actorMovies} / ${dashboardView.standardMovieCount}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.actorMovies, dashboardView.standardMovieCount))}/>
            <HealthMeter label="Provider 标签" value={percentage(dashboardView.metadataHealth.coverage.providerTagMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.providerTagMovies} / ${dashboardView.standardMovieCount}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.providerTagMovies, dashboardView.standardMovieCount))}/>
            <HealthMeter label="用户标签" value={percentage(dashboardView.metadataHealth.coverage.userTagMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.userTagMovies} / ${dashboardView.standardMovieCount} · 不参与完整度`} tone="primary"/>
            <HealthMeter label="Poster 实体" value={percentage(dashboardView.metadataHealth.coverage.poster.physicalMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.poster.physicalMovies} / ${dashboardView.standardMovieCount} · 登记 ${dashboardView.metadataHealth.coverage.poster.databaseMovies}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.poster.physicalMovies, dashboardView.standardMovieCount))}/>
            <HealthMeter label="Fanart 实体" value={percentage(dashboardView.metadataHealth.coverage.fanart.physicalMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.fanart.physicalMovies} / ${dashboardView.standardMovieCount} · 登记 ${dashboardView.metadataHealth.coverage.fanart.databaseMovies}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.fanart.physicalMovies, dashboardView.standardMovieCount))}/>
            <HealthMeter label="Preview 实体" value={percentage(dashboardView.metadataHealth.coverage.preview.physicalMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.preview.physicalMovies} / ${dashboardView.standardMovieCount} · 登记 ${dashboardView.metadataHealth.coverage.preview.databaseMovies}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.preview.physicalMovies, dashboardView.standardMovieCount))}/>
            <HealthMeter label="Screenshot 实体" value={percentage(dashboardView.metadataHealth.coverage.screenshot.physicalMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.screenshot.physicalMovies} / ${dashboardView.standardMovieCount} · 登记 ${dashboardView.metadataHealth.coverage.screenshot.databaseMovies}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.screenshot.physicalMovies, dashboardView.standardMovieCount))}/>
            <HealthMeter label="NFO 实体" value={percentage(dashboardView.metadataHealth.coverage.nfo.physicalMovies, dashboardView.standardMovieCount)} detail={`${dashboardView.metadataHealth.coverage.nfo.physicalMovies} / ${dashboardView.standardMovieCount} · 状态 ${dashboardView.metadataHealth.coverage.nfo.databaseMovies}`} tone={meterTone(percentage(dashboardView.metadataHealth.coverage.nfo.physicalMovies, dashboardView.standardMovieCount))}/>
            <Typography variant="caption" color="text.secondary">完整规则：{dashboardView.metadataHealth.completeRule.join('、')}</Typography>
          </Stack>
        </SurfaceSection>
        <SurfaceSection title="快捷入口" description="继续常用工作">
          <Box sx={{ display: 'grid', gap: 1 }}>
            <ActionButton icon={<FolderRoundedIcon/>} label="扫描与管理媒体库" onClick={() => navigate('/libraries')}/>
            <ActionButton icon={<SyncRoundedIcon/>} label="同步与任务中心" onClick={() => navigate('/tasks')}/>
            <ActionButton icon={<BuildRoundedIcon/>} label="数据中心" onClick={() => navigate('/data-center')}/>
            <ActionButton icon={<DriveFileMoveRoundedIcon/>} label="重复影片" onClick={() => navigate('/data-center?tab=duplicates')}/>
            <ActionButton icon={<SettingsRoundedIcon/>} label="设置" onClick={() => navigate('/settings')}/>
          </Box>
        </SurfaceSection>
      </Box>

      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: 'minmax(0,.75fr) minmax(0,1.25fr)' }, gap: 2 }}>
        <SurfaceSection title="维护信号" description="只读聚合，不执行修复操作">
          <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(2,minmax(0,1fr))', gap: 1.25 }}>
            <StatCard label="健康影片" value={dashboardView.maintenance.healthyMovies} icon={<TaskAltRoundedIcon/>} tone="success.main"/>
            <StatCard label="缺失文件" value={dashboardView.missingFileCount} icon={<WarningAmberRoundedIcon/>} tone="error.main"/>
            <StatCard label="重复影片" value={dashboardView.maintenance.duplicateMovies} icon={<ContentCopyRoundedIcon/>} tone="warning.main"/>
            <StatCard label="缺图片" value={dashboardView.maintenance.missingImages} icon={<ImageRoundedIcon/>} tone="warning.main"/>
            <StatCard label="缺 NFO" value={dashboardView.maintenance.missingNfo} icon={<BrokenImageRoundedIcon/>} tone="warning.main"/>
            <StatCard label="记录异常" value={dashboardView.metadataHealth.coverage.resourceInventoryComplete ? dashboardView.maintenance.invalidResourceRecords : '统计中'} icon={<WarningAmberRoundedIcon/>} tone="error.main"/>
            <StatCard label="未登记资源" value={dashboardView.metadataHealth.coverage.resourceInventoryComplete ? dashboardView.maintenance.unregisteredResources : '统计中'} icon={<ImageRoundedIcon/>} tone="warning.main"/>
            <StatCard label="缓存异常" value={dashboardView.maintenance.cacheProblems} icon={<ImageRoundedIcon/>} tone="error.main"/>
          </Box>
        </SurfaceSection>
        <SurfaceSection title="最近活动" description="导入、任务、收藏和评分的时间线">
          <ActivityList items={dashboardView.recentActivity} openMovie={openMovie}/>
        </SurfaceSection>
      </Box>

      <SurfaceSection title="媒体库" description="按关联影片数量排序">
        <LibraryList items={dashboardView.libraries}/>
      </SurfaceSection>

      <SurfaceSection title="热门维度" description="标签、演员、导演、制作方和系列">
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2,minmax(0,1fr))', xl: 'repeat(5,minmax(0,1fr))' }, gap: 2 }}>
          <EntityList title="标签" items={dashboardView.topTags} onSelect={searchEntity}/>
          <EntityList title="演员" items={dashboardView.topActors} onSelect={searchEntity}/>
          <EntityList title="导演" items={dashboardView.topDirectors} onSelect={searchEntity}/>
          <EntityList title="制作方" items={dashboardView.topStudios} onSelect={searchEntity}/>
          <EntityList title="系列" items={dashboardView.topSeries} onSelect={searchEntity}/>
        </Box>
      </SurfaceSection>

      <SurfaceSection title="最近导入" description="新加入媒体库的影片" action={<Button size="small" onClick={() => navigate('/media')}>查看全部</Button>}>
        {wall(dashboardView.recentImports)}
      </SurfaceSection>
      <SurfaceSection title="最近播放" description="继续浏览近期观看内容" action={<Button size="small" startIcon={<HistoryRoundedIcon/>} onClick={() => navigate('/history')}>播放历史</Button>}>
        {wall(dashboardView.recentPlays)}
      </SurfaceSection>
    </Stack>}
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </Box>
}

function evidenceValue(value?: number) { return value == null ? '待生成' : value }
