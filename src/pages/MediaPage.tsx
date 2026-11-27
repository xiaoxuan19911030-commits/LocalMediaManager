import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import StarRoundedIcon from '@mui/icons-material/StarRounded'
import { Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, LinearProgress, MenuItem, Paper, Rating, Snackbar, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { appConfirm } from '@/components/AppConfirmDialog'
import { MovieWall, type MovieWallDefaults } from '@/components/workspace/MovieWall'
import { MovieWallContextOverlay, useMovieWallBatchControls } from '@/components/workspace/MovieWallBatchControls'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge, invalidateBridgeCache, isUserStateOrPlaybackPath, LMM_DATA_CHANGED_EVENT } from '@/services/bridge'
import { clearCoverCropCache } from '@/services/coverCropBatch'
import { serialPoll } from '@/services/serialPoll'
import { isMetadataHealthFilter, metadataHealthFilters } from '@/features/metadataHealth'
import type { FilteredMovieSyncResult, MovieGroup, SyncBatchProgress, TagCategory } from '@/types/media'

const numericParam = (params: URLSearchParams, name: string) => {
  const value = Number(params.get(name) || 0)
  return Number.isFinite(value) && value > 0 ? value : undefined
}

export default function MediaPage() {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const category = useMemo(() => {
    const actorId = numericParam(params, 'actorId')
    const directorId = numericParam(params, 'directorId')
    const movieTagId = numericParam(params, 'movieTagId')
    const customTagId = numericParam(params, 'customTagId')
    const genreId = numericParam(params, 'genreId')
    const seriesId = numericParam(params, 'seriesId')
    const studioId = numericParam(params, 'studioId')
    const libraryId = numericParam(params, 'libraryId')
    const recentDays = numericParam(params, 'recentDays')
    const health = params.get('health')
    const healthFilter = isMetadataHealthFilter(health) ? health : undefined
    const label = actorId ? `演员：${params.get('actorName') || actorId}` :
      directorId ? `导演：${params.get('directorName') || directorId}` :
      movieTagId ? `影片标签：${params.get('movieTagName') || movieTagId}` :
      customTagId ? `自定义标签：${params.get('customTagName') || customTagId}` :
      genreId ? `标签：${params.get('genreName') || genreId}` :
      seriesId ? `系列：${params.get('seriesName') || seriesId}` :
      studioId ? `厂商：${params.get('studioName') || studioId}` :
      libraryId ? `媒体库：${params.get('libraryName') || libraryId}` :
      recentDays ? `最近 ${recentDays} 天新增` : ''
    return { defaults: { actorId, directorId, movieTagId, customTagId, genreId, seriesId, studioId, libraryId, recentDays, metadataStatus: healthFilter, fileStatus: healthFilter === 'missing-media' ? 'missing' : undefined } satisfies MovieWallDefaults, label: healthFilter ? metadataHealthFilters[healthFilter] : label }
  }, [params])
  const [notice, setNotice] = useState('')
  const [syncLaunchSummary, setSyncLaunchSummary] = useState<{ previewCount: number; result: FilteredMovieSyncResult }>()
  const [reloadSignal, setReloadSignal] = useState(0)
  const [syncTaskIds, setSyncTaskIds] = useState<number[]>([])
  const [syncProgress, setSyncProgress] = useState<SyncBatchProgress>()
  const [cancelSyncBusy, setCancelSyncBusy] = useState(false)
  const [batchRatingDialog, setBatchRatingDialog] = useState(false)
  const [batchRatingValue, setBatchRatingValue] = useState<number | null>(5)
  const [batchTagDialog, setBatchTagDialog] = useState(false)
  const [batchTagGroups, setBatchTagGroups] = useState<TagCategory[]>([])
  const [batchAddTagIds, setBatchAddTagIds] = useState<number[]>([])
  const [batchRemoveTagIds, setBatchRemoveTagIds] = useState<number[]>([])
  const [batchBusy, setBatchBusy] = useState(false)
  const [groupDialog, setGroupDialog] = useState<{ group?: MovieGroup; busy: boolean }>()
  const refresh = useCallback(() => {
    invalidateBridgeCache('/api/search/advanced')
    invalidateBridgeCache('/api/libraries/')
    setReloadSignal((value) => value + 1)
  }, [])
  useEffect(() => {
    const onDataChanged = (event: Event) => {
      const path = (event as CustomEvent<{ path?: string }>).detail?.path ?? ''
      if (isUserStateOrPlaybackPath(path)) return
      refresh()
    }
    window.addEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    return () => window.removeEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
  }, [refresh])
  const trackSyncTasks = (taskIds?: number[]) => {
    if (taskIds?.length) setSyncTaskIds((current) => Array.from(new Set([...current, ...taskIds])))
  }
  const controls = useMovieWallBatchControls({
    onNotice: setNotice,
    enableEditEscape: true,
    hasBlockingModal: batchRatingDialog || batchTagDialog || Boolean(groupDialog) || Boolean(syncLaunchSummary),
    onSyncTasksCreated: trackSyncTasks,
    onFilteredSyncLaunched: (previewCount, result) => setSyncLaunchSummary({ previewCount, result }),
    confirmFilteredSyncMessage: (count) => `当前筛选匹配 ${count} 部影片。已有任务将复用，不符合入队条件的影片会列明原因。继续提交？`,
  })
  const { selected, setSelected, setEditMode } = controls
  useEffect(() => {
    if (!syncTaskIds.length) {
      setSyncProgress(undefined)
      return
    }
    const controller = new AbortController()
    let lastSucceeded = 0
    const poll = async () => {
      let total = 0, active = 0, succeeded = 0, failed = 0
      for (let offset = 0; offset < syncTaskIds.length; offset += 5000) {
        const progress = await bridge.syncBatchProgress(syncTaskIds.slice(offset, offset + 5000), controller.signal)
        total += progress.total
        active += progress.active
        succeeded += progress.succeeded
        failed += progress.failed
      }
      if (controller.signal.aborted) return
      setSyncProgress({ total: total || syncTaskIds.length, active, succeeded, failed })
      if (succeeded > lastSucceeded) {
        clearCoverCropCache()
        refresh()
      }
      lastSucceeded = succeeded
      if (active === 0) {
        const finishedIds = new Set(syncTaskIds)
        setSyncTaskIds((current) => current.filter((id) => !finishedIds.has(id)))
        setSyncProgress(undefined)
        setNotice(`同步任务结束：成功 ${succeeded} 项，失败 ${failed} 项。影片墙已刷新。`)
        clearCoverCropCache()
        refresh()
      }
    }
    void poll().catch(() => undefined)
    const stop = serialPoll(poll, 4000)
    return () => { controller.abort(); stop() }
  }, [syncTaskIds])
  const cancelTrackedSync = async () => {
    if (!syncTaskIds.length || cancelSyncBusy) return
    setCancelSyncBusy(true)
    try {
      const result = await bridge.cancelSyncTasks(syncTaskIds)
      setNotice(result.message)
      setSyncTaskIds([])
      setSyncProgress(undefined)
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setCancelSyncBusy(false)
    }
  }
  const applyBatchRating = async (rating: number | null) => {
    if (!selected.length || batchBusy) return
    setBatchBusy(true)
    try {
      const result = await bridge.setBatchRating(selected, rating ?? undefined, rating === null)
      setNotice(result.message || (rating === null ? `已清除 ${selected.length} 部影片的评分` : `已为 ${selected.length} 部影片评分 ${rating} 星`))
      setBatchRatingDialog(false)
      refresh()
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setBatchBusy(false)
    }
  }
  const openBatchTags = () => {
    setBatchAddTagIds([])
    setBatchRemoveTagIds([])
    setBatchTagDialog(true)
    bridge.tagGroups().then(setBatchTagGroups).catch((reason: Error) => setNotice(reason.message))
  }
  const toggleBatchTag = (tagId: number, mode: 'add' | 'remove') => {
    if (mode === 'add') {
      setBatchAddTagIds((current) => current.includes(tagId) ? current.filter((id) => id !== tagId) : [...current, tagId])
      setBatchRemoveTagIds((current) => current.filter((id) => id !== tagId))
    } else {
      setBatchRemoveTagIds((current) => current.includes(tagId) ? current.filter((id) => id !== tagId) : [...current, tagId])
      setBatchAddTagIds((current) => current.filter((id) => id !== tagId))
    }
  }
  const applyBatchTags = async () => {
    if (!selected.length || (!batchAddTagIds.length && !batchRemoveTagIds.length) || batchBusy) return
    setBatchBusy(true)
    try {
      const result = await bridge.updateBatchTags(selected, batchAddTagIds, batchRemoveTagIds)
      setNotice(result.message || `已更新 ${selected.length} 部影片的标签`)
      setBatchTagDialog(false)
      refresh()
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setBatchBusy(false)
    }
  }
  const createMovieGroup = async () => {
    if (selected.length < 2 || !(await appConfirm({ title: '创建影片聚合组', message: `将 ${selected.length} 部影片创建为聚合组？原影片和实体文件都会保留。`, confirmText: '创建聚合组' }))) return
    try {
      const result = await bridge.createMovieGroup(selected, selected[0])
      setNotice(result.message); setSelected([]); setEditMode(false); refresh()
    } catch (reason) { setNotice((reason as Error).message) }
  }
  const openMovieGroup = async () => {
    const movieId = selected[0]
    if (!movieId) return
    try {
      const groups = await bridge.movieGroups(movieId)
      if (!groups.length) { setNotice('所选影片尚未加入聚合组。'); return }
      setGroupDialog({ group: groups[0], busy: false })
    } catch (reason) { setNotice((reason as Error).message) }
  }
  const appendMovieGroup = async () => {
    if (selected.length < 2 || !(await appConfirm({ title: '追加到已有聚合组', message: '将所选影片追加到已有聚合组？原影片和实体文件都会保留。', confirmText: '确认追加' }))) return
    try {
      const groups = await bridge.movieGroups(selected[0])
      if (!groups.length) { setNotice('所选第一部影片尚未加入聚合组，请先创建聚合。'); return }
      const result = await bridge.addMovieGroupMembers(groups[0].id, selected.slice(1), groups[0].canonicalMovieId)
      setNotice(result.message); setSelected([]); setEditMode(false); refresh()
    } catch (reason) { setNotice((reason as Error).message) }
  }
  const removeGroupMember = async (group: MovieGroup, movieId: number) => {
    if (!(await appConfirm({ title: '移出聚合组', message: '解除后不会删除影片或实体文件，确定继续吗？', confirmText: '确认解除', tone: 'warning' }))) return
    setGroupDialog({ group, busy: true })
    try {
      const result = await bridge.removeMovieGroupMember(group.id, movieId)
      setNotice(result.message)
      const groups = await bridge.movieGroups(group.canonicalMovieId)
      setGroupDialog(groups[0] ? { group: groups[0], busy: false } : undefined); refresh()
    } catch (reason) { setNotice((reason as Error).message); setGroupDialog({ group, busy: false }) }
  }

  return <>
    {syncTaskIds.length > 0 && <Paper variant="outlined" sx={{ position: 'sticky', top: 0, zIndex: 10, mb: 1.25, px: 1.5, py: 1, borderRadius: 2, borderColor: 'primary.main', bgcolor: 'background.paper' }}>
      <Stack spacing={.75}>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
          <Typography variant="body2" sx={{ fontWeight: 750 }}>
            同步进行中：已完成 {(syncProgress?.succeeded ?? 0) + (syncProgress?.failed ?? 0)} / {syncProgress?.total ?? syncTaskIds.length}（成功 {syncProgress?.succeeded ?? 0}，失败 {syncProgress?.failed ?? 0}，剩余 {syncProgress?.active ?? syncTaskIds.length}）
          </Typography>
          <Stack direction="row" spacing={1}>
            <Button size="small" variant="outlined" onClick={() => navigate('/tasks')}>查看任务中心</Button>
            <Button size="small" color="warning" variant="outlined" disabled={cancelSyncBusy} onClick={() => void cancelTrackedSync()}>{cancelSyncBusy ? '取消中…' : '取消同步'}</Button>
          </Stack>
        </Stack>
        <LinearProgress variant={syncProgress && syncProgress.total > 0 ? 'determinate' : 'indeterminate'} value={syncProgress && syncProgress.total > 0 ? Math.min(100, Math.round(((syncProgress.succeeded + syncProgress.failed) / syncProgress.total) * 100)) : 0} sx={{ borderRadius: 999 }}/>
      </Stack>
    </Paper>}
    <MovieWall key={JSON.stringify(category.defaults)} title="影片墙" description={(total) => `共 ${total} 部影片`} stateKey={Object.values(category.defaults).some((value) => value !== undefined) ? `lmm.movieWall.media:${JSON.stringify(category.defaults)}` : 'lmm.movieWall.media'} defaults={category.defaults} defaultLabel={category.label && !category.defaults.metadataStatus ? <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}><StatusBadge tone="info" label={category.label}/><Button size="small" variant="text" onClick={() => navigate('/media')} sx={{ minHeight: 22, py: 0, px: 0.75, fontSize: '0.72rem', minWidth: 0 }}>查看全部</Button></Stack> : undefined}
      selectable={controls.editMode} selectedIds={selected} onSelect={controls.handleSelectMovie} onContextMenu={controls.openContextMenu}
      onOpenItem={controls.handleOpenMovie} reloadSignal={reloadSignal}
      primaryActions={(context) => controls.buildPrimaryActions(context, [
        { key: 'batch-rating', label: '批量评分', icon: <StarRoundedIcon/>, variant: 'outlined' as const, onClick: () => { setBatchRatingValue(5); setBatchRatingDialog(true) } },
        { key: 'batch-tags', label: '批量标签', icon: <LocalOfferRoundedIcon/>, variant: 'outlined' as const, onClick: openBatchTags },
      ])}
      emptyTitle="暂无影片" emptyDescription="当前媒体库还没有可展示的影片。"/>
    <MovieWallContextOverlay controls={controls} showSingleRename
      extraBatchMenuAfterSync={[
        <MenuItem key="batch-rating" onClick={() => { controls.closeContextMenu(); setBatchRatingValue(5); setBatchRatingDialog(true) }}>批量评分</MenuItem>,
        <MenuItem key="batch-tags" onClick={() => { controls.closeContextMenu(); openBatchTags() }}>批量编辑标签</MenuItem>,
      ]}
      extraBatchMenuAfterRename={[
        <MenuItem key="group-create" onClick={() => { controls.closeContextMenu(); void createMovieGroup() }} disabled={selected.length < 2}>创建影片聚合</MenuItem>,
        <MenuItem key="group-append" onClick={() => { controls.closeContextMenu(); void appendMovieGroup() }} disabled={selected.length < 2}>追加到已有聚合</MenuItem>,
        <MenuItem key="group-view" onClick={() => { controls.closeContextMenu(); void openMovieGroup() }} disabled={selected.length !== 1}>查看聚合成员</MenuItem>,
      ]}/>
    <Dialog open={batchRatingDialog} onClose={() => !batchBusy && setBatchRatingDialog(false)} fullWidth maxWidth="xs">
      <DialogTitle>批量评分（{selected.length} 部影片）</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5} sx={{ alignItems: 'center', py: 1 }}>
          <Typography variant="body2" color="text.secondary">评分即收藏：1–5 星会同步标记为已收藏，清除评分会取消收藏。</Typography>
          <Rating size="large" value={batchRatingValue} onChange={(_, value) => setBatchRatingValue(value)}/>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button color="warning" disabled={batchBusy} onClick={() => void applyBatchRating(null)}>清除评分</Button>
        <Button disabled={batchBusy} onClick={() => setBatchRatingDialog(false)}>取消</Button>
        <Button variant="contained" disabled={batchBusy || !batchRatingValue} onClick={() => void applyBatchRating(batchRatingValue)}>应用评分</Button>
      </DialogActions>
    </Dialog>
    <Dialog open={batchTagDialog} onClose={() => !batchBusy && setBatchTagDialog(false)} fullWidth maxWidth="sm">
      <DialogTitle>批量编辑标签（{selected.length} 部影片）</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          <Typography variant="body2" color="text.secondary">点击“+”为所选影片添加标签，点击“−”从所选影片移除标签。</Typography>
          {batchTagGroups.map((group) => <Box key={group.id}>
            <Typography variant="subtitle2" sx={{ fontWeight: 800, mb: .75 }}>{group.name}</Typography>
            <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
              {group.tags.filter(tag => !tag.isRating).map((tag) => {
                const isAdd = batchAddTagIds.includes(tag.id)
                const isRemove = batchRemoveTagIds.includes(tag.id)
                return <Stack key={tag.id} direction="row" spacing={0} sx={{ border: 1, borderColor: isAdd ? 'primary.main' : isRemove ? 'error.main' : 'divider', borderRadius: 999, overflow: 'hidden' }}>
                  <Button size="small" variant={isAdd ? 'contained' : 'text'} color={isAdd ? 'primary' : 'inherit'} onClick={() => toggleBatchTag(tag.id, 'add')} sx={{ minWidth: 0, px: 1.1, py: .25, borderRadius: 0, textTransform: 'none' }}>+ {tag.name}</Button>
                  <Button size="small" variant={isRemove ? 'contained' : 'text'} color={isRemove ? 'error' : 'inherit'} onClick={() => toggleBatchTag(tag.id, 'remove')} aria-label={`移除 ${tag.name}`} sx={{ minWidth: 28, px: .6, py: .25, borderRadius: 0, borderLeft: 1, borderColor: 'divider' }}>−</Button>
                </Stack>
              })}
            </Stack>
          </Box>)}
          {!batchTagGroups.length && <Typography variant="body2" color="text.disabled">暂无自定义标签</Typography>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button disabled={batchBusy} onClick={() => setBatchTagDialog(false)}>取消</Button>
        <Button variant="contained" disabled={batchBusy || (!batchAddTagIds.length && !batchRemoveTagIds.length)} onClick={() => void applyBatchTags()}>应用变更（+{batchAddTagIds.length} / −{batchRemoveTagIds.length}）</Button>
      </DialogActions>
    </Dialog>
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
    <Dialog open={Boolean(syncLaunchSummary)} onClose={() => setSyncLaunchSummary(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>本次筛选同步提交结果</DialogTitle>
      <DialogContent dividers>
        {syncLaunchSummary && <Stack spacing={1}>
          <Typography>提交时匹配 {syncLaunchSummary.result.count + (syncLaunchSummary.result.reused ?? 0) + (syncLaunchSummary.result.skipped ?? 0) + (syncLaunchSummary.result.failed ?? 0)} 部影片；新建 {syncLaunchSummary.result.count} 项，复用已有任务 {syncLaunchSummary.result.reused ?? 0} 项，跳过 {syncLaunchSummary.result.skipped ?? 0} 项，未创建 {syncLaunchSummary.result.failed ?? 0} 项。</Typography>
          {syncLaunchSummary.previewCount !== syncLaunchSummary.result.count + (syncLaunchSummary.result.reused ?? 0) + (syncLaunchSummary.result.skipped ?? 0) + (syncLaunchSummary.result.failed ?? 0)
            && <Typography color="warning.main">确认前预览为 {syncLaunchSummary.previewCount} 部；提交时筛选数据已变化，请以提交结果为准。</Typography>}
          <Typography variant="body2" color="text.secondary">任务中心顶部统计的是全部可见历史任务，不代表本批新建数。任务完成后才会更新影片资料状态。</Typography>
          {(syncLaunchSummary.result.issues ?? []).slice(0, 10).map(issue => <Typography key={issue.movieId} variant="body2">影片 {issue.movieId}：{issue.reason}</Typography>)}
          {(syncLaunchSummary.result.issues?.length ?? 0) > 10 && <Typography variant="body2" color="text.secondary">其余 {syncLaunchSummary.result.issues!.length - 10} 项原因已计入上方汇总。</Typography>}
        </Stack>}
      </DialogContent>
      <DialogActions><Button onClick={() => setSyncLaunchSummary(undefined)}>关闭</Button><Button onClick={() => { setSyncLaunchSummary(undefined); navigate('/tasks') }}>查看任务中心</Button></DialogActions>
    </Dialog>
    <Dialog open={Boolean(groupDialog)} onClose={() => !groupDialog?.busy && setGroupDialog(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>影片聚合成员</DialogTitle>
      <DialogContent dividers>
        <Typography variant="body2" color="text.secondary" sx={{ mb: 1 }}>解除聚合只移除关系，不删除影片数据或实体文件。</Typography>
        <Stack spacing={.75}>{groupDialog?.group?.members.map(member => <Stack key={member.movieId} direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}><Typography>{member.code || `影片 ${member.movieId}`} {member.title ? `· ${member.title}` : ''}</Typography><Button size="small" color="warning" disabled={groupDialog.busy} onClick={() => groupDialog.group && void removeGroupMember(groupDialog.group, member.movieId)}>解除</Button></Stack>)}</Stack>
      </DialogContent>
      <DialogActions><Button onClick={() => setGroupDialog(undefined)} disabled={groupDialog?.busy}>关闭</Button></DialogActions>
    </Dialog>
  </>
}
