import CheckRoundedIcon from '@mui/icons-material/CheckRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import KeyboardArrowRightRoundedIcon from '@mui/icons-material/KeyboardArrowRightRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import { Divider, MenuItem, MenuList, Paper } from '@mui/material'
import { useCallback, useEffect, useRef, useState, type MouseEvent, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { appConfirm } from '@/components/AppConfirmDialog'
import { RenamePreviewDialog } from '@/components/RenamePreviewDialog'
import { SafeDeleteDialog } from '@/components/SafeDeleteDialog'
import type { MovieWallRenderContext } from '@/components/workspace/MovieWall'
import type { WorkspaceAction } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import { useMobileLayout } from '@/hooks/useMobileLayout'
import { clientCapabilities } from '@/services/clientPlatform'
import { desktopPlatform } from '@/services/desktopPlatform'
import type { AdvancedSearchFilters, FilteredMovieSyncResult, MediaItem, OrganizerLaunchResult, OrganizerPreview, SafeDeletePreviewCommand } from '@/types/media'
import type { RenameSettings } from '@/types/settings'

export type CropMode = 'AutoFace' | 'Left' | 'Center' | 'Right'

export interface UseMovieWallBatchControlsOptions {
  resetKey?: string | number
  onNotice: (message: string) => void
  enableEditEscape?: boolean
  hasBlockingModal?: boolean
  hideSyncActions?: boolean
  resolveFilteredMovieIds?: (context: MovieWallRenderContext, signal: AbortSignal) => Promise<{ total: number; movieIds: number[] }>
  onSyncTasksCreated?: (taskIds: number[]) => void
  onFilteredSyncLaunched?: (previewCount: number, result: FilteredMovieSyncResult) => void
  confirmFilteredSyncMessage?: (count: number) => string
}

interface InPlaceRenameState {
  open: boolean
  mode: 'single' | 'batch'
  movieIds: number[]
  preview?: OrganizerPreview
  renameSettings?: RenameSettings
  loading: boolean
  error: string
}

const INITIAL_RENAME_STATE: InPlaceRenameState = {
  open: false,
  mode: 'single',
  movieIds: [],
  loading: false,
  error: '',
}

export function useMovieWallBatchControls({
  resetKey,
  onNotice,
  enableEditEscape = false,
  hasBlockingModal = false,
  hideSyncActions = false,
  resolveFilteredMovieIds,
  onSyncTasksCreated,
  onFilteredSyncLaunched,
  confirmFilteredSyncMessage = (count) => `将同步当前筛选结果，共 ${count} 部影片。`,
}: UseMovieWallBatchControlsOptions) {
  const [selected, setSelected] = useState<number[]>([])
  const [editMode, setEditMode] = useState(false)
  const [syncAllBusy, setSyncAllBusy] = useState(false)
  const [selectFilteredBusy, setSelectFilteredBusy] = useState(false)
  const [filteredSelectState, setFilteredSelectState] = useState<{ key: string; ids: number[] } | null>(null)
  const [contextMenu, setContextMenu] = useState<{ mouseX: number; mouseY: number; item: MediaItem; cropMode: CropMode }>()
  const [cropSubmenuOpen, setCropSubmenuOpen] = useState(false)
  const [deleteCommand, setDeleteCommand] = useState<SafeDeletePreviewCommand>()
  const [renameState, setRenameState] = useState<InPlaceRenameState>(INITIAL_RENAME_STATE)
  const contextMenuRef = useRef<HTMLDivElement>(null)
  const cropSubmenuRef = useRef<HTMLDivElement>(null)
  const renameRequestSeqRef = useRef(0)
  const filteredSelectAbortRef = useRef<AbortController | undefined>(undefined)

  useEffect(() => {
    if (resetKey === undefined) return
    filteredSelectAbortRef.current?.abort()
    setEditMode(false)
    setSelected([])
    setFilteredSelectState(null)
    setSelectFilteredBusy(false)
    setContextMenu(undefined)
    setCropSubmenuOpen(false)
    renameRequestSeqRef.current += 1
    setRenameState(INITIAL_RENAME_STATE)
  }, [resetKey])

  const closeContextMenu = useCallback(() => {
    setContextMenu(undefined)
    setCropSubmenuOpen(false)
  }, [])

  const openContextMenu = useCallback((event: MouseEvent, item: MediaItem) => {
    event.preventDefault()
    if (item.isFolderCollection) return
    setCropSubmenuOpen(false)
    setContextMenu({
      mouseX: Math.max(8, Math.min(event.clientX + 2, window.innerWidth - 180)),
      mouseY: Math.max(8, Math.min(event.clientY - 6, window.innerHeight - 320)),
      item,
      cropMode: 'AutoFace',
    })
    bridge.coverCrop(item.dataId)
      .then((crop) => setContextMenu((current) => current?.item.dataId === item.dataId ? { ...current, cropMode: crop.mode } : current))
      .catch(() => undefined)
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
  }, [closeContextMenu, contextMenu])

  const enterEditMode = useCallback(() => {
    setEditMode(true)
    setSelected([])
    setFilteredSelectState(null)
  }, [])
  const exitEditMode = useCallback(() => {
    filteredSelectAbortRef.current?.abort()
    setEditMode(false)
    setSelected([])
    setFilteredSelectState(null)
    setSelectFilteredBusy(false)
    closeContextMenu()
  }, [closeContextMenu])

  useEffect(() => {
    if (!enableEditEscape || !editMode) return
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || contextMenu || deleteCommand || renameState.open || hasBlockingModal) return
      if (document.querySelector('.MuiModal-root, .MuiPopover-root')) return
      event.preventDefault()
      exitEditMode()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [contextMenu, deleteCommand, editMode, enableEditEscape, exitEditMode, hasBlockingModal, renameState.open])

  const filterSelectionKey = (context: MovieWallRenderContext) =>
    context.folderMode
      ? `folder:${context.libraryId ?? 0}:${context.folderPath ?? ''}`
      : JSON.stringify({ ...context.filters, limit: undefined, offset: undefined })

  const toggleSelectPage = (items: MediaItem[]) => {
    const pageIds = items.filter((item) => !item.isFolderCollection).map((item) => item.dataId)
    const allSelected = pageIds.length > 0 && pageIds.every((id) => selected.includes(id))
    setFilteredSelectState(null)
    setSelected((current) => allSelected ? current.filter((id) => !pageIds.includes(id)) : Array.from(new Set([...current, ...pageIds])))
  }

  const toggleSelectFiltered = async (context: MovieWallRenderContext) => {
    if (selectFilteredBusy || context.total === 0) return
    const key = filterSelectionKey(context)
    const allFilteredAlready = filteredSelectState?.key === key
      && filteredSelectState.ids.length > 0
      && selected.length === filteredSelectState.ids.length
    if (allFilteredAlready) {
      setSelected([])
      setFilteredSelectState(null)
      onNotice('已取消全选当前筛选')
      return
    }
    filteredSelectAbortRef.current?.abort()
    const controller = new AbortController()
    filteredSelectAbortRef.current = controller
    setSelectFilteredBusy(true)
    try {
      const response = resolveFilteredMovieIds
        ? await resolveFilteredMovieIds(context, controller.signal)
        : context.folderMode && context.libraryId
          ? await bridge.folderMovieIds(context.libraryId, context.folderPath ?? '', controller.signal)
          : await bridge.filteredMovieIds(context.filters, controller.signal)
      if (controller.signal.aborted) return
      const uniqueIds = Array.from(new Set(response.movieIds.filter((id) => Number.isInteger(id) && id > 0)))
      setSelected(uniqueIds)
      setFilteredSelectState(uniqueIds.length > 0 ? { key, ids: uniqueIds } : null)
      onNotice(uniqueIds.length > 0 ? `已选中当前筛选的全部 ${uniqueIds.length} 部影片` : '当前筛选结果没有可选择的影片。')
    } catch (reason) {
      if (!controller.signal.aborted) {
        onNotice((reason as Error).message || '全选当前筛选失败。')
      }
    } finally {
      if (!controller.signal.aborted) {
        setSelectFilteredBusy(false)
      }
    }
  }

  const syncContextMovie = () => {
    const item = contextMenu?.item
    closeContextMenu()
    if (item) {
      bridge.syncMovie(item.dataId)
        .then((result) => {
          onSyncTasksCreated?.([result.taskId])
          onNotice(`${result.message} 可在任务中心查看进度。`)
        })
        .catch((reason: Error) => onNotice(reason.message))
    }
  }

  const setContextCropMode = (mode: CropMode) => {
    const item = contextMenu?.item
    closeContextMenu()
    if (item) {
      bridge.setCoverCrop(item.dataId, mode)
        .then((crop) => {
          window.dispatchEvent(new CustomEvent('lmm:cover-crop-updated', { detail: { movieId: item.dataId, crop } }))
          onNotice('封面裁切已更新')
        })
        .catch((reason: Error) => onNotice(reason.message))
    }
  }

  const generateContextImage = (type: string) => {
    const item = contextMenu?.item
    closeContextMenu()
    if (item) {
      bridge.generateMovieImage(item.dataId, type, true, true)
        .then((result) => onNotice(`${result.message} 可在任务中心查看进度。`))
        .catch((reason: Error) => onNotice(reason.message))
    }
  }

  const openContextLocation = () => {
    const item = contextMenu?.item
    closeContextMenu()
    if (!clientCapabilities().canRevealLocalFile) {
      onNotice('远程媒体无法直接打开文件位置。')
      return
    }
    if (item?.path) desktopPlatform.revealFile(item.path).then(onNotice).catch((reason: Error) => onNotice(reason.message))
    else onNotice('没有可定位的影片文件')
  }

  const openContextRename = () => {
    const movieIds = editMode && selected.length > 0
      ? [...selected]
      : contextMenu?.item ? [contextMenu.item.dataId] : []
    closeContextMenu()
    if (!movieIds.length) return
    const seq = ++renameRequestSeqRef.current
    const mode: 'single' | 'batch' = movieIds.length > 1 ? 'batch' : 'single'
    setRenameState({
      open: true,
      mode,
      movieIds,
      preview: undefined,
      renameSettings: undefined,
      loading: true,
      error: '',
    })
    void bridge.renameSettings()
      .then(async (renameRule) => {
        const codedTemplate = (renameRule?.template ?? '{VID}+{Label}+{ActorNames}').trim()
        const uncodedTemplate = (renameRule?.uncodedTemplate ?? '{Title}+{Label}').trim()
        const preview = await bridge.organizerDryRun(movieIds, codedTemplate, undefined, renameRule, {
          useRenameSettings: true,
          uncodedTemplate,
          skipUncodedMovies: movieIds.length === 1 ? false : (renameRule?.skipUncodedMovies ?? false),
        })
        if (renameRequestSeqRef.current !== seq) {
          if (preview?.taskId) void bridge.deleteTask(preview.taskId).catch(() => undefined)
          return
        }
        setRenameState({
          open: true,
          mode,
          movieIds,
          preview,
          renameSettings: renameRule,
          loading: false,
          error: '',
        })
      })
      .catch((reason: Error) => {
        if (renameRequestSeqRef.current !== seq) return
        setRenameState((current) => ({
          ...current,
          loading: false,
          error: reason.message || '生成重命名预览失败。',
        }))
      })
  }

  const closeRenameDialog = () => {
    renameRequestSeqRef.current += 1
    setRenameState(INITIAL_RENAME_STATE)
  }

  const handleRenamePreviewUpdate = (next: OrganizerPreview) => {
    setRenameState((current) => ({ ...current, preview: next, error: '' }))
  }

  const handleRenameExecuted = (result: OrganizerLaunchResult) => {
    closeRenameDialog()
    setSelected([])
    onNotice(result.message.includes('任务') ? result.message : `${result.message} 可在任务中心查看进度。`)
  }

  const openSafeDelete = (movieIds: number[]) => {
    closeContextMenu()
    setDeleteCommand({ movieIds, mode: 'permanent', deleteDatabaseInfo: true })
  }

  const closeDeleteDialog = () => setDeleteCommand(undefined)
  const handleDeleteLaunched = (result: { message: string }) => {
    onNotice(`${result.message} 可在任务中心查看结果。`)
    closeDeleteDialog()
    setSelected([])
  }

  const createFilteredSync = async (filters: AdvancedSearchFilters) => {
    if (syncAllBusy) return
    setSyncAllBusy(true)
    try {
      const preview = await bridge.previewFilteredSync(filters)
      if (preview.count === 0) { onNotice('当前筛选结果没有匹配影片。'); return }
      if (!(await appConfirm({ title: '确认批量同步', message: confirmFilteredSyncMessage(preview.count), confirmText: '开始同步' }))) return
      const result = await bridge.createFilteredSync(filters)
      if (onFilteredSyncLaunched) onFilteredSyncLaunched(preview.count, result)
      else onNotice(result.message)
      if (result.taskIds?.length) onSyncTasksCreated?.(result.taskIds)
    } catch (reason) {
      onNotice((reason as Error).message)
    } finally {
      setSyncAllBusy(false)
    }
  }

  const createBatchSync = () => selected.length && bridge.createBatchSync(selected)
    .then((result) => {
      onNotice(result.message)
      if (result.taskIds?.length) onSyncTasksCreated?.(result.taskIds)
      setSelected([])
    })
    .catch((reason: Error) => onNotice(reason.message))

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
    onNotice(`已创建 ${succeeded} 个${type === 'GIF' ? ' GIF' : '截图'}任务${failed ? `（${failed} 个失败）` : ''}，可在任务中心查看进度。`)
    setSelected([])
  }

  const handleSelectMovie = useCallback((item: MediaItem, checked: boolean) => {
    if (item.isFolderCollection) return
    setFilteredSelectState(null)
    setSelected((current) => checked ? Array.from(new Set([...current, item.dataId])) : current.filter((id) => id !== item.dataId))
  }, [])

  const handleOpenMovie = useCallback((item: MediaItem, openDefault: () => void) => {
    if (editMode && !item.isFolderCollection) {
      setFilteredSelectState(null)
      setSelected((current) => current.includes(item.dataId) ? current.filter((id) => id !== item.dataId) : [...current, item.dataId])
    } else openDefault()
  }, [editMode])

  const buildPrimaryActions = (context: MovieWallRenderContext, extraEditActions: WorkspaceAction[] = []): WorkspaceAction[] => {
    const { items, folderMode } = context
    const pageIds = items.filter((item) => !item.isFolderCollection).map((item) => item.dataId)
    const allSelected = pageIds.length > 0 && pageIds.every((id) => selected.includes(id))
    const activeFilterKey = filterSelectionKey(context)
    const allFilteredSelected = filteredSelectState?.key === activeFilterKey
      && filteredSelectState.ids.length > 0
      && selected.length === filteredSelectState.ids.length
    return !editMode
      ? [
        ...(!folderMode && !hideSyncActions ? [{ key: 'sync-all', label: syncAllBusy ? '同步中' : '同步当前结果', icon: <SyncRoundedIcon/>, variant: 'outlined' as const, disabled: syncAllBusy, onClick: () => { void createFilteredSync(context.filters) } }] : []),
        { key: 'edit', label: '编辑', icon: <EditRoundedIcon/>, variant: 'outlined', onClick: enterEditMode },
      ]
      : [
        { key: 'selected-count', label: `已选择 ${selected.length} 部`, variant: 'text', color: 'inherit', disabled: true, onClick: () => undefined },
        { key: 'select-page', label: allSelected ? '取消当前页' : '全选当前页', variant: 'outlined', onClick: () => toggleSelectPage(items) },
        {
          key: 'select-filtered',
          label: selectFilteredBusy ? '全选中…' : (allFilteredSelected ? '取消全选筛选' : '全选当前筛选'),
          variant: 'outlined',
          disabled: selectFilteredBusy || context.total === 0,
          onClick: () => { void toggleSelectFiltered(context) },
        },
        ...(selected.length > 0 ? [
          ...(!hideSyncActions ? [{ key: 'batch-sync', label: '批量同步', variant: 'outlined' as const, onClick: () => { void createBatchSync() } }] : []),
          ...extraEditActions,
          { key: 'batch-screenshot', label: '批量截图', variant: 'outlined' as const, onClick: () => { void createBatchImageTasks('Screenshot') } },
          { key: 'batch-rename', label: '批量重命名', variant: 'outlined' as const, onClick: openContextRename },
          { key: 'batch-delete', label: '删除', variant: 'outlined' as const, color: 'error' as const, onClick: () => openSafeDelete(selected) },
        ] : []),
        { key: 'cancel-edit', label: '取消', variant: 'outlined', color: 'inherit', onClick: () => { setFilteredSelectState(null); setSelected([]) } },
        { key: 'done', label: '完成', variant: 'contained', onClick: exitEditMode },
      ]
  }

  return {
    selected,
    setSelected,
    editMode,
    setEditMode,
    syncAllBusy,
    hideSyncActions,
    contextMenu,
    cropSubmenuOpen,
    setCropSubmenuOpen,
    deleteCommand,
    renameState,
    contextMenuRef,
    cropSubmenuRef,
    closeContextMenu,
    openContextMenu,
    enterEditMode,
    exitEditMode,
    syncContextMovie,
    setContextCropMode,
    generateContextImage,
    openContextLocation,
    openContextRename,
    closeRenameDialog,
    handleRenamePreviewUpdate,
    handleRenameExecuted,
    openSafeDelete,
    closeDeleteDialog,
    handleDeleteLaunched,
    createBatchSync,
    createBatchImageTasks,
    handleSelectMovie,
    handleOpenMovie,
    buildPrimaryActions,
  }
}

export interface MovieWallContextOverlayProps {
  controls: ReturnType<typeof useMovieWallBatchControls>
  showSingleRename?: boolean
  extraSingleMenu?: (item: MediaItem) => ReactNode[]
  extraBatchMenuAfterSync?: ReactNode[]
  extraBatchMenuAfterRename?: ReactNode[]
}

export function MovieWallContextOverlay({
  controls,
  showSingleRename = false,
  extraSingleMenu,
  extraBatchMenuAfterSync,
  extraBatchMenuAfterRename,
}: MovieWallContextOverlayProps) {
  const { isMobile } = useMobileLayout()
  const navigate = useNavigate()
  const cropHoveredAtRef = useRef(0)

  const {
    contextMenu,
    cropSubmenuOpen,
    setCropSubmenuOpen,
    contextMenuRef,
    cropSubmenuRef,
    editMode,
    hideSyncActions,
    selected,
    closeContextMenu,
    createBatchSync,
    createBatchImageTasks,
    openContextRename,
    openSafeDelete,
    syncContextMovie,
    setContextCropMode,
    generateContextImage,
    openContextLocation,
    deleteCommand,
    renameState,
    closeDeleteDialog,
    handleDeleteLaunched,
    closeRenameDialog,
    handleRenamePreviewUpdate,
    handleRenameExecuted,
  } = controls

  return <>
    {contextMenu && <Paper ref={contextMenuRef} elevation={8} onContextMenu={(event) => event.preventDefault()} sx={{ position: 'fixed', top: contextMenu.mouseY, left: contextMenu.mouseX, zIndex: (theme) => theme.zIndex.modal, minWidth: 148, py: .5, borderRadius: 1.5, '& .MuiMenuItem-root': { minHeight: 34, py: .75, fontSize: 14 } }}>
      <MenuList dense autoFocusItem={false}>
        {editMode && selected.length > 0 ? [
        ...(hideSyncActions ? [] : [<MenuItem key="batch-sync" onClick={() => { closeContextMenu(); void createBatchSync() }}>批量同步信息</MenuItem>]),
        ...(extraBatchMenuAfterSync ?? []),
        <MenuItem key="batch-screenshot" onClick={() => { closeContextMenu(); void createBatchImageTasks('Screenshot') }}>批量生成截图</MenuItem>,
        <MenuItem key="batch-gif" onClick={() => { closeContextMenu(); void createBatchImageTasks('GIF') }}>批量生成 GIF</MenuItem>,
        <MenuItem key="batch-rename" onClick={openContextRename}>批量重命名</MenuItem>,
        ...(extraBatchMenuAfterRename ?? []),
        <Divider key="batch-divider"/>,
        <MenuItem key="batch-delete-file" onClick={() => selected.length && openSafeDelete(selected)}>永久删除原始影片</MenuItem>,
      ] : [
        ...(hideSyncActions ? [] : [<MenuItem key="sync" onClick={syncContextMovie}>同步信息</MenuItem>]),
          <MenuItem key="edit-metadata-nfo" onClick={() => {
            const targetId = contextMenu.item.dataId
            closeContextMenu()
            navigate(`/movies/${targetId}`, { state: { openMetadataEditor: true } })
          }}>编辑元数据 / NFO</MenuItem>,
          ...(showSingleRename ? [<MenuItem key="rename" onClick={openContextRename}>重命名</MenuItem>] : []),
          ...(extraSingleMenu ? extraSingleMenu(contextMenu.item) : []),
          <Divider key="divider-1"/>,
          <MenuItem key="crop" onMouseEnter={!isMobile ? () => { cropHoveredAtRef.current = performance.now(); setCropSubmenuOpen(true) } : undefined} onClick={() => { if (!isMobile && performance.now() - cropHoveredAtRef.current < 350) { setCropSubmenuOpen(true); return } setCropSubmenuOpen((open) => !open) }} aria-haspopup="menu" aria-expanded={cropSubmenuOpen}>裁切封面<KeyboardArrowRightRoundedIcon fontSize="small" sx={{ ml: 'auto' }}/></MenuItem>,
          <MenuItem key="screenshot" onClick={() => generateContextImage('Screenshot')}>生成截图</MenuItem>,
          <MenuItem key="gif" onClick={() => generateContextImage('GIF')}>生成 GIF</MenuItem>,
          <Divider key="divider-2"/>,
          ...(clientCapabilities().canRevealLocalFile ? [<MenuItem key="location" onClick={openContextLocation}>打开位置</MenuItem>] : []),
          <MenuItem key="delete-file" onClick={() => openSafeDelete([contextMenu.item.dataId])}>永久删除原始影片</MenuItem>,
        ]}
      </MenuList>
    </Paper>}
    {contextMenu && cropSubmenuOpen && <Paper ref={cropSubmenuRef} elevation={8} onContextMenu={(event) => event.preventDefault()} onMouseLeave={!isMobile ? () => setCropSubmenuOpen(false) : undefined} sx={{ position: 'fixed', top: Math.max(8, Math.min(contextMenu.mouseY + 68, window.innerHeight - 168)), left: Math.max(8, Math.min(contextMenu.mouseX + 150 + 152 > window.innerWidth ? contextMenu.mouseX - 150 : contextMenu.mouseX + 150, window.innerWidth - 156)), zIndex: (theme) => theme.zIndex.modal + 1, minWidth: 148, py: .5, borderRadius: 1.5, '& .MuiMenuItem-root': { minHeight: 34, py: .75, fontSize: 14 } }}>
      <MenuList dense autoFocusItem={false} aria-label="裁切封面">
        {([['AutoFace', '智能识别'], ['Left', '居左裁切'], ['Center', '居中裁切'], ['Right', '居右裁切']] as const).map(([mode, label]) => <MenuItem key={mode} selected={contextMenu.cropMode === mode} onClick={() => setContextCropMode(mode)}>{contextMenu.cropMode === mode ? <CheckRoundedIcon fontSize="small" sx={{ mr: 1 }}/> : <span style={{ width: 20, display: 'inline-block' }}/>} {label}</MenuItem>)}
      </MenuList>
    </Paper>}
    <SafeDeleteDialog command={deleteCommand} onClose={closeDeleteDialog} onLaunched={handleDeleteLaunched}/>
    <RenamePreviewDialog
      open={renameState.open}
      mode={renameState.mode}
      movieIds={renameState.movieIds}
      preview={renameState.preview}
      renameSettings={renameState.renameSettings}
      loading={renameState.loading}
      error={renameState.error}
      skipUncodedOverride={renameState.movieIds.length === 1 ? false : undefined}
      onPreviewUpdate={handleRenamePreviewUpdate}
      onExecuted={handleRenameExecuted}
      onClose={closeRenameDialog}
    />
  </>
}
