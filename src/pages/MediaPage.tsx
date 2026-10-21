import EditRoundedIcon from '@mui/icons-material/EditRounded'
import CheckRoundedIcon from '@mui/icons-material/CheckRounded'
import KeyboardArrowRightRoundedIcon from '@mui/icons-material/KeyboardArrowRightRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import { Divider, MenuItem, MenuList, Paper, Snackbar, Stack } from '@mui/material'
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
import type { AdvancedSearchFilters, MediaItem, SafeDeletePreviewCommand } from '@/types/media'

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
  const [reloadSignal, setReloadSignal] = useState(0)
  const [syncTaskIds, setSyncTaskIds] = useState<number[]>([])
  const [contextMenu, setContextMenu] = useState<{ mouseX: number; mouseY: number; item: MediaItem; cropMode: 'AutoFace' | 'Left' | 'Center' | 'Right' }>()
  const contextMenuRef = useRef<HTMLDivElement>(null)
  const cropSubmenuRef = useRef<HTMLDivElement>(null)
  const [cropSubmenuOpen, setCropSubmenuOpen] = useState(false)
  const [deleteCommand, setDeleteCommand] = useState<SafeDeletePreviewCommand>()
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
      if (!window.confirm(`将同步当前筛选结果，共 ${preview.count} 部影片。`)) return
      const result = await bridge.createFilteredSync(filters)
      setNotice(result.message)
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
    <MovieWall title="影片墙" description={(total) => `共 ${total} 部影片`} stateKey="lmm.movieWall.media" defaults={category.defaults} defaultLabel={category.label ? <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}><StatusBadge tone="info" label={category.label}/></Stack> : undefined}
      selectable={editMode} selectedIds={selected} onSelect={(item, checked) => setSelected((current) => checked ? Array.from(new Set([...current, item.dataId])) : current.filter((id) => id !== item.dataId))} onContextMenu={openContextMenu}
      onOpenItem={(item, openDefault) => editMode ? toggleSelect(item) : openDefault()} reloadSignal={reloadSignal}
      primaryActions={(context) => {
        const { items } = context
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
    <SafeDeleteDialog command={deleteCommand} onClose={closeDeleteDialog} onLaunched={handleDeleteLaunched}/>
  </>
}
