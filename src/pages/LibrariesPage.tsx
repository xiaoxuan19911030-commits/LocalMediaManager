import AddRoundedIcon from '@mui/icons-material/AddRounded'
import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import PlaylistAddRoundedIcon from '@mui/icons-material/PlaylistAddRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import StorageRoundedIcon from '@mui/icons-material/StorageRounded'
import WarningAmberRoundedIcon from '@mui/icons-material/WarningAmberRounded'
import { Alert, Autocomplete, Box, Button, Card, CardContent, Checkbox, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, IconButton, LinearProgress, List, ListItemButton, ListItemIcon, ListItemText, MenuItem, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { EmptyState, HealthMeter, StatCard } from '@/components/ProductComponents'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import { serialPoll } from '@/services/serialPoll'
import { isWebClient } from '@/services/clientPlatform'
import { describeFolder, selectFolder } from '@/services/pathPicker'
import { isMediaDirectoryUnavailableError, NAS_MEDIA_ROOT, normalizeNasMediaPath } from '@/services/mediaLibraryDirectory'
import type { LibraryDeletePreview, LibraryFolderInput, LibraryInput, LibraryMissingCleanupPreview, MediaLibrary, TaskItem } from '@/types/media'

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
  const [cleaningMissing, setCleaningMissing] = useState<LibraryMissingCleanupPreview>()
  const [busy, setBusy] = useState(false)
  const [scanning, setScanning] = useState<number>()
  const [activeScans, setActiveScans] = useState<TaskItem[]>([])
  const hadActiveScansRef = useRef(false)

  const load = useCallback(() => { setError(''); return bridge.libraries().then(setLibraries).catch((reason: Error) => setError(reason.message)) }, [])
  useEffect(() => { void load() }, [load])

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
    missing: libraries?.reduce((sum, item) => sum + item.missingCount, 0) ?? 0,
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
  const previewDelete = async (libraryId: number) => { setError(''); try { setDeleting(await bridge.previewDeleteLibrary(libraryId)) } catch (reason) { setError((reason as Error).message) } }
  const confirmDelete = async () => {
    if (!deleting) return
    setBusy(true); setError('')
    try { const result = await bridge.deleteLibrary(deleting.libraryId, deleting.confirmationToken); setNotice(result.message); setDeleting(undefined); await load() }
    catch (reason) { setError((reason as Error).message) }
    finally { setBusy(false) }
  }
  const previewMissingCleanup = async (libraryId: number) => {
    setError('')
    try { setCleaningMissing(await bridge.previewLibraryMissingCleanup(libraryId)) }
    catch (reason) { setError((reason as Error).message) }
  }
  const confirmMissingCleanup = async () => {
    if (!cleaningMissing) return
    setBusy(true); setError(''); setNotice('')
    try {
      const result = await bridge.cleanupLibraryMissing(cleaningMissing.libraryId, cleaningMissing.confirmationToken)
      setNotice(result.message); setCleaningMissing(undefined); await load()
    }
    catch (reason) { setError((reason as Error).message) }
    finally { setBusy(false) }
  }

  const stats = libraries && <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(190px,1fr))', gap: 1.5 }}>
    <StatCard label="媒体库" value={libraries.length} icon={<StorageRoundedIcon/>}/>
    <StatCard label="去重影片" value={totals.movies} icon={<StorageRoundedIcon/>} tone="success.main"/>
    <StatCard label="文件缺失" value={totals.missing} icon={<WarningAmberRoundedIcon/>} tone="warning.main"/>
  </Box>

  return <WorkspacePage headerMaxWidth={false} title="媒体库" description="管理媒体库状态，并通过任务中心执行增量或全量扫描。" stats={stats} loading={!libraries && !error} error={error}
    primaryActions={[{ key: 'new', label: '新建媒体库', icon: <AddRoundedIcon/>, variant: 'contained', onClick: () => { setEditorError(''); setEditor({ value: blankLibrary() }) } }, refreshAction(() => void load())]}>
    {notice && <Alert severity="success" onClose={() => setNotice('')} sx={{ mb: 2 }}>{notice}</Alert>}
    {libraries && (libraries.length ? <Stack spacing={1.5}>{libraries.map(library => {
      const health = Math.round((library.movieCount - library.missingCount) / Math.max(1, library.movieCount) * 100)
      const sourceLabel = library.sourceType === 'RemoteMount' ? '远程挂载' : isWebClient() ? 'NAS 本地' : '本机本地'
      const online = library.availabilityStatus !== 'Offline'
      const activeScan = activeScans.find(task => task.name.includes(library.name))
      const scanBusy = scanning === library.id || Boolean(activeScan)
      return <Card key={library.id}><CardContent>
        <Box sx={{ display: 'flex', justifyContent: 'space-between', alignItems: 'start', gap: 2, mb: 2, flexWrap: 'wrap' }}>
          <Box sx={{ display: 'flex', gap: 1.5 }}><Box sx={{ width: 46, height: 46, borderRadius: 2.25, bgcolor: 'action.hover', display: 'grid', placeItems: 'center' }}><StorageRoundedIcon color="primary"/></Box><Box><Typography variant="h6" sx={{ fontWeight: 800 }}>{library.name}</Typography><Typography variant="body2" color="text.secondary">{library.libraryType === 'Standard' ? '标准影片库' : library.libraryType === 'Folder' ? '文件夹媒体库' : '普通媒体库'} · {sourceLabel} · {library.description || '媒体库'} · {library.movieCount} 部影片</Typography></Box></Box>
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
            <StatusBadge tone={library.enabled ? 'success' : 'neutral'} label={library.enabled ? '已启用' : '已停用'}/>
            <StatusBadge tone={online ? 'success' : 'warning'} label={online ? '在线' : '离线'}/>
            <Button size="small" variant="outlined" onClick={() => navigate(`/media?libraryId=${library.id}&libraryName=${encodeURIComponent(library.name)}`)}>查看影片</Button>
            <Tooltip title="仅扫描新增与变更文件（速度更快）"><span><Button size="small" variant="contained" startIcon={<RefreshRoundedIcon/>} disabled={!library.enabled || scanBusy} onClick={() => void scan(library.id, false)}>{activeScan ? '扫描中…' : '增量扫描'}</Button></span></Tooltip>
            <Tooltip title="重新校验所有文件与缺失状态"><span><Button size="small" variant="outlined" disabled={!library.enabled || scanBusy} onClick={() => void scan(library.id, true)}>全量扫描</Button></span></Tooltip>
            <Button size="small" variant="outlined" color="warning" startIcon={<DeleteSweepRoundedIcon/>} disabled={library.missingCount === 0 || busy} onClick={() => void previewMissingCleanup(library.id)}>清理缺失记录</Button>
            <Tooltip title="编辑媒体库"><IconButton aria-label="编辑媒体库" onClick={() => openEdit(library)}><EditRoundedIcon/></IconButton></Tooltip>
            <Tooltip title="删除媒体库定义"><IconButton aria-label="删除媒体库定义" color="error" onClick={() => void previewDelete(library.id)}><DeleteOutlineRoundedIcon/></IconButton></Tooltip>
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
        <HealthMeter label="文件可用率" value={health} detail={`${library.missingCount} 个缺失`} tone={health > 95 ? 'success' : health > 80 ? 'warning' : 'error'}/>
      </CardContent></Card>
    })}</Stack> : <EmptyState title="没有媒体库" description="新建媒体库并添加至少一个绝对路径来源文件夹，即可开始扫描。"/>)}
    <LibraryEditor editor={editor} editorError={editorError} busy={busy} setEditor={(value) => { if (!value) setEditorError(''); setEditor(value) }} updateEditor={updateEditor} updateFolder={updateFolder} save={save}/>
    <Dialog open={Boolean(deleting)} onClose={busy ? undefined : () => setDeleting(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>删除媒体库定义</DialogTitle>
      {deleting && <DialogContent dividers><Alert severity="warning" sx={{ mb: 2 }}>将删除“{deleting.name}”及其 {deleting.folderCount} 个来源定义。</Alert><Stack spacing={1}>{deleting.warnings.map(warning => <Typography key={warning} variant="body2">• {warning}</Typography>)}</Stack></DialogContent>}
      <DialogActions><Button onClick={() => setDeleting(undefined)} disabled={busy}>取消</Button><Button color="error" variant="contained" onClick={() => void confirmDelete()} disabled={busy}>{busy ? '删除中…' : '删除媒体库定义'}</Button></DialogActions>
    </Dialog>
    <Dialog open={Boolean(cleaningMissing)} onClose={busy ? undefined : () => setCleaningMissing(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>清理缺失文件记录</DialogTitle>
      {cleaningMissing && <DialogContent dividers>
        <Alert severity="warning" sx={{ mb: 2 }}>“{cleaningMissing.name}”中有 {cleaningMissing.missingFileCount} 条缺失文件记录，涉及 {cleaningMissing.affectedMovies} 部影片。</Alert>
        <Stack spacing={1}>{cleaningMissing.warnings.map(warning => <Typography key={warning} variant="body2">• {warning}</Typography>)}</Stack>
      </DialogContent>}
      <DialogActions>
        <Button onClick={() => setCleaningMissing(undefined)} disabled={busy}>取消</Button>
        <Button color="error" variant="contained" onClick={() => void confirmMissingCleanup()} disabled={busy || !cleaningMissing?.missingFileCount}>{busy ? '清理中…' : '确认清理记录'}</Button>
      </DialogActions>
    </Dialog>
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

function LibraryEditor({ editor, editorError, busy, setEditor, updateEditor, updateFolder, save }: { editor?: { id?: number; value: LibraryInput }; editorError?: string; busy: boolean; setEditor: (value?: { id?: number; value: LibraryInput }) => void; updateEditor: (value: Partial<LibraryInput>) => void; updateFolder: (index: number, value: Partial<LibraryFolderInput>) => void; save: () => void }) {
  const webClient = isWebClient()
  const [folderLabels, setFolderLabels] = useState<Record<number, string>>({})
  const [pickerError, setPickerError] = useState('')
  const [directoryPicker, setDirectoryPicker] = useState<{ index?: number; path: string; name: string; directories: { name: string; path: string }[]; loading: boolean; error?: string }>()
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
  }, [folderPathsKey])
  const chooseFolder = async (index?: number) => {
    if (!editor) return
    if (index === undefined && editor.value.folders.length >= maxSourceFolders) {
      window.alert('一个媒体库最多只能添加 3 个来源文件夹。')
      return
    }
    try {
      setPickerError('')
      if (webClient) {
        try {
          const listing = await bridge.mediaDirectories(NAS_MEDIA_ROOT)
          setDirectoryPicker({ index, path: listing.path, name: listing.name, directories: listing.directories, loading: false })
          return
        } catch (reason) {
          if (isMediaDirectoryUnavailableError(reason)) {
            setPickerError('媒体目录未授权，请先到 fnOS 应用设置中授权媒体目录。')
            return
          }
          throw reason
        }
      }
      const selected = await selectFolder({ purpose: 'media-library', title: '选择媒体文件夹' })
      if (!selected) return
      if (index === undefined) {
        const newIndex = editor.value.folders.length
        setFolderLabels(current => ({ ...current, [newIndex]: selected.displayName }))
        updateEditor({ folders: [...editor.value.folders, { ...blankFolder(), path: selected.path }] })
      } else {
        setFolderLabels(current => ({ ...current, [index]: selected.displayName }))
        updateFolder(index, { path: selected.path })
      }
    } catch (reason) {
      setPickerError((reason as Error).message)
    }
  }
  const browseDirectory = async (path: string) => {
    try {
      const normalized = normalizeNasMediaPath(path)
      const listing = await bridge.mediaDirectories(normalized)
      setDirectoryPicker(current => current ? { ...current, path: listing.path, name: listing.name, directories: listing.directories, loading: false, error: undefined } : current)
    } catch (reason) {
      setDirectoryPicker(current => current ? { ...current, loading: false, error: (reason as Error).message } : current)
    }
  }
  const selectCurrentDirectory = () => {
    if (!directoryPicker) return
    const selectedPath = normalizeNasMediaPath(directoryPicker.path)
    const index = directoryPicker.index
    if (index === undefined) {
      const newIndex = editor?.value.folders.length ?? 0
      setFolderLabels(current => ({ ...current, [newIndex]: directoryPicker.name }))
      updateEditor({ folders: [...(editor?.value.folders ?? []), { ...blankFolder(), path: selectedPath }] })
    } else {
      setFolderLabels(current => ({ ...current, [index]: directoryPicker.name }))
      updateFolder(index, { path: selectedPath })
    }
    setDirectoryPicker(undefined)
  }
  return <>
  <Dialog open={Boolean(editor)} onClose={busy ? undefined : () => setEditor(undefined)} fullWidth maxWidth="md">
    <DialogTitle>{editor?.id ? '编辑媒体库' : '新建媒体库'}</DialogTitle>
    {editor && <DialogContent dividers><Stack spacing={2}>
      {editorError && <Alert severity="error">{editorError}</Alert>}
      <TextField label="名称" value={editor.value.name} onChange={event => updateEditor({ name: event.target.value })} required fullWidth/>
      <TextField select label="媒体库类型" value={editor.value.libraryType} onChange={event => updateEditor({ libraryType: event.target.value as LibraryInput['libraryType'] })} required fullWidth>
        <MenuItem value="Standard">标准影片库</MenuItem>
        <MenuItem value="Local">普通媒体库</MenuItem>
        <MenuItem value="Folder">文件夹媒体库</MenuItem>
      </TextField>
      <TextField select label="来源类型" value={editor.value.sourceType} onChange={event => updateEditor({ sourceType: event.target.value as LibraryInput['sourceType'] })} required fullWidth>
        <MenuItem value="LocalStorage">{webClient ? 'NAS 本地' : '本机本地'}</MenuItem>
        <MenuItem value="RemoteMount">远程挂载</MenuItem>
      </TextField>
      {editor.value.sourceType === 'RemoteMount' && <Alert severity="warning">远程挂载不可访问时会自动标记为离线并跳过扫描，现有影片、评分、收藏、自定义标签和元数据不会删除。</Alert>}
      <Alert severity="info">{editor.value.libraryType === 'Standard'
        ? '适用于具有标准番号的影片。支持自动识别番号，并通过已启用且可用的元数据来源获取标题、演员、标签、封面、预览图和其他资料。'
        : editor.value.libraryType === 'Folder'
          ? '按真实目录层级浏览文件夹和其中的影片，不识别番号、不参与元数据同步和缺失资料统计。'
          : '适用于国产、欧美、自拍、短视频及其他没有标准番号的本地视频。不进行番号同步，支持本地封面、标签、收藏、评分、分类和智能搜索；自动视频截图入口已预留。'}</Alert>
      <TextField label="说明" value={editor.value.description || ''} onChange={event => updateEditor({ description: event.target.value })} fullWidth/>
      <FormControlLabel control={<Checkbox checked={editor.value.enabled} onChange={event => updateEditor({ enabled: event.target.checked })}/>} label="启用媒体库"/>
      <Typography variant="h6">媒体文件夹</Typography>
      {webClient && !editor.value.folders.some(folder => folder.path) && <Alert severity="info">应用会优先浏览已授权的 /media；仅在媒体挂载不可用时调用 fnOS 授权选择器。</Alert>}
      {pickerError && <Alert severity="warning">{pickerError}</Alert>}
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
      {editor.value.folders.length >= maxSourceFolders && <Alert severity="info">一个媒体库最多只能添加 3 个来源文件夹。</Alert>}
    </Stack></DialogContent>}
    <DialogActions><Button onClick={() => setEditor(undefined)} disabled={busy}>取消</Button><Button variant="contained" onClick={() => void save()} disabled={busy}>{busy ? '保存中…' : '保存'}</Button></DialogActions>
  </Dialog>
  <Dialog open={Boolean(directoryPicker)} onClose={() => setDirectoryPicker(undefined)} fullWidth maxWidth="sm">
    <DialogTitle>选择媒体文件夹</DialogTitle>
    {directoryPicker && <DialogContent dividers>
      <Stack spacing={1.5}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <IconButton aria-label="返回上一级" disabled={directoryPicker.path === NAS_MEDIA_ROOT || directoryPicker.loading} onClick={() => {
            const parent = directoryPicker.path === NAS_MEDIA_ROOT ? NAS_MEDIA_ROOT : directoryPicker.path.split('/').slice(0, -1).join('/') || NAS_MEDIA_ROOT
            void browseDirectory(parent)
          }}><ArrowBackRoundedIcon/></IconButton>
          <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>{directoryPicker.name}</Typography>
          {directoryPicker.loading && <CircularProgress size={18}/>}
        </Stack>
        {directoryPicker.error && <Alert severity="error">{directoryPicker.error}</Alert>}
        {!directoryPicker.loading && !directoryPicker.error && directoryPicker.directories.length === 0 && <Alert severity="info">此文件夹下没有子目录，但仍可以选择当前文件夹。</Alert>}
        <List disablePadding>
          {directoryPicker.directories.map(directory => <ListItemButton key={directory.path} onClick={() => { setDirectoryPicker(current => current ? { ...current, loading: true, error: undefined } : current); void browseDirectory(directory.path) }}>
            <ListItemIcon><FolderRoundedIcon color="primary"/></ListItemIcon>
            <ListItemText primary={directory.name}/>
          </ListItemButton>)}
        </List>
      </Stack>
    </DialogContent>}
    <DialogActions><Button onClick={() => setDirectoryPicker(undefined)}>取消</Button><Button variant="contained" onClick={selectCurrentDirectory} disabled={!directoryPicker || directoryPicker.loading || Boolean(directoryPicker.error)}>选择此文件夹</Button></DialogActions>
  </Dialog>
  </>
}
