import EditRoundedIcon from '@mui/icons-material/EditRounded'
import CheckRoundedIcon from '@mui/icons-material/CheckRounded'
import KeyboardArrowRightRoundedIcon from '@mui/icons-material/KeyboardArrowRightRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import StarRoundedIcon from '@mui/icons-material/StarRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import { Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, Divider, LinearProgress, MenuItem, MenuList, Paper, Rating, Snackbar, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState, type MouseEvent } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { SafeDeleteDialog } from '@/components/SafeDeleteDialog'
import { MovieWall, type MovieWallDefaults } from '@/components/workspace/MovieWall'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge, invalidateBridgeCache } from '@/services/bridge'
import { clearCoverCropCache } from '@/services/coverCropBatch'
import { desktopPlatform } from '@/services/desktopPlatform'
import { clientCapabilities } from '@/services/clientPlatform'
import { serialPoll } from '@/services/serialPoll'
import { isMetadataHealthFilter, metadataHealthFilters } from '@/features/metadataHealth'
import type { AdvancedSearchFilters, FilteredMovieSyncResult, MediaItem, MovieGroup, SafeDeletePreviewCommand, SyncBatchProgress, TagCategory } from '@/types/media'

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
    const health = params.get('health')
    const healthFilter = isMetadataHealthFilter(health) ? health : undefined
    const label = actorId ? `演员：${params.get('actorName') || actorId}` :
      directorId ? `导演：${params.get('directorName') || directorId}` :
      movieTagId ? `影片标签：${params.get('movieTagName') || movieTagId}` :
      customTagId ? `自定义标签：${params.get('customTagName') || customTagId}` :
      genreId ? `标签：${params.get('genreName') || genreId}` :
      seriesId ? `系列：${params.get('seriesName') || seriesId}` :
      studioId ? `厂商：${params.get('studioName') || studioId}` :
      libraryId ? `媒体库：${params.get('libraryName') || libraryId}` : ''
    return { defaults: { actorId, directorId, movieTagId, customTagId, genreId, seriesId, studioId, libraryId, metadataStatus: healthFilter === 'missing-media' ? undefined : healthFilter, fileStatus: healthFilter === 'missing-media' ? 'missing' : undefined } satisfies MovieWallDefaults, label: healthFilter ? metadataHealthFilters[healthFilter] : label }
  }, [params])
  const [notice, setNotice] = useState('')
  const [selected, setSelected] = useState<number[]>([])
  const [editMode, setEditMode] = useState(false)
  const [syncAllBusy, setSyncAllBusy] = useState(false)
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
  const [contextMenu, setContextMenu] = useState<{ mouseX: number; mouseY: number; item: MediaItem; cropMode: 'AutoFace' | 'Left' | 'Center' | 'Right' }>()
  const contextMenuRef = useRef<HTMLDivElement>(null)
  const cropSubmenuRef = useRef<HTMLDivElement>(null)
  const [cropSubmenuOpen, setCropSubmenuOpen] = useState(false)
  const [deleteCommand, setDeleteCommand] = useState<SafeDeletePreviewCommand>()
  const [groupDialog, setGroupDialog] = useState<{ group?: MovieGroup; busy: boolean }>()
  const refresh = () => { invalidateBridgeCache('/api/search/advanced'); setReloadSignal((value) => value + 1) }
  const trackSyncTasks = (taskIds?: number[]) => {
    if (taskIds?.length) setSyncTaskIds((current) => Array.from(new Set([...current, ...taskIds])))
  }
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
  const closeContextMenu = () => { setContextMenu(undefined); setCropSubmenuOpen(false) }
  const openContextMenu = useCallback((event: MouseEvent, item: MediaItem) => {
    event.preventDefault()
    setCropSubmenuOpen(false)
    setContextMenu({
      mouseX: Math.max(8, Math.min(event.clientX + 2, window.innerWidth - 180)),
      mouseY: Math.max(8, Math.min(event.clientY - 6, window.innerHeight - 320)),
      item,
      cropMode: 'AutoFace',
    })
    bridge.coverCrop(item.dataId).then(crop => setContextMenu(current => current?.item.dataId === item.dataId ? { ...current, cropMode: crop.mode } : current)).catch(() => undefined)
  }, [])
  useEffect(() => {
    if (!contextMenu) return
    const close = () => closeContextMenu()
    const onPointerDown = (event: PointerEvent) => {
      if (event.button === 2) return
      if (contextMenuRef.current?.contains(event.target as Node) || cropSubmenuRef.current?.contains(event.target as Node)) return
      close()
    }
    const onContextMenu = (event: globalThis.MouseEvent) => {
      if (contextMenuRef.current?.contains(event.target as Node) || cropSubmenuRef.current?.contains(event.target as Node)) event.preventDefault()
      else close()
    }
    const onKeyDown = (event: KeyboardEvent) => { if (event.key === 'Escape') close() }
    window.addEventListener('blur', close)
    window.addEventListener('wheel', close, { passive: true })
    window.addEventListener('pointerdown', onPointerDown, true)
    window.addEventListener('contextmenu', onContextMenu, true)
    window.addEventListener('keydown', onKeyDown)
    return () => {
      window.removeEventListener('blur', close)
      window.removeEventListener('wheel', close)
      window.removeEventListener('pointerdown', onPointerDown, true)
      window.removeEventListener('contextmenu', onContextMenu, true)
      window.removeEventListener('keydown', onKeyDown)
    }
  }, [contextMenu])
  const enterEditMode = () => { setEditMode(true); setSelected([]) }
  const exitEditMode = useCallback(() => { setEditMode(false); setSelected([]); setContextMenu(undefined); setCropSubmenuOpen(false) }, [])
  useEffect(() => {
    if (!editMode) return
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || contextMenu || batchRatingDialog || batchTagDialog || deleteCommand || groupDialog || syncLaunchSummary) return
      if (document.querySelector('.MuiModal-root, .MuiPopover-root')) return
      event.preventDefault()
      exitEditMode()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [batchRatingDialog, batchTagDialog, contextMenu, deleteCommand, editMode, exitEditMode, groupDialog, syncLaunchSummary])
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
  const toggleSelect = (item: MediaItem) => setSelected((current) => current.includes(item.dataId) ? current.filter((id) => id !== item.dataId) : [...current, item.dataId])
  const toggleSelectPage = (items: MediaItem[]) => {
    const pageIds = items.map((item) => item.dataId)
    const allSelected = pageIds.length > 0 && pageIds.every((id) => selected.includes(id))
    setSelected((current) => allSelected ? current.filter((id) => !pageIds.includes(id)) : Array.from(new Set([...current, ...pageIds])))
  }
  const createBatchSync = () => selected.length && bridge.createBatchSync(selected)
    .then((result) => { setNotice(result.message); trackSyncTasks(result.taskIds); setSelected([]) })
    .catch((reason: Error) => setNotice(reason.message))
  const createFilteredSync = async (filters: AdvancedSearchFilters) => {
    if (syncAllBusy) return
    setSyncAllBusy(true)
    try {
      const preview = await bridge.previewFilteredSync(filters)
      if (preview.count === 0) { setNotice('当前筛选结果没有匹配影片。'); return }
      if (!window.confirm(`当前筛选匹配 ${preview.count} 部影片。已有任务将复用，不符合入队条件的影片会列明原因。继续提交？`)) return
      const result = await bridge.createFilteredSync(filters)
      setSyncLaunchSummary({ previewCount: preview.count, result })
      trackSyncTasks(result.taskIds)
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setSyncAllBusy(false)
    }
  }
  const createBatchImageTasks = async (type: string) => {
    if (!selected.length) return
    const ids = [...selected]
    let succeeded = 0
    let failed = 0
    for (let i = 0; i < ids.length; i += 4) {
      const chunk = await Promise.allSettled(ids.slice(i, i + 4).map((id) => bridge.generateMovieImage(id, type, false)))
      for (const item of chunk) {
        if (item.status === 'fulfilled') succeeded += 1
        else failed += 1
      }
    }
    setNotice(`已创建 ${succeeded} 个${type === 'GIF' ? ' GIF' : '截图'}任务${failed ? `（${failed} 个失败）` : ''}，可在任务中心查看进度。`)
    setSelected([])
  }
  const createMovieGroup = async () => {
    if (selected.length < 2 || !window.confirm(`将 ${selected.length} 部影片创建为聚合组？原影片和实体文件都会保留。`)) return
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
    if (selected.length < 2 || !window.confirm('将所选影片追加到已有聚合组？原影片和实体文件都会保留。')) return
    try {
      const groups = await bridge.movieGroups(selected[0])
      if (!groups.length) { setNotice('所选第一部影片尚未加入聚合组，请先创建聚合。'); return }
      const result = await bridge.addMovieGroupMembers(groups[0].id, selected.slice(1), groups[0].canonicalMovieId)
      setNotice(result.message); setSelected([]); setEditMode(false); refresh()
    } catch (reason) { setNotice((reason as Error).message) }
  }
  const removeGroupMember = async (group: MovieGroup, movieId: number) => {
    if (!window.confirm('解除后不会删除影片或实体文件，确定继续吗？')) return
    setGroupDialog({ group, busy: true })
    try {
      const result = await bridge.removeMovieGroupMember(group.id, movieId)
      setNotice(result.message)
      const groups = await bridge.movieGroups(group.canonicalMovieId)
      setGroupDialog(groups[0] ? { group: groups[0], busy: false } : undefined); refresh()
    } catch (reason) { setNotice((reason as Error).message); setGroupDialog({ group, busy: false }) }
  }
  const syncContextMovie = () => {
    const item = contextMenu?.item
    closeContextMenu()
    if (item) bridge.syncMovie(item.dataId).then((result) => { trackSyncTasks([result.taskId]); setNotice(`${result.message} 可在任务中心查看进度。`) }).catch((reason: Error) => setNotice(reason.message))
  }
  const openContextRename = () => {
    const movieIds = editMode && selected.length > 0
      ? selected
      : contextMenu?.item ? [contextMenu.item.dataId] : []
    closeContextMenu()
    if (movieIds.length) navigate('/organizer', { state: { lmmOrganizerRequest: { action: 'rename', movieIds } } })
  }
  const generateContextImage = (type: string) => {
    const item = contextMenu?.item
    closeContextMenu()
    if (item) bridge.generateMovieImage(item.dataId, type).then((result) => setNotice(`${result.message} 可在任务中心查看进度。`)).catch((reason: Error) => setNotice(reason.message))
  }
  const setContextCropMode = (mode: 'AutoFace' | 'Left' | 'Center' | 'Right') => {
    const item = contextMenu?.item
    closeContextMenu()
    if (item) bridge.setCoverCrop(item.dataId, mode).then((crop) => { window.dispatchEvent(new CustomEvent('lmm:cover-crop-updated', { detail: { movieId: item.dataId, crop } })); setNotice('封面裁切已更新') }).catch((reason: Error) => setNotice(reason.message))
  }
  const openContextLocation = () => {
    const item = contextMenu?.item
    closeContextMenu()
    if (!clientCapabilities().canRevealLocalFile) {
      setNotice('远程媒体无法直接打开文件位置。')
      return
    }
    if (item?.path) desktopPlatform.revealFile(item.path).then((message) => setNotice(message)).catch((reason: Error) => setNotice(reason.message))
    else setNotice('没有可定位的影片文件')
  }
  const openSafeDelete = (movieIds: number[]) => {
    closeContextMenu()
    const command = { movieIds, mode: 'permanent', deleteDatabaseInfo: true } satisfies SafeDeletePreviewCommand
    setDeleteCommand(command)
  }
  const closeDeleteDialog = () => setDeleteCommand(undefined)
  const handleDeleteLaunched = (result: { message: string }) => { setNotice(`${result.message} 可在任务中心查看结果。`); closeDeleteDialog(); setSelected([]) }

  const handleSelectMovie = useCallback((item: MediaItem, checked: boolean) => {
    setSelected((current) => checked ? Array.from(new Set([...current, item.dataId])) : current.filter((id) => id !== item.dataId))
  }, [])
  const handleOpenMovie = useCallback((item: MediaItem, openDefault: () => void) => {
    if (editMode) setSelected((current) => current.includes(item.dataId) ? current.filter((id) => id !== item.dataId) : [...current, item.dataId])
    else openDefault()
  }, [editMode])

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
    <MovieWall key={JSON.stringify(category.defaults)} title="影片墙" description={(total) => `共 ${total} 部影片`} stateKey="lmm.movieWall.media" defaults={category.defaults} defaultLabel={category.label && !category.defaults.metadataStatus ? <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}><StatusBadge tone="info" label={category.label}/></Stack> : undefined}
      selectable={editMode} selectedIds={selected} onSelect={handleSelectMovie} onContextMenu={openContextMenu}
      onOpenItem={handleOpenMovie} reloadSignal={reloadSignal}
       primaryActions={(context) => {
         const { items, folderMode } = context
        const pageIds = items.map((item) => item.dataId)
        const allSelected = pageIds.length > 0 && pageIds.every((id) => selected.includes(id))
        return !editMode
          ? [
            ...(!folderMode ? [{ key: 'sync-all', label: syncAllBusy ? '同步中' : '同步当前结果', icon: <SyncRoundedIcon/>, variant: 'outlined' as const, disabled: syncAllBusy, onClick: () => { void createFilteredSync(context.filters) } }] : []),
            { key: 'edit', label: '编辑', icon: <EditRoundedIcon/>, variant: 'outlined', onClick: enterEditMode },
          ]
          : [
            { key: 'selected-count', label: `已选择 ${selected.length} 部`, variant: 'text', color: 'inherit', disabled: true, onClick: () => undefined },
            { key: 'select-page', label: allSelected ? '取消当前页' : '全选当前页', variant: 'outlined', onClick: () => toggleSelectPage(items) },
            ...(selected.length > 0 ? [
              { key: 'batch-sync', label: '批量同步', variant: 'outlined' as const, onClick: () => { void createBatchSync() } },
              { key: 'batch-rating', label: '批量评分', icon: <StarRoundedIcon/>, variant: 'outlined' as const, onClick: () => { setBatchRatingValue(5); setBatchRatingDialog(true) } },
              { key: 'batch-tags', label: '批量标签', icon: <LocalOfferRoundedIcon/>, variant: 'outlined' as const, onClick: openBatchTags },
              { key: 'batch-screenshot', label: '批量截图', variant: 'outlined' as const, onClick: () => { void createBatchImageTasks('Screenshot') } },
              { key: 'batch-rename', label: '批量重命名', variant: 'outlined' as const, onClick: openContextRename },
              { key: 'batch-delete', label: '删除', variant: 'outlined' as const, color: 'error' as const, onClick: () => openSafeDelete(selected) },
            ] : []),
            { key: 'cancel-edit', label: '取消', variant: 'outlined', color: 'inherit', onClick: () => setSelected([]) },
            { key: 'done', label: '完成', variant: 'contained', onClick: exitEditMode },
          ]
      }}
      emptyTitle="暂无影片" emptyDescription="当前媒体库还没有可展示的影片。"/>
    {contextMenu && <Paper ref={contextMenuRef} elevation={8} onContextMenu={(event) => event.preventDefault()} sx={{ position: 'fixed', top: contextMenu.mouseY, left: contextMenu.mouseX, zIndex: (theme) => theme.zIndex.modal, minWidth: 148, py: .5, borderRadius: 1.5, '& .MuiMenuItem-root': { minHeight: 34, py: 0.75, fontSize: 14 } }}>
      <MenuList dense autoFocusItem={false}>
      {editMode && selected.length > 0 ? [
        <MenuItem key="batch-sync" onClick={() => { closeContextMenu(); void createBatchSync() }}>批量同步信息</MenuItem>,
        <MenuItem key="batch-rating" onClick={() => { closeContextMenu(); setBatchRatingValue(5); setBatchRatingDialog(true) }}>批量评分</MenuItem>,
        <MenuItem key="batch-tags" onClick={() => { closeContextMenu(); openBatchTags() }}>批量编辑标签</MenuItem>,
        <MenuItem key="batch-screenshot" onClick={() => { closeContextMenu(); void createBatchImageTasks('Screenshot') }}>批量生成截图</MenuItem>,
        <MenuItem key="batch-gif" onClick={() => { closeContextMenu(); void createBatchImageTasks('GIF') }}>批量生成 GIF</MenuItem>,
        <MenuItem key="batch-rename" onClick={openContextRename}>批量重命名</MenuItem>,
         <MenuItem key="group-create" onClick={() => { closeContextMenu(); void createMovieGroup() }} disabled={selected.length < 2}>创建影片聚合</MenuItem>,
         <MenuItem key="group-append" onClick={() => { closeContextMenu(); void appendMovieGroup() }} disabled={selected.length < 2}>追加到已有聚合</MenuItem>,
         <MenuItem key="group-view" onClick={() => { closeContextMenu(); void openMovieGroup() }} disabled={selected.length !== 1}>查看聚合成员</MenuItem>,
        <Divider key="batch-divider"/>,
        <MenuItem key="batch-delete-file" onClick={() => selected.length && openSafeDelete(selected)}>永久删除原始影片</MenuItem>,
      ] : [
        <MenuItem key="sync" onClick={syncContextMovie}>同步信息</MenuItem>,
        <MenuItem key="rename" onClick={openContextRename}>重命名</MenuItem>,
        <Divider key="divider-1"/>,
        <MenuItem key="crop" onMouseEnter={() => setCropSubmenuOpen(true)} onClick={() => setCropSubmenuOpen((open) => !open)} aria-haspopup="menu" aria-expanded={cropSubmenuOpen}>裁切封面<KeyboardArrowRightRoundedIcon fontSize="small" sx={{ ml: 'auto' }}/></MenuItem>,
        <MenuItem key="screenshot" onClick={() => generateContextImage('Screenshot')}>生成截图</MenuItem>,
        <MenuItem key="gif" onClick={() => generateContextImage('GIF')}>生成 GIF</MenuItem>,
        <Divider key="divider-2"/>,
        ...(clientCapabilities().canRevealLocalFile ? [<MenuItem key="location" onClick={openContextLocation}>打开位置</MenuItem>] : []),
        <MenuItem key="delete-file" onClick={() => contextMenu?.item && openSafeDelete([contextMenu.item.dataId])}>永久删除原始影片</MenuItem>,
      ]}
      </MenuList>
    </Paper>}
    {contextMenu && cropSubmenuOpen && <Paper ref={cropSubmenuRef} elevation={8} onContextMenu={(event) => event.preventDefault()} onMouseLeave={() => setCropSubmenuOpen(false)} sx={{ position: 'fixed', top: Math.max(8, Math.min(contextMenu.mouseY + 68, window.innerHeight - 168)), left: contextMenu.mouseX + 150 + 152 > window.innerWidth ? Math.max(8, contextMenu.mouseX - 150) : contextMenu.mouseX + 150, zIndex: (theme) => theme.zIndex.modal + 1, minWidth: 148, py: .5, borderRadius: 1.5, '& .MuiMenuItem-root': { minHeight: 34, py: .75, fontSize: 14 } }}>
      <MenuList dense autoFocusItem={false} aria-label="裁切封面">
        {([['AutoFace', '智能识别'], ['Left', '居左裁切'], ['Center', '居中裁切'], ['Right', '居右裁切']] as const).map(([mode, label]) => <MenuItem key={mode} selected={contextMenu.cropMode === mode} onClick={() => setContextCropMode(mode)}>{contextMenu.cropMode === mode ? <CheckRoundedIcon fontSize="small" sx={{ mr: 1 }}/> : <span style={{ width: 20, display: 'inline-block' }}/>} {label}</MenuItem>)}
      </MenuList>
    </Paper>}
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
    <SafeDeleteDialog command={deleteCommand} onClose={closeDeleteDialog} onLaunched={handleDeleteLaunched}/>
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
