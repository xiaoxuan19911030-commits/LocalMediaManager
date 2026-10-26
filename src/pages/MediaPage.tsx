import EditRoundedIcon from '@mui/icons-material/EditRounded'
import CheckRoundedIcon from '@mui/icons-material/CheckRounded'
import KeyboardArrowRightRoundedIcon from '@mui/icons-material/KeyboardArrowRightRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import { Button, Dialog, DialogActions, DialogContent, DialogTitle, Divider, MenuItem, MenuList, Paper, Snackbar, Stack, Typography } from '@mui/material'
import { useEffect, useMemo, useRef, useState, type MouseEvent } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { SafeDeleteDialog } from '@/components/SafeDeleteDialog'
import { MovieWall, type MovieWallDefaults } from '@/components/workspace/MovieWall'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge } from '@/services/bridge'
import { desktopPlatform } from '@/services/desktopPlatform'
import { clientCapabilities } from '@/services/clientPlatform'
import { serialPoll } from '@/services/serialPoll'
import { isMetadataHealthFilter, metadataHealthFilters } from '@/features/metadataHealth'
import type { AdvancedSearchFilters, FilteredMovieSyncResult, MediaItem, MovieGroup, SafeDeletePreviewCommand } from '@/types/media'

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
  const [contextMenu, setContextMenu] = useState<{ mouseX: number; mouseY: number; item: MediaItem; cropMode: 'AutoFace' | 'Left' | 'Center' | 'Right' }>()
  const contextMenuRef = useRef<HTMLDivElement>(null)
  const cropSubmenuRef = useRef<HTMLDivElement>(null)
  const [cropSubmenuOpen, setCropSubmenuOpen] = useState(false)
  const [deleteCommand, setDeleteCommand] = useState<SafeDeletePreviewCommand>()
  const [groupDialog, setGroupDialog] = useState<{ group?: MovieGroup; busy: boolean }>()
  const refresh = () => setReloadSignal((value) => value + 1)
  const trackSyncTasks = (taskIds?: number[]) => {
    if (taskIds?.length) setSyncTaskIds((current) => Array.from(new Set([...current, ...taskIds])))
  }
  useEffect(() => {
    if (!syncTaskIds.length) return
    const controller = new AbortController()
    let lastSucceeded = 0
    const poll = async () => {
      let active = 0, succeeded = 0, failed = 0
      for (let offset = 0; offset < syncTaskIds.length; offset += 5000) {
        const progress = await bridge.syncBatchProgress(syncTaskIds.slice(offset, offset + 5000), controller.signal)
        active += progress.active
        succeeded += progress.succeeded
        failed += progress.failed
      }
      if (controller.signal.aborted) return
      if (succeeded > lastSucceeded) refresh()
      lastSucceeded = succeeded
      if (active === 0) {
        const finishedIds = new Set(syncTaskIds)
        setSyncTaskIds((current) => current.filter((id) => !finishedIds.has(id)))
        setNotice(`同步任务结束：成功 ${succeeded} 项，失败 ${failed} 项。影片墙已刷新。`)
        refresh()
      }
    }
    const stop = serialPoll(poll, 5000)
    return () => { controller.abort(); stop() }
  }, [syncTaskIds])
  const closeContextMenu = () => { setContextMenu(undefined); setCropSubmenuOpen(false) }
  const openContextMenu = (event: MouseEvent, item: MediaItem) => {
    event.preventDefault()
    setCropSubmenuOpen(false)
    setContextMenu({
      mouseX: Math.min(event.clientX + 2, window.innerWidth - 180),
      mouseY: Math.min(event.clientY - 6, window.innerHeight - 260),
      item,
      cropMode: 'AutoFace',
    })
    bridge.coverCrop(item.dataId).then(crop => setContextMenu(current => current?.item.dataId === item.dataId ? { ...current, cropMode: crop.mode } : current)).catch(() => undefined)
  }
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
  const exitEditMode = () => { setEditMode(false); setSelected([]); closeContextMenu() }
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
  const createBatchImageTasks = (type: string) => selected.length && Promise.all(selected.map((id) => bridge.generateMovieImage(id, type)))
    .then((results) => { setNotice(`已创建 ${results.length} 个${type === 'GIF' ? ' GIF' : '截图'}任务，可在任务中心查看进度。`); setSelected([]) })
    .catch((reason: Error) => setNotice(reason.message))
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
    if (item) bridge.syncMovie(item.dataId).then((result) => setNotice(`${result.message} 可在任务中心查看进度。`)).catch((reason: Error) => setNotice(reason.message))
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
    if (item) bridge.setCoverCrop(item.dataId, mode).then(() => { window.dispatchEvent(new CustomEvent('lmm:cover-crop-updated', { detail: item.dataId })); setNotice('封面裁切已更新'); refresh() }).catch((reason: Error) => setNotice(reason.message))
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
  const openSafeDelete = (movieIds: number[], mode: 'permanent' = 'permanent') => {
    closeContextMenu()
    const command = { movieIds, mode, deleteDatabaseInfo: true } satisfies SafeDeletePreviewCommand
    setDeleteCommand(command)
  }
  const closeDeleteDialog = () => setDeleteCommand(undefined)
  const handleDeleteLaunched = (result: { message: string }) => { setNotice(`${result.message} 可在任务中心查看结果。`); closeDeleteDialog(); setSelected([]) }

  return <>
    <MovieWall key={JSON.stringify(category.defaults)} title="影片墙" description={(total) => `共 ${total} 部影片`} stateKey="lmm.movieWall.media" defaults={category.defaults} defaultLabel={category.label && !category.defaults.metadataStatus ? <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}><StatusBadge tone="info" label={category.label}/></Stack> : undefined}
      selectable={editMode} selectedIds={selected} onSelect={(item, checked) => setSelected((current) => checked ? Array.from(new Set([...current, item.dataId])) : current.filter((id) => id !== item.dataId))} onContextMenu={openContextMenu}
      onOpenItem={(item, openDefault) => editMode ? toggleSelect(item) : openDefault()} reloadSignal={reloadSignal}
       primaryActions={(context) => {
         const { items, folderMode } = context
        const pageIds = items.map((item) => item.dataId)
        const allSelected = pageIds.length > 0 && pageIds.every((id) => selected.includes(id))
        return !editMode
          ? [
            { key: 'sync-all', label: syncAllBusy ? '同步中' : '同步当前结果', icon: <SyncRoundedIcon/>, variant: 'outlined', disabled: syncAllBusy, onClick: () => { void createFilteredSync(context.filters) } },
            { key: 'edit', label: '编辑', icon: <EditRoundedIcon/>, variant: 'outlined', onClick: enterEditMode },
          ]
          : [
            { key: 'selected-count', label: `已选择 ${selected.length} 部`, variant: 'text', color: 'inherit', disabled: true, onClick: () => undefined },
            { key: 'select-page', label: allSelected ? '取消当前页' : '全选当前页', variant: 'outlined', onClick: () => toggleSelectPage(items) },
            { key: 'cancel-edit', label: '取消', variant: 'outlined', color: 'inherit', onClick: () => setSelected([]) },
            { key: 'done', label: '完成', variant: 'contained', onClick: exitEditMode },
          ]
      }}
      emptyTitle="暂无影片" emptyDescription="当前媒体库还没有可展示的影片。"/>
    {contextMenu && <Paper ref={contextMenuRef} elevation={8} onContextMenu={(event) => event.preventDefault()} sx={{ position: 'fixed', top: contextMenu.mouseY, left: contextMenu.mouseX, zIndex: (theme) => theme.zIndex.modal, minWidth: 148, py: .5, borderRadius: 1.5, '& .MuiMenuItem-root': { minHeight: 34, py: 0.75, fontSize: 14 } }}>
      <MenuList dense autoFocusItem={false}>
      {editMode && selected.length > 0 ? [
        <MenuItem key="batch-sync" onClick={() => { closeContextMenu(); void createBatchSync() }}>批量同步信息</MenuItem>,
        <MenuItem key="batch-screenshot" onClick={() => { closeContextMenu(); void createBatchImageTasks('Screenshot') }}>批量生成截图</MenuItem>,
        <MenuItem key="batch-gif" onClick={() => { closeContextMenu(); void createBatchImageTasks('GIF') }}>批量生成 GIF</MenuItem>,
        <MenuItem key="batch-rename" onClick={openContextRename}>批量重命名</MenuItem>,
         <MenuItem key="group-create" onClick={() => { closeContextMenu(); void createMovieGroup() }} disabled={selected.length < 2}>创建影片聚合</MenuItem>,
         <MenuItem key="group-append" onClick={() => { closeContextMenu(); void appendMovieGroup() }} disabled={selected.length < 2}>追加到已有聚合</MenuItem>,
         <MenuItem key="group-view" onClick={() => { closeContextMenu(); void openMovieGroup() }} disabled={selected.length !== 1}>查看聚合成员</MenuItem>,
        <Divider key="batch-divider"/>,
        <MenuItem key="batch-delete-file" onClick={() => selected.length && openSafeDelete(selected)}>删除影片文件</MenuItem>,
      ] : [
        <MenuItem key="sync" onClick={syncContextMovie}>同步信息</MenuItem>,
        <MenuItem key="rename" onClick={openContextRename}>重命名</MenuItem>,
        <Divider key="divider-1"/>,
        <Divider key="crop-divider" />,
        <MenuItem key="crop" onMouseEnter={() => setCropSubmenuOpen(true)} onClick={() => setCropSubmenuOpen((open) => !open)} aria-haspopup="menu" aria-expanded={cropSubmenuOpen}>裁切封面<KeyboardArrowRightRoundedIcon fontSize="small" sx={{ ml: 'auto' }}/></MenuItem>,
        <MenuItem key="screenshot" onClick={() => generateContextImage('Screenshot')}>生成截图</MenuItem>,
        <MenuItem key="gif" onClick={() => generateContextImage('GIF')}>生成 GIF</MenuItem>,
        <Divider key="divider-2"/>,
        ...(clientCapabilities().canRevealLocalFile ? [<MenuItem key="location" onClick={openContextLocation}>打开位置</MenuItem>] : []),
        <MenuItem key="delete-file" onClick={() => contextMenu?.item && openSafeDelete([contextMenu.item.dataId])}>删除影片文件</MenuItem>,
      ]}
      </MenuList>
    </Paper>}
    {contextMenu && cropSubmenuOpen && <Paper ref={cropSubmenuRef} elevation={8} onContextMenu={(event) => event.preventDefault()} onMouseLeave={() => setCropSubmenuOpen(false)} sx={{ position: 'fixed', top: Math.min(contextMenu.mouseY + 68, window.innerHeight - 160), left: Math.min(contextMenu.mouseX + 150, window.innerWidth - 148), zIndex: (theme) => theme.zIndex.modal + 1, minWidth: 148, py: .5, borderRadius: 1.5, '& .MuiMenuItem-root': { minHeight: 34, py: .75, fontSize: 14 } }}>
      <MenuList dense autoFocusItem={false} aria-label="裁切封面">
        {([['AutoFace', '智能识别'], ['Left', '居左裁切'], ['Center', '居中裁切'], ['Right', '居右裁切']] as const).map(([mode, label]) => <MenuItem key={mode} selected={contextMenu.cropMode === mode} onClick={() => setContextCropMode(mode)}>{contextMenu.cropMode === mode ? <CheckRoundedIcon fontSize="small" sx={{ mr: 1 }}/> : <span style={{ width: 20, display: 'inline-block' }}/>} {label}</MenuItem>)}
      </MenuList>
    </Paper>}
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
