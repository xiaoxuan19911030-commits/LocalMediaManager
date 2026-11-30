import AddRoundedIcon from '@mui/icons-material/AddRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import FolderCopyRoundedIcon from '@mui/icons-material/FolderCopyRounded'
import MoreVertRoundedIcon from '@mui/icons-material/MoreVertRounded'
import PlaylistAddRoundedIcon from '@mui/icons-material/PlaylistAddRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import StorageRoundedIcon from '@mui/icons-material/StorageRounded'
import WarningAmberRoundedIcon from '@mui/icons-material/WarningAmberRounded'
import { Alert, Autocomplete, Box, Button, Card, CardContent, Checkbox, Dialog, DialogActions, DialogContent, DialogTitle, Divider, FormControlLabel, IconButton, LinearProgress, ListItemIcon, ListItemText, Menu, MenuItem, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { useMobileLayout } from '@/hooks/useMobileLayout'
import { appAlert } from '@/components/AppConfirmDialog'
import { AuthorizedDirectoryDialog } from '@/components/AuthorizedDirectoryDialog'
import { MissingMoviesCleanupDialog } from '@/components/MissingMoviesCleanupDialog'
import { EmptyState, HealthMeter, StatCard } from '@/components/ProductComponents'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { SidecarImportDialog } from '@/components/workspace/SidecarImportDialog'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { HelpTip } from '@/components/HelpTip'
import { bridge } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { isWebClient, clientCapabilities } from '@/services/clientPlatform'
import { describeFolder, selectFolder, authorizeAndSelectFnosFolder } from '@/services/pathPicker'
import { useVisiblePathMappings } from '@/services/visiblePath'
import { isMediaDirectoryUnavailableError, NAS_MEDIA_ROOT } from '@/services/mediaLibraryDirectory'
import type { LibraryDeletePreview, LibraryFolderInput, LibraryInput, MediaLibrary, TaskItem } from '@/types/media'
import type { MediaDirectoryListing, RuntimeStorageInfo } from '@/types/settings'

const blankFolder = (path = ''): LibraryFolderInput => ({ path, includeSubfolders: true, enabled: true, scanMode: 'normal', excludePatterns: [] })
const blankLibrary = (): LibraryInput => ({ name: '', description: '', enabled: true, folders: [blankFolder()], libraryType: 'Standard', sourceType: 'LocalStorage' })
const maxSourceFolders = 3

export default function LibrariesPage() {
  const navigate = useNavigate()
  const [libraries, setLibraries] = useState<MediaLibrary[]>()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [editor, setEditor] = useState<{ id?: number; value: LibraryInput }>()
  const [editorError, setEditorError] = useState('')
  const [deleting, setDeleting] = useState<LibraryDeletePreview>()
  const [purgeMissingLibrary, setPurgeMissingLibrary] = useState<{ id: number; name: string }>()
  const [sidecarLibrary, setSidecarLibrary] = useState<{ id: number; name: string }>()
  const [busy, setBusy] = useState(false)
  const [scanning, setScanning] = useState<number | 'all'>()
  const [activeScans, setActiveScans] = useState<TaskItem[]>([])
  const hadActiveScansRef = useRef(false)
  const { isMobile } = useMobileLayout()
  const [cardMenu, setCardMenu] = useState<{ anchor: HTMLElement; library: MediaLibrary }>()
  const [runtimeStorage, setRuntimeStorage] = useState<RuntimeStorageInfo>()

  const load = useCallback(() => { setError(''); return bridge.libraries().then(setLibraries).catch((reason: Error) => setError(reason.message)) }, [])
  useEffect(() => { void load() }, [load])
  useEffect(() => {
    if (!isWebClient() && !clientCapabilities().isRemoteServer) return
    void bridge.runtimeStorage().then(setRuntimeStorage).catch(() => undefined)
  }, [])

  const loadActiveScans = useCallback(async (signal?: AbortSignal) => {
    try {
      const page = await bridge.tasksPage(20, 0, 'active', 'Scan', signal)
      if (signal?.aborted) return
      setActiveScans(page.items)
      if (hadActiveScansRef.current && page.items.length === 0) {
        hadActiveScansRef.current = false
        void load()
      } else if (page.items.length > 0) {
        hadActiveScansRef.current = true
      }
    } catch { /* ignore transient poll failure */ }
  }, [load])
  useEffect(() => {
    const controller = new AbortController()
    void loadActiveScans(controller.signal)
    return () => controller.abort()
  }, [loadActiveScans])
  useEffect(() => {
    if (activeScans.length === 0) return
    const controller = new AbortController()
    const stop = serialPoll(() => loadActiveScans(controller.signal), 2500)
    return () => { controller.abort(); stop() }
  }, [activeScans.length, loadActiveScans])

  const totals = useMemo(() => ({
    movies: libraries?.[0]?.uniqueMovieCount ?? 0,
    missing: libraries?.reduce((sum, item) => sum + Math.max(item.missingCount, item.missingFileCount ?? 0), 0) ?? 0,
    folders: libraries?.reduce((sum, item) => sum + item.folders.length, 0) ?? 0,
  }), [libraries])

  const openEdit = (library: MediaLibrary) => { setEditorError(''); setEditor({ id: library.id, value: {
    name: library.name,
    description: library.description || '',
    enabled: library.enabled,
    libraryType: library.libraryType,
    sourceType: library.sourceType,
    folders: library.folders.slice(0, maxSourceFolders).map(folder => ({ path: folder.path, enabled: true, includeSubfolders: folder.includeSubfolders, scanMode: 'normal', excludePatterns: folder.excludePatterns || [] })),
  } }) }
  const updateEditor = (value: Partial<LibraryInput>) => setEditor(current => current ? ({ ...current, value: { ...current.value, ...value } }) : current)
  const updateFolder = (index: number, value: Partial<LibraryFolderInput>) => setEditor(current => current ? ({ ...current, value: { ...current.value, folders: current.value.folders.map((folder, folderIndex) => folderIndex === index ? { ...folder, ...value } : folder) } }) : current)
  const save = async () => {
    if (!editor) return
    setBusy(true); setEditorError(''); setError(''); setNotice('')
    try {
      const clean = normalizeLibraryInput(editor.value)
      const result = editor.id ? await bridge.updateLibrary(editor.id, clean) : await bridge.createLibrary(clean)
      setNotice(result.message); setEditor(undefined); setEditorError(''); await load()
    }
    catch (reason) { setEditorError((reason as Error).message) }
    finally { setBusy(false) }
  }
  const scan = async (libraryId: number, fullScan: boolean) => {
    setScanning(libraryId); setError(''); setNotice('')
    try {
      const result = await bridge.scanLibrary(libraryId, fullScan, true)
      setNotice(`${result.message}（任务 #${result.taskId}）`)
      hadActiveScansRef.current = true
      void loadActiveScans()
    }
    catch (reason) { setError((reason as Error).message) }
    finally { setScanning(undefined) }
  }
  const scanAll = async (fullScan: boolean) => {
    setScanning('all'); setError(''); setNotice('')
    try {
      const result = await bridge.scanAllLibraries(fullScan, true)
      setNotice(`${result.message}（任务 #${result.taskId}）`)
      hadActiveScansRef.current = true
      void loadActiveScans()
    }
    catch (reason) { setError((reason as Error).message) }
    finally { setScanning(undefined) }
  }
  const previewDelete = async (libraryId: number) => { setError(''); try { setDeleting(await bridge.previewDeleteLibrary(libraryId)) } catch (reason) { setError((reason as Error).message) } }
  const confirmDelete = async () => {
    if (!deleting) return
    setBusy(true); setError('')
    try { const result = await bridge.deleteLibrary(deleting.libraryId, deleting.confirmationToken); setNotice(result.message); setDeleting(undefined); await load() }
    catch (reason) { setError((reason as Error).message) }
    finally { setBusy(false) }
  }

  const enabledLibraryCount = useMemo(() => libraries?.filter(item => item.enabled).length ?? 0, [libraries])
  const activeAllScan = useMemo(() => activeScans.find(task => task.libraryId == null), [activeScans])
  const allScanBusy = scanning === 'all' || Boolean(activeAllScan)

  const stats = libraries && <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(3, minmax(0, 1fr))', sm: 'repeat(auto-fit,minmax(190px,1fr))' }, gap: { xs: 0.6, sm: 1.5 } }}>
    <StatCard dense label="媒体库" value={libraries.length} icon={<StorageRoundedIcon/>}/>
    <StatCard dense label="去重影片" value={totals.movies} icon={<StorageRoundedIcon/>} tone="success.main"/>
    <StatCard dense label="文件缺失" value={totals.missing} icon={<WarningAmberRoundedIcon/>} tone="warning.main"/>
  </Box>

  return <WorkspacePage headerMaxWidth={false} title="媒体库" description="统一增量或全量扫描全部已启用媒体库；跨库移动文件会在单次扫描内自动重链，保留全部标签、演员与评分。" stats={stats} loading={!libraries && !error} error={error}
    primaryActions={[
      { key: 'scan-all-inc', label: activeAllScan ? '总扫描中…' : '增量扫描', icon: <RefreshRoundedIcon/>, variant: 'contained', disabled: enabledLibraryCount === 0 || allScanBusy, onClick: () => void scanAll(false) },
      { key: 'scan-all-full', label: '全量扫描', variant: 'outlined', disabled: enabledLibraryCount === 0 || allScanBusy, onClick: () => void scanAll(true) },
      { key: 'new', label: '新建媒体库', icon: <AddRoundedIcon/>, variant: 'outlined', onClick: () => { setEditorError(''); setEditor({ value: blankLibrary() }) } },
      refreshAction(() => void load()),
    ]}>
    {notice && <Alert severity="success" onClose={() => setNotice('')} sx={{ mb: 2 }}>{notice}</Alert>}
    {activeAllScan && <Card variant="outlined" sx={{ mb: 2, borderColor: 'primary.main' }}><CardContent sx={{ py: 1.5, '&:last-child': { pb: 1.5 } }}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', mb: .75 }}>
        <Typography variant="body2" color="primary.main" sx={{ fontWeight: 750 }}>
          {activeAllScan.name}：{activeAllScan.stage || activeAllScan.status}{activeAllScan.totalItems > 0 ? `（${activeAllScan.completedItems}/${activeAllScan.totalItems}）` : ''}
        </Typography>
        <Button size="small" onClick={() => navigate('/tasks')}>查看任务中心</Button>
      </Stack>
      <LinearProgress variant={activeAllScan.progress > 0 ? 'determinate' : 'indeterminate'} value={Math.max(0, Math.min(100, activeAllScan.progress))}/>
    </CardContent></Card>}
    <SidecarImportDialog open={Boolean(sidecarLibrary)} initialLibraryId={sidecarLibrary?.id} initialLibraryName={sidecarLibrary?.name} onClose={() => setSidecarLibrary(undefined)} onCompleted={() => void load()}/>
    {libraries && (libraries.length ? <Stack spacing={1.5}>{libraries.map(library => {
      const missingFileCount = library.missingFileCount ?? library.missingCount
      const staleSecondaryCount = Math.max(0, missingFileCount - library.missingCount)
      const health = Math.round((library.movieCount - library.missingCount) / Math.max(1, library.movieCount) * 100)
      const remoteServerMode = isWebClient() || clientCapabilities().isRemoteServer
      const sourceLabel = library.sourceType === 'RemoteMount' ? '远程挂载' : remoteServerMode ? 'NAS 本地' : '本机本地'
      const online = library.availabilityStatus !== 'Offline'
      const activeScan = activeScans.find(task => task.libraryId === library.id)
      return <Card key={library.id}><CardContent>
        <Box sx={{ display: 'flex', justifyContent: 'space-between', alignItems: 'start', gap: { xs: 1, md: 2 }, mb: { xs: 1, md: 2 }, flexWrap: 'wrap' }}>
          <Box sx={{ display: 'flex', gap: { xs: 1, md: 1.5 }, alignItems: 'center' }}><Box sx={{ width: { xs: 34, md: 46 }, height: { xs: 34, md: 46 }, flexShrink: 0, borderRadius: 2, bgcolor: 'action.hover', display: 'grid', placeItems: 'center' }}><StorageRoundedIcon color="primary" sx={{ fontSize: { xs: 20, md: 24 } }}/></Box><Box sx={{ minWidth: 0 }}><Typography variant="h6" sx={{ fontWeight: { xs: 750, md: 800 } }}>{library.name}</Typography><Typography variant="body2" color="text.secondary">{library.libraryType === 'Standard' ? '标准影片库' : library.libraryType === 'Folder' ? '文件夹媒体库' : '普通媒体库'} · {sourceLabel} · {library.description || '媒体库'} · {library.movieCount} 部影片</Typography></Box></Box>
          <Stack direction="row" spacing={{ xs: 0.65, md: 1 }} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
            <StatusBadge tone={library.enabled ? 'success' : 'neutral'} label={library.enabled ? '已启用' : '已停用'}/>
            <StatusBadge tone={online ? 'success' : 'warning'} label={online ? '在线' : '离线'}/>
            <Button size="small" variant="outlined" onClick={() => navigate(`/media?libraryId=${library.id}&libraryName=${encodeURIComponent(library.name)}`)}>查看影片</Button>
            {!isMobile && library.libraryType !== 'Folder' && (
              <Tooltip title="只读导入原目录中的 MDCX / Emby NFO 与海报/背景图（不改源目录）">
                <span>
                  <Button size="small" variant="outlined" startIcon={<FolderCopyRoundedIcon/>} disabled={!library.enabled || busy} onClick={() => setSidecarLibrary({ id: library.id, name: library.name })}>
                    导入资料
                  </Button>
                </span>
              </Tooltip>
            )}
            {!isMobile && (library.missingCount > 0 || missingFileCount > 0) && (
              <Button size="small" variant="outlined" color="warning" startIcon={<DeleteSweepRoundedIcon/>} disabled={busy} onClick={() => setPurgeMissingLibrary({ id: library.id, name: library.name })}>清理缺失记录</Button>
            )}
            <Tooltip title="单库扫描、编辑与清理">
              <IconButton size="small" aria-label={`更多媒体库操作：${library.name}`} onClick={(event) => setCardMenu({ anchor: event.currentTarget, library })}>
                <MoreVertRoundedIcon fontSize="small"/>
              </IconButton>
            </Tooltip>
          </Stack>
        </Box>
        {activeScan && <Box sx={{ mb: 2 }}>
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', mb: .5 }}>
            <Typography variant="caption" color="primary.main" sx={{ fontWeight: 700 }}>
              正在扫描：{activeScan.stage || activeScan.name}{activeScan.totalItems > 0 ? `（${activeScan.completedItems}/${activeScan.totalItems}）` : ''}
            </Typography>
            <Button size="small" onClick={() => navigate('/tasks')}>查看任务</Button>
          </Stack>
          <LinearProgress variant={activeScan.progress > 0 ? 'determinate' : 'indeterminate'} value={Math.max(0, Math.min(100, activeScan.progress))}/>
        </Box>}
        {!online && <Alert severity="warning" sx={{ mb: 2 }}>{library.sourceType === 'RemoteMount' ? '远程媒体库上次扫描时不可访问' : 'NAS 本地目录上次扫描时不可访问'}，已跳过该次扫描；现有影片不会删除，已入库影片仍可播放。请重新扫描以更新状态。</Alert>}
        <HealthMeter
          label="文件可用率"
          value={health}
          detail={library.missingCount > 0 && staleSecondaryCount > 0
            ? `${library.missingCount} 部缺失 · ${staleSecondaryCount} 条失效副文件`
            : library.missingCount > 0
              ? `${library.missingCount} 个缺失`
              : staleSecondaryCount > 0
                ? `${staleSecondaryCount} 条失效副文件记录`
                : '0 个缺失'}
          tone={health > 95 && staleSecondaryCount === 0 ? 'success' : health > 80 ? 'warning' : 'error'}
        />
      </CardContent></Card>
    })}</Stack> : <EmptyState title="没有媒体库" description="新建媒体库并添加至少一个绝对路径来源文件夹，即可开始扫描。"/>)}
    <LibraryEditor editor={editor} editorError={editorError} busy={busy} fnosManaged={Boolean(runtimeStorage?.fnosManaged)} setEditor={(value) => { if (!value) setEditorError(''); setEditor(value) }} updateEditor={updateEditor} updateFolder={updateFolder} save={save}/>
    <Dialog open={Boolean(deleting)} onClose={busy ? undefined : () => setDeleting(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>删除媒体库定义</DialogTitle>
      {deleting && <DialogContent dividers><Alert severity="warning" sx={{ mb: 2 }}>将删除“{deleting.name}”及其 {deleting.folderCount} 个来源定义。</Alert><Stack spacing={1}>{deleting.warnings.map(warning => <Typography key={warning} variant="body2">• {warning}</Typography>)}</Stack></DialogContent>}
      <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}><Button onClick={() => setDeleting(undefined)} disabled={busy}>取消</Button><Button color="error" variant="contained" onClick={() => void confirmDelete()} disabled={busy}>{busy ? '删除中…' : '删除媒体库定义'}</Button></DialogActions>
    </Dialog>
    <MissingMoviesCleanupDialog
      open={Boolean(purgeMissingLibrary)}
      scope={purgeMissingLibrary ? { libraryId: purgeMissingLibrary.id, libraryName: purgeMissingLibrary.name } : undefined}
      onClose={() => setPurgeMissingLibrary(undefined)}
      onCompleted={(result) => {
        setPurgeMissingLibrary(undefined)
        setNotice(result.message)
        void load()
      }}
    />
    <Menu anchorEl={cardMenu?.anchor} open={Boolean(cardMenu)} onClose={() => setCardMenu(undefined)}>
      {cardMenu && [
        <MenuItem key="inc-scan" disabled={!cardMenu.library.enabled || scanning === cardMenu.library.id || Boolean(activeAllScan)} onClick={() => { const id = cardMenu.library.id; setCardMenu(undefined); void scan(id, false) }}>
          <ListItemIcon sx={{ minWidth: 32 }}><RefreshRoundedIcon fontSize="small"/></ListItemIcon>
          <ListItemText primary="单库增量扫描"/>
        </MenuItem>,
        <MenuItem key="full-scan" disabled={!cardMenu.library.enabled || scanning === cardMenu.library.id || Boolean(activeAllScan)} onClick={() => { const id = cardMenu.library.id; setCardMenu(undefined); void scan(id, true) }}>
          <ListItemIcon sx={{ minWidth: 32 }}><RefreshRoundedIcon fontSize="small"/></ListItemIcon>
          <ListItemText primary="单库全量扫描"/>
        </MenuItem>,
        ...(cardMenu.library.libraryType !== 'Folder' ? [
          <MenuItem key="import-sidecar" disabled={!cardMenu.library.enabled || busy} onClick={() => { const lib = cardMenu.library; setCardMenu(undefined); setSidecarLibrary({ id: lib.id, name: lib.name }) }}>
            <ListItemIcon sx={{ minWidth: 32 }}><FolderCopyRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary="导入资料"/>
          </MenuItem>,
        ] : []),
        <MenuItem key="purge-missing" disabled={(cardMenu.library.missingCount === 0 && (cardMenu.library.missingFileCount ?? cardMenu.library.missingCount) === 0) || busy} onClick={() => { const lib = cardMenu.library; setCardMenu(undefined); setPurgeMissingLibrary({ id: lib.id, name: lib.name }) }}>
          <ListItemIcon sx={{ minWidth: 32 }}><DeleteSweepRoundedIcon fontSize="small" color="warning"/></ListItemIcon>
          <ListItemText primary="清理缺失记录"/>
        </MenuItem>,
        <Divider key="div"/>,
        <MenuItem key="edit" onClick={() => { const lib = cardMenu.library; setCardMenu(undefined); openEdit(lib) }}>
          <ListItemIcon sx={{ minWidth: 32 }}><EditRoundedIcon fontSize="small"/></ListItemIcon>
          <ListItemText primary="编辑媒体库"/>
        </MenuItem>,
        <MenuItem key="delete" onClick={() => { const id = cardMenu.library.id; setCardMenu(undefined); void previewDelete(id) }}>
          <ListItemIcon sx={{ minWidth: 32 }}><DeleteOutlineRoundedIcon fontSize="small" color="error"/></ListItemIcon>
          <ListItemText primary="删除媒体库定义" sx={{ color: 'error.main' }}/>
        </MenuItem>,
      ]}
    </Menu>
  </WorkspacePage>
}

function normalizeLibraryInput(input: LibraryInput): LibraryInput {
  const name = input.name.trim()
  if (!name) throw new Error('媒体库名称不能为空。')
  const sourceFolders = input.folders.slice(0, maxSourceFolders)
  const folders = sourceFolders
    .map(folder => ({
      ...folder,
      enabled: true,
      scanMode: 'normal' as const,
      path: folder.path.trim(),
      excludePatterns: (folder.excludePatterns || []).map(pattern => pattern.trim()).filter(Boolean),
    }))
    .filter(folder => folder.path.length > 0)
  if (folders.length === 0) throw new Error('媒体库至少需要一个来源文件夹。')
  const seen = new Set<string>()
  for (const folder of folders) {
    const key = folder.path.replace(/[\\/]+$/g, '').toLocaleLowerCase()
    if (seen.has(key)) throw new Error(`来源文件夹重复：${folder.path}`)
    seen.add(key)
  }
  return { ...input, name, description: input.description?.trim(), folders }
}

function LibraryEditor({ editor, editorError, busy, fnosManaged, setEditor, updateEditor, updateFolder, save }: { editor?: { id?: number; value: LibraryInput }; editorError?: string; busy: boolean; fnosManaged?: boolean; setEditor: (value?: { id?: number; value: LibraryInput }) => void; updateEditor: (value: Partial<LibraryInput>) => void; updateFolder: (index: number, value: Partial<LibraryFolderInput>) => void; save: () => void }) {
  const webClient = isWebClient() || clientCapabilities().isRemoteServer
  const canInAppAuthorize = Boolean(fnosManaged && isWebClient())
  const mappingsVersion = useVisiblePathMappings()
  const [folderLabels, setFolderLabels] = useState<Record<number, string>>({})
  const [pickerError, setPickerError] = useState('')
  const [authorizing, setAuthorizing] = useState(false)
  const [authProgress, setAuthProgress] = useState('')
  const [directoryPicker, setDirectoryPicker] = useState<{ index?: number; listing: MediaDirectoryListing }>()
  const folderPathsKey = editor ? editor.value.folders.map(folder => folder.path).join('\0') : ''
  const editorFoldersRef = useRef(editor?.value.folders)
  editorFoldersRef.current = editor?.value.folders
  useEffect(() => {
    let active = true
    const folders = editorFoldersRef.current
    if (!folders) { setFolderLabels({}); return () => { active = false } }
    void Promise.all(folders.map(async (folder, index) => [index, folder.path ? await describeFolder(folder.path) : '尚未选择'] as const))
      .then(entries => { if (active) setFolderLabels(Object.fromEntries(entries)) })
    return () => { active = false }
  }, [folderPathsKey, mappingsVersion])
  const applySelectedFolder = (index: number | undefined, path: string, displayName: string) => {
    if (!editor) return
    if (index === undefined) {
      const newIndex = editor.value.folders.length
      setFolderLabels(current => ({ ...current, [newIndex]: displayName }))
      updateEditor({ folders: [...editor.value.folders, { ...blankFolder(), path }] })
    } else {
      setFolderLabels(current => ({ ...current, [index]: displayName }))
      updateFolder(index, { path })
    }
  }
  const authorizeFnosFolder = async (index?: number) => {
    if (!editor || authorizing) return
    if (index === undefined && editor.value.folders.length >= maxSourceFolders) {
      await appAlert({ title: '文件夹数量已达上限', message: '一个媒体库最多只能添加 3 个来源文件夹。' })
      return
    }
    setAuthorizing(true)
    setPickerError('')
    setAuthProgress('正在打开 fnOS 目录授权窗口…')
    try {
      const selected = await authorizeAndSelectFnosFolder({
        title: '授权媒体目录（推荐选择顶层媒体根文件夹）',
        onProgress: setAuthProgress,
      })
      if (!selected) {
        setAuthProgress('')
        return
      }
      setAuthProgress('')
      applySelectedFolder(index, selected.path, selected.displayName)
    } catch (reason) {
      setAuthProgress('')
      setPickerError((reason as Error).message)
    } finally {
      setAuthorizing(false)
    }
  }
  const chooseFolder = async (index?: number) => {
    if (!editor) return
    if (index === undefined && editor.value.folders.length >= maxSourceFolders) {
      await appAlert({ title: '文件夹数量已达上限', message: '一个媒体库最多只能添加 3 个来源文件夹。' })
      return
    }
    try {
      setPickerError('')
      if (webClient) {
        try {
          const listing = await bridge.mediaDirectories(NAS_MEDIA_ROOT)
          setDirectoryPicker({ index, listing })
          return
        } catch (reason) {
          if (isMediaDirectoryUnavailableError(reason)) {
            if (canInAppAuthorize) {
              await authorizeFnosFolder(index)
              return
            }
            setPickerError((reason as Error).message || '当前媒体目录尚未授权。请点击应用内「授权新媒体目录」或在 fnOS 应用设置 → 访问权限中勾选顶层媒体目录（系统约 10～20 秒自动同步挂载，无需手动重启应用）；标准 Docker 部署请检查 Compose 中的 /media-roots 挂载。')
            return
          }
          throw reason
        }
      }
      const selected = await selectFolder({ purpose: 'media-library', title: '选择媒体文件夹' })
      if (!selected) return
      applySelectedFolder(index, selected.path, selected.displayName)
    } catch (reason) {
      setPickerError((reason as Error).message)
    }
  }
  const selectCurrentDirectory = (selectedPath: string, name: string) => {
    if (!directoryPicker) return
    applySelectedFolder(directoryPicker.index, selectedPath, name)
    setDirectoryPicker(undefined)
  }
  return <>
  <Dialog open={Boolean(editor)} onClose={busy || authorizing ? undefined : () => setEditor(undefined)} fullWidth maxWidth="md">
    <DialogTitle>{editor?.id ? '编辑媒体库' : '新建媒体库'}</DialogTitle>
    {editor && <DialogContent dividers><Stack spacing={2}>
      {editorError && <Alert severity="error">{editorError}</Alert>}
      <TextField label="名称" value={editor.value.name} onChange={event => updateEditor({ name: event.target.value })} required fullWidth/>
      <TextField
        select
        label="媒体库类型"
        value={editor.value.libraryType}
        onChange={event => updateEditor({ libraryType: event.target.value as LibraryInput['libraryType'] })}
        required
        fullWidth
        helperText={editor.value.libraryType === 'Standard'
          ? '适用于有标准番号的影片（如日韩番号、FC2 等）。自动识别番号并在线刮削标题、演员、系列、标签、海报（Poster/Fanart）与 NFO，支持按番号去重、智能重命名、资料补全与离线修复。'
          : editor.value.libraryType === 'Folder'
            ? '主要用于国产福利姬合集、按人物/主题分文件夹打包的成套资源。保留原目录层级逐级浏览，不识别番号也不在线刮削海报；支持自动截图、独立挑选影片墙/详情封面、收藏、标签与评分。'
            : '适用于无标准番号、直接平铺浏览的散装视频（如国产单部、自拍、主播/网红或无番号单品）。不识别番号也不在线刮削海报，所有视频直接平铺在影片墙中；支持自动截图、独立挑选影片墙/详情封面、关联演员、标签、评分与无番号重命名。'}
      >
        <MenuItem value="Standard">标准影片库</MenuItem>
        <MenuItem value="Local">普通媒体库</MenuItem>
        <MenuItem value="Folder">文件夹媒体库</MenuItem>
      </TextField>
      <TextField select label="来源类型" value={editor.value.sourceType} onChange={event => updateEditor({ sourceType: event.target.value as LibraryInput['sourceType'] })} required fullWidth>
        <MenuItem value="LocalStorage">{webClient ? 'NAS 本地' : '本机本地'}</MenuItem>
        <MenuItem value="RemoteMount">远程挂载</MenuItem>
      </TextField>
      {editor.value.sourceType === 'RemoteMount' && <Alert severity="warning">远程挂载不可访问时会自动标记为离线并跳过扫描，现有影片、评分、收藏、自定义标签和元数据不会删除。</Alert>}
      <TextField label="说明" value={editor.value.description || ''} onChange={event => updateEditor({ description: event.target.value })} fullWidth/>
      <FormControlLabel control={<Checkbox checked={editor.value.enabled} onChange={event => updateEditor({ enabled: event.target.checked })}/>} label="启用媒体库"/>
      <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
        <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
          <Typography variant="h6">媒体文件夹</Typography>
          {webClient && <HelpTip title="Web / NAS 模式会浏览容器中已挂载的 /media-roots 目录；fnOS 推荐在应用内点击「授权新媒体目录」一次性授权顶层媒体根目录（自动同步挂载，无需手动重启应用），标准 Docker 请在 Compose 中挂载到 /media-roots/<名称>。" />}
        </Stack>
        {canInAppAuthorize && (
          <Button size="small" variant="outlined" disabled={authorizing} onClick={() => void authorizeFnosFolder(editor.value.folders.length === 1 && !editor.value.folders[0].path ? 0 : undefined)}>
            {authorizing ? '授权挂载中…' : '应用内授权新目录'}
          </Button>
        )}
      </Stack>
      {authorizing && (
        <Stack spacing={0.5}>
          <LinearProgress/>
          <Typography variant="caption" color="primary.main">{authProgress || '正在自动同步挂载到容器…'}</Typography>
        </Stack>
      )}
      {pickerError && <Alert severity="warning" action={canInAppAuthorize ? <Button size="small" color="inherit" disabled={authorizing} onClick={() => void authorizeFnosFolder(editor.value.folders.length === 1 && !editor.value.folders[0].path ? 0 : undefined)}>授权媒体目录</Button> : undefined}>{pickerError}</Alert>}
      {editor.value.folders.map((folder, index) => <Card key={index} variant="outlined" sx={{ p: 2 }}><Stack spacing={1.5}>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'minmax(0,1fr) 150px auto' }, gap: 1.5 }}>
          <TextField label="已选择" value={folderLabels[index] ?? (folder.path ? '正在读取位置…' : '尚未选择')} slotProps={{ input: { readOnly: true } }} required/>
          <Button variant="outlined" onClick={() => void chooseFolder(index)}>{folder.path ? '更换文件夹' : '选择文件夹'}</Button>
          <Tooltip title="删除来源"><span><IconButton aria-label="删除来源文件夹" color="error" disabled={editor.value.folders.length === 1} onClick={() => updateEditor({ folders: editor.value.folders.filter((_, folderIndex) => folderIndex !== index) })}><DeleteOutlineRoundedIcon/></IconButton></span></Tooltip>
        </Box>
        <Autocomplete multiple freeSolo options={[]} value={folder.excludePatterns} onChange={(_, value) => updateFolder(index, { excludePatterns: value })} renderInput={(params) => <TextField {...params} label="排除规则" helperText="例如 sample*、*.txt 或 trailers/*"/>}/>
        <FormControlLabel control={<Checkbox checked={folder.includeSubfolders} onChange={event => updateFolder(index, { includeSubfolders: event.target.checked })}/>} label="包含子目录"/>
      </Stack></Card>)}
      <Button variant="outlined" startIcon={<PlaylistAddRoundedIcon/>} disabled={editor.value.folders.length >= maxSourceFolders} onClick={() => void chooseFolder()}>添加来源</Button>
      {editor.value.folders.length >= maxSourceFolders && <Typography variant="caption" color="text.secondary">一个媒体库最多只能添加 3 个来源文件夹。</Typography>}
    </Stack></DialogContent>}
    <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}><Button onClick={() => setEditor(undefined)} disabled={busy}>取消</Button><Button variant="contained" onClick={() => void save()} disabled={busy}>{busy ? '保存中…' : '保存'}</Button></DialogActions>
  </Dialog>
  <AuthorizedDirectoryDialog open={Boolean(directoryPicker)} title="选择媒体文件夹" fnosManaged={fnosManaged} initialListing={directoryPicker?.listing} onClose={() => setDirectoryPicker(undefined)} onSelect={selectCurrentDirectory}/>
  </>
}
