import CheckCircleRoundedIcon from '@mui/icons-material/CheckCircleRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import ExpandLessRoundedIcon from '@mui/icons-material/ExpandLessRounded'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'
import OpenInNewRoundedIcon from '@mui/icons-material/OpenInNewRounded'
import { Alert, Box, Button, Card, CardContent, Checkbox, Chip, Collapse, Dialog, DialogActions, DialogContent, DialogTitle, MenuItem, Paper, Radio, Snackbar, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { EmptyState, StatCard, SurfaceSection } from '@/components/ProductComponents'
import { SmartImage } from '@/components/SmartImage'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge, isUserStateOrPlaybackPath, LMM_DATA_CHANGED_EVENT, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { movieThumbnailUrl, prefetchMovieImageTickets } from '@/services/imageResources'
import { formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'
import { formatBytes, pathBaseName } from '@/utils/format'
import type { DuplicateDeleteGroupCommand, DuplicateDeletePreview, DuplicateGroup, DuplicateMovie, DuplicateResults } from '@/types/media'

type DuplicateRule = 'all' | 'code' | 'path' | 'hash'

export default function OrganizerPage({ search = '', embedded = false }: { search?: string; embedded?: boolean }) {
  const location = useLocation()
  if (location.pathname === '/organizer') return <Navigate to="/data-center?tab=duplicates" replace/>
  return <DuplicateOrganizerView search={search} embedded={embedded}/>
}

export function DuplicateOrganizerView({ search = '', embedded = false }: { search?: string; embedded?: boolean }) {
  const navigate = useNavigate()
  const [rule, setRule] = useState<DuplicateRule>('all')
  const [data, setData] = useState<DuplicateResults>()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState('')
  const [expanded, setExpanded] = useState<Record<string, boolean>>({})
  const [selectedGroups, setSelectedGroups] = useState<string[]>([])
  const [keepByGroup, setKeepByGroup] = useState<Record<string, number>>({})
  const [deletePreview, setDeletePreview] = useState<DuplicateDeletePreview>()
  const [deletePlan, setDeletePlan] = useState<DuplicateDeleteGroupCommand[]>([])

  const loadSeqRef = useRef(0)
  const load = useCallback(() => {
    const seq = ++loadSeqRef.current
    setData(undefined)
    setError('')
    bridge.duplicates(rule).then((result) => {
      if (seq !== loadSeqRef.current) return
      void prefetchMovieImageTickets(result.groups.flatMap((group) => group.items.map((item) => item.movieId)))
      setData(result)
      setExpanded((current) => {
        const next = { ...current }
        for (const group of result.groups) next[groupKey(group)] ??= true
        return next
      })
      setKeepByGroup((current) => {
        const next = { ...current }
        for (const group of result.groups) {
          const key = groupKey(group)
          if (!next[key]) next[key] = group.items.find((item) => item.recommendation === '建议保留')?.movieId ?? group.items[0]?.movieId ?? 0
        }
        return next
      })
    }).catch((reason: Error) => { if (seq === loadSeqRef.current) setError(reason.message) })
  }, [rule])
  useEffect(() => {
    load()
    return () => { loadSeqRef.current += 1 }
  }, [load])
  useEffect(() => {
    const refresh = () => load()
    const onDataChanged = (event: Event) => {
      const path = (event as CustomEvent<{ path?: string }>).detail?.path ?? ''
      if (isUserStateOrPlaybackPath(path)) return
      load()
    }
    window.addEventListener(LMM_DELETION_CHANGED_EVENT, refresh)
    window.addEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    return () => {
      window.removeEventListener(LMM_DELETION_CHANGED_EVENT, refresh)
      window.removeEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    }
  }, [load])

  const groupsByKey = useMemo(() => new Map((data?.groups ?? []).map((group) => [groupKey(group), group])), [data])
  const visibleGroups = useMemo(() => filterDuplicateGroups(data?.groups ?? [], search), [data, search])
  const buildPlan = (keys = selectedGroups) => keys.map((key) => {
    const group = groupsByKey.get(key)
    return group ? { groupKey: key, keepMovieId: keepByGroup[key] ?? 0, candidateMovieIds: group.items.map((item) => item.movieId) } : undefined
  }).filter(Boolean) as DuplicateDeleteGroupCommand[]
  const previewDuplicateDelete = (keys = selectedGroups) => {
    const plan = buildPlan(keys)
    if (!plan.length) { setNotice('请选择至少一个重复组'); return }
    if (plan.some((item) => !item.keepMovieId)) { setNotice('每个重复组必须选择一个保留版本'); return }
    setBusy('duplicate-preview')
    bridge.previewDuplicateDelete(plan, 'permanent', true).then((preview) => {
      setDeletePlan(plan)
      setDeletePreview(preview)
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }
  const previewAllUnkept = () => {
    const keys = visibleGroups.map(groupKey)
    setSelectedGroups(keys)
    previewDuplicateDelete(keys)
  }
  const executeDuplicateDelete = () => {
    if (!deletePreview || busy) return
    setBusy('duplicate-execute')
    bridge.executeDuplicateDelete(deletePlan, 'permanent', true, deletePreview.confirmationToken, true, deletePreview.safeDelete.movieCount)
      .then((result) => {
        setNotice(result.message)
        setDeletePreview(undefined)
        setSelectedGroups([])
        load()
      }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }

  const stats = data && <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.5 }}>
    <StatCard label="重复组" value={data.totalGroups} icon={<ContentCopyRoundedIcon/>} tone={data.totalGroups ? 'warning.main' : 'success.main'}/>
    <StatCard label="涉及影片" value={data.totalMovies} icon={<ContentCopyRoundedIcon/>} tone={data.totalMovies ? 'warning.main' : 'success.main'}/>
    <StatCard label="编号" value={data.codeGroups} icon={<ContentCopyRoundedIcon/>}/>
    <StatCard label="文件" value={data.pathGroups} icon={<ContentCopyRoundedIcon/>}/>
    <StatCard label="Hash" value={data.hashGroups} icon={<ContentCopyRoundedIcon/>}/>
  </Box>
  const filters = <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', sm: 'center' }, flexWrap: 'wrap' }}>
    <TextField select size="small" label="重复规则" value={rule} onChange={event => setRule(event.target.value as DuplicateRule)} sx={{ width: { xs: '100%', sm: 190 } }}>
      <MenuItem value="all">全部真实规则</MenuItem>
      <MenuItem value="code">编号重复</MenuItem>
      <MenuItem value="path">文件重复</MenuItem>
      <MenuItem value="hash">Hash 重复</MenuItem>
    </TextField>
    {selectedGroups.length > 0 && <StatusBadge tone="info" label={`已纳入 ${selectedGroups.length} 组`}/>}
  </Stack>

  const duplicateBody = !data && !error ? <Typography color="text.secondary">正在读取重复影片…</Typography> : error ? <Alert severity="error">{error}</Alert> : data && (data.groups.length === 0 ? <EmptyState title="未发现重复影片" description="当前规则下没有重复编号、重复文件路径或重复 Hash。"/> :
    visibleGroups.length === 0 ? <EmptyState title="没有匹配的重复影片" description="当前搜索条件下没有匹配的番号、标题或路径。"/> :
    <Stack spacing={1.5}>{visibleGroups.map(group => {
      const key = groupKey(group)
      return <DuplicateGroupCard key={key} group={group} expanded={expanded[key] ?? true} keepId={keepByGroup[key] ?? 0} selectedForProcessing={selectedGroups.includes(key)}
        onProcessingChange={(checked) => setSelectedGroups((current) => checked ? uniqueStrings([...current, key]) : current.filter((item) => item !== key))}
        onKeepChange={(movieId) => setKeepByGroup((current) => ({ ...current, [key]: movieId }))}
        onExpandedChange={(open) => setExpanded((current) => ({ ...current, [key]: open }))}
        onOpen={(id) => navigate(`/movies/${id}`)}/>
    })}</Stack>)
  const duplicateActions = <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
    <Button size="small" variant="contained" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={!visibleGroups.length || Boolean(busy)} onClick={previewAllUnkept}>{search.trim() ? '删除当前筛选未保留' : '删除所有未保留影片'}</Button>
    <Button size="small" variant="outlined" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={selectedGroups.length === 0 || Boolean(busy)} onClick={() => previewDuplicateDelete()}>删除所选未保留</Button>
    <Button size="small" variant="outlined" disabled={Boolean(busy)} onClick={load}>重新扫描</Button>
  </Stack>
  return <>
    {embedded ? <SurfaceSection title="重复整理" description="按真实规则选择保留版本，确认后一次性删除其余候选。" action={duplicateActions}>
      <Stack spacing={1.5}>{stats}{filters}{duplicateBody}</Stack>
    </SurfaceSection> : <WorkspacePage title="重复影片" description="按真实规则选择每组保留版本，确认后一次性删除其余候选。"
      stats={stats} filters={filters} activeFilterCount={rule === 'all' ? 0 : 1} onClearFilters={() => setRule('all')}
      loading={!data && !error} error={error}
      primaryActions={[
        { key: 'delete-all-unkept', label: search.trim() ? '删除当前筛选未保留' : '删除所有未保留影片', icon: <DeleteOutlineRoundedIcon/>, variant: 'contained', color: 'error', disabled: !visibleGroups.length || Boolean(busy), onClick: previewAllUnkept },
        { key: 'preview-delete', label: '删除所选未保留', icon: <DeleteOutlineRoundedIcon/>, variant: 'outlined', color: 'error', disabled: selectedGroups.length === 0 || Boolean(busy), onClick: () => previewDuplicateDelete() },
        refreshAction(load, '重新扫描')
      ]}>{duplicateBody}</WorkspacePage>}
    <DuplicateDeleteDialog preview={deletePreview} busy={Boolean(busy)} onClose={() => setDeletePreview(undefined)} onExecute={executeDuplicateDelete}/>
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </>
}

function DuplicateGroupCard({ group, expanded, keepId, selectedForProcessing, onProcessingChange, onKeepChange, onExpandedChange, onOpen }: {
  group: DuplicateGroup
  expanded: boolean
  keepId: number
  selectedForProcessing: boolean
  onProcessingChange: (checked: boolean) => void
  onKeepChange: (movieId: number) => void
  onExpandedChange: (open: boolean) => void
  onOpen: (id: number) => void
}) {
  const recommended = group.items.find((item) => item.recommendation === '建议保留')
  return <Card variant="outlined" sx={{ borderRadius: 2 }}>
    <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap', minWidth: 0 }}>
          <Checkbox checked={selectedForProcessing} onChange={(event) => onProcessingChange(event.target.checked)} slotProps={{ input: { 'aria-label': `纳入处理 ${group.key}` } }}/>
          <StatusBadge label={duplicateReasonLabel(group.rule)} tone={group.rule === 'hash' ? 'warning' : 'info'}/>
          <Typography sx={{ fontWeight: 900, overflowWrap: 'anywhere' }}>{group.key}</Typography>
          <StatusBadge label={`${group.count} 部`} tone="neutral"/>
          {keepId > 0 && <StatusBadge label={`保留 ID ${keepId}`} tone="success"/>}
        </Stack>
        <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
          <Button size="small" variant="outlined" onClick={() => onExpandedChange(!expanded)} startIcon={expanded ? <ExpandLessRoundedIcon/> : <ExpandMoreRoundedIcon/>}>{expanded ? '收起' : '展开'}</Button>
          <Button size="small" variant="outlined" onClick={() => onProcessingChange(true)}>纳入处理</Button>
          <Button size="small" color="inherit" variant="outlined" disabled={!selectedForProcessing} onClick={() => onProcessingChange(false)}>取消</Button>
        </Stack>
      </Stack>
      {recommended && <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', mt: .75 }}>
        <Chip size="small" icon={<CheckCircleRoundedIcon/>} color="info" label={`建议保留：${recommended.code || recommended.title || `ID ${recommended.movieId}`}`}/>
        {recommended.recommendationReasons.map((reason) => <Chip key={reason} size="small" variant="outlined" label={`✓ ${reason}`}/>)}
      </Stack>}
      <Collapse in={expanded} unmountOnExit>
        <Stack spacing={1} sx={{ mt: 1.25 }}>{group.items.map((item) => <DuplicateMovieRow key={item.movieId} item={item} rule={group.rule} keep={keepId === item.movieId}
          onKeep={() => onKeepChange(item.movieId)} onOpen={() => onOpen(item.movieId)}/>)}</Stack>
      </Collapse>
    </CardContent>
  </Card>
}

function editionChipColor(part: string): 'success' | 'secondary' | 'info' | 'default' {
  if (part === '无码') return 'success'
  if (part === 'AI-破解') return 'secondary'
  if (part === '字幕') return 'info'
  return 'default'
}

function DuplicateMovieRow({ item, rule, keep, onKeep, onOpen }: { item: DuplicateMovie; rule: DuplicateGroup['rule']; keep: boolean; onKeep: () => void; onOpen: () => void }) {
  useVisiblePathMappings()
  const editionParts = (item.edition || '').split('·').map((part) => part.trim()).filter(Boolean)
  const visiblePath = item.filePath ? formatVisiblePath(item.filePath) : '无文件路径'
  return <Paper variant="outlined" sx={{ p: 1, borderRadius: 2, bgcolor: keep ? 'action.selected' : 'background.paper' }}>
    <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'auto 76px minmax(0,1fr)', md: 'auto 88px minmax(210px,1.1fr) minmax(220px,1fr) minmax(260px,1.2fr) auto' }, gap: 1.25, alignItems: 'center' }}>
      <Radio checked={keep} onChange={onKeep} slotProps={{ input: { 'aria-label': `保留 ${item.code || item.title || item.movieId}` } }}/>
      <DuplicatePoster movieId={item.movieId} title={item.title || item.code}/>
      <Stack sx={{ minWidth: 0 }} spacing={.35}>
        <Typography sx={{ fontWeight: 900 }} noWrap>{item.title || '未命名影片'}</Typography>
        <Stack direction="row" spacing={.5} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Typography variant="body2" color="text.secondary" noWrap>{item.code || `ID ${item.movieId}`}</Typography>
          {editionParts.map((part) => <Chip key={part} size="small" variant="outlined" color={editionChipColor(part)} label={part}/>)}
        </Stack>
        <Typography variant="caption" color="text.secondary" noWrap>{item.fileName || pathBaseName(item.filePath) || '无文件名'}</Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ display: { xs: 'flex', md: 'none' }, flexWrap: 'wrap' }}>
          <Typography variant="caption" color="text.secondary">{formatBytes(item.fileSize, { decimals: 1 })}</Typography>
          <Typography variant="caption" color="text.secondary">{resolutionText(item.resolutionWidth, item.resolutionHeight)}</Typography>
          <Typography variant="caption" color="text.secondary">{ratingText(item)}</Typography>
          {item.favorite && <Typography variant="caption" color="warning.main">已收藏</Typography>}
          <Typography variant="caption" color="text.secondary" noWrap>{item.libraryName || item.sourceType || '未归属'}</Typography>
        </Stack>
      </Stack>
      <Stack sx={{ minWidth: 0, display: { xs: 'none', md: 'flex' } }}>
        <Typography variant="body2">大小：{formatBytes(item.fileSize, { decimals: 1 })}</Typography>
        <Typography variant="body2">分辨率：{resolutionText(item.resolutionWidth, item.resolutionHeight)}</Typography>
        <Typography variant="body2">评分：{ratingText(item)}</Typography>
        <Typography variant="body2">收藏：{item.favorite ? '是' : '否'}</Typography>
      </Stack>
      <Stack sx={{ minWidth: 0, display: { xs: 'none', md: 'flex' } }}>
        <Typography variant="body2" noWrap>媒体库：{item.libraryName || item.sourceType || '未归属'}</Typography>
        <Tooltip title={visiblePath}><Typography variant="body2" color="text.secondary" noWrap>路径：{visiblePath}</Typography></Tooltip>
        <Typography variant="body2" color="text.secondary">重复原因：{duplicateReasonLabel(rule)}</Typography>
      </Stack>
      <Button size="small" variant="outlined" startIcon={<OpenInNewRoundedIcon/>} onClick={onOpen} sx={{ gridColumn: { xs: '2 / 4', md: 'auto' }, justifySelf: { xs: 'start', md: 'end' } }}>详情</Button>
    </Box>
  </Paper>
}

function DuplicateDeleteDialog({ preview, busy, onClose, onExecute }: {
  preview?: DuplicateDeletePreview
  busy: boolean
  onClose: () => void
  onExecute: () => void
}) {
  const safe = preview?.safeDelete
  const canExecute = Boolean(preview?.canExecute && safe)
  const videoFiles = safe?.items.flatMap((item) => item.files.filter((file) => file.kind === 'Video')) ?? []
  const willDeleteVideoCount = videoFiles.filter((file) => file.willDelete).length
  const sharedVideoCount = videoFiles.filter((file) => !file.willDelete && file.status === 'Shared').length
  const dbOnlySharedMode = sharedVideoCount > 0 && willDeleteVideoCount === 0
  return <Dialog open={Boolean(preview)} onClose={busy ? undefined : onClose} maxWidth="md" fullWidth>
    <DialogTitle>{dbOnlySharedMode ? '确认合并并清理多余重复记录' : '确认删除重复影片'}</DialogTitle>
    <DialogContent dividers>
      {preview && safe && <Stack spacing={1.5}>
        <Alert severity={!preview.canExecute ? 'error' : dbOnlySharedMode ? 'info' : 'warning'}>
          {dbOnlySharedMode
            ? `同路径重复去重（${safe.movieCount} 条多余记录，${sharedVideoCount} 个共享视频路径）：不会删除物理视频文件，仅清理多余资料库记录，并将收藏、评分、标签和播放记录合并到每组保留影片。`
            : sharedVideoCount > 0
              ? `将永久删除 ${willDeleteVideoCount} 个独立视频文件并清理 ${safe.movieCount} 条未保留影片记录；其中 ${sharedVideoCount} 个与保留影片共享路径的视频不会删除物理视频文件，仅清理多余资料库记录。`
              : `将一次性删除 ${safe.movieCount} 部未保留影片及其视频文件。每组保留项不会删除，收藏、评分、标签和播放记录会按现有规则合并。此操作不可恢复。`}
        </Alert>
        {preview.blockers.map((blocker) => <Alert key={blocker} severity="error">{blocker}</Alert>)}
        <Typography variant="body2" color="text.secondary">
          {dbOnlySharedMode
            ? `已检查 ${preview.merges.length} 个重复组。磁盘原视频文件会完整保留；点击确认后在同一事务中合并用户数据并清理多余记录。`
            : `已检查 ${preview.merges.length} 个重复组。点击确认后会在任务中心一次性执行，不需要分批操作。`}
        </Typography>
      </Stack>}
    </DialogContent>
    <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}>
      <Button onClick={onClose} disabled={busy}>取消</Button>
      <Button color={dbOnlySharedMode ? 'primary' : 'error'} variant="contained" disabled={!canExecute || busy} onClick={onExecute}>
        {dbOnlySharedMode ? '确认合并并清理多余记录' : '确认删除全部未保留影片'}
      </Button>
    </DialogActions>
  </Dialog>
}

function DuplicatePoster({ movieId, title }: { movieId: number; title: string }) {
  const [failed, setFailed] = useState(false)
  const src = movieThumbnailUrl(movieId)
  return <Box sx={{ width: 64, aspectRatio: '2 / 3', borderRadius: 1.25, overflow: 'hidden', bgcolor: 'action.hover', display: 'grid', placeItems: 'center' }}>
    {failed ? <Typography variant="caption" color="text.disabled">暂无海报</Typography> : <SmartImage src={src} alt={title} onError={() => setFailed(true)}/>}
  </Box>
}

function duplicateReasonLabel(rule: DuplicateGroup['rule']) {
  if (rule === 'code') return '编号重复'
  if (rule === 'path') return '文件重复'
  if (rule === 'hash') return 'Hash 重复'
  return '数据库重复'
}
function groupKey(group: DuplicateGroup) { return `${group.rule}:${group.key}` }
function filterDuplicateGroups(groups: DuplicateGroup[], search: string) {
  const query = search.trim().toLowerCase()
  if (!query) return groups
  return groups.map((group) => ({
    ...group,
    items: group.items.filter((item) => `${group.key} ${item.code} ${item.title} ${item.fileName} ${item.filePath}`.toLowerCase().includes(query))
  })).filter((group) => group.key.toLowerCase().includes(query) || group.items.length > 0)
}
function uniqueStrings(values: string[]) { return [...new Set(values)] }
function resolutionText(width: number, height: number) { return width > 0 && height > 0 ? `${width}x${height}` : '未知' }
function ratingText(item: DuplicateMovie) { return item.userRatingSet ? `${item.userRating.toFixed(1)} / 5` : '未评分' }
