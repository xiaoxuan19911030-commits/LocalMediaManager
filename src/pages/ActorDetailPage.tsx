import AddAPhotoRoundedIcon from '@mui/icons-material/AddAPhotoRounded'
import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import AutoFixHighRoundedIcon from '@mui/icons-material/AutoFixHighRounded'
import BadgeRoundedIcon from '@mui/icons-material/BadgeRounded'
import CakeRoundedIcon from '@mui/icons-material/CakeRounded'
import CollectionsRoundedIcon from '@mui/icons-material/CollectionsRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import ExpandLessRoundedIcon from '@mui/icons-material/ExpandLessRounded'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'
import FitnessCenterRoundedIcon from '@mui/icons-material/FitnessCenterRounded'
import LinkRoundedIcon from '@mui/icons-material/LinkRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import MoreVertRoundedIcon from '@mui/icons-material/MoreVertRounded'
import PlaceRoundedIcon from '@mui/icons-material/PlaceRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Checkbox, CircularProgress, Collapse, Dialog, DialogActions, DialogContent, DialogTitle, Divider, FormControlLabel, IconButton, List, ListItemButton, ListItemIcon, ListItemText, Menu, MenuItem, Paper, Snackbar, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { MovieWall } from '@/components/workspace/MovieWall'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { SmartImage } from '@/components/SmartImage'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { useMobileLayout } from '@/hooks/useMobileLayout'
import { bridge } from '@/services/bridge'
import { chooseAndReplaceActorAvatar } from '@/services/imageReplacement'
import { actorAvatarUrl, invalidateActorAvatar, invalidateImageResource, prefetchMovieImageTickets } from '@/services/imageResources'
import type { ActorDetail, ActorProfileCandidate, MediaItem } from '@/types/media'

const genderText = (value?: number) => value === 1 ? '男' : value === 2 ? '女' : value === 0 ? '未知' : '暂无'
const normalizeActorKey = (value: string) => value.normalize('NFKC').trim().toLocaleLowerCase().replace(/[\s_.\-·'’]+/g, '')
const cleanAliasesForDisplay = (name?: string, alias?: string) => {
  if (!alias?.trim()) return ''
  const primaryKey = name ? normalizeActorKey(name) : ''
  const seen = new Set<string>()
  const result: string[] = []
  for (const part of alias.split(/[,，/／]/).map(s => s.trim()).filter(Boolean)) {
    const key = normalizeActorKey(part)
    if (!key || (primaryKey && key === primaryKey) || seen.has(key)) continue
    seen.add(key)
    result.push(part)
  }
  return result.join(', ')
}

function ActorEditDialog({
  actor,
  open,
  onClose,
  onSaved,
  onError,
}: {
  actor?: ActorDetail
  open: boolean
  onClose: () => void
  onSaved: (updated: ActorDetail, linkedMessage?: string, linkedCount?: number) => void
  onError: (message: string) => void
}) {
  const [editName, setEditName] = useState('')
  const [editAlias, setEditAlias] = useState('')
  const [editGender, setEditGender] = useState('')
  const [editBirthDate, setEditBirthDate] = useState('')
  const [editDescription, setEditDescription] = useState('')
  const [autoLinkMatched, setAutoLinkMatched] = useState(false)
  const [savingEdit, setSavingEdit] = useState(false)

  useEffect(() => {
    if (!open || !actor) return
    setEditName(actor.name)
    setEditAlias(cleanAliasesForDisplay(actor.name, actor.alias))
    setEditGender(actor.gender === undefined || actor.gender === null ? '' : String(actor.gender))
    setEditBirthDate(actor.birthDate || '')
    setEditDescription(actor.description || '')
    setAutoLinkMatched(false)
  }, [actor, open])

  const saveEdit = async () => {
    if (!actor) return
    const name = editName.trim()
    if (!name || savingEdit) return
    setSavingEdit(true)
    try {
      await bridge.updateActor(actor.id, {
        name,
        alias: editAlias,
        gender: editGender === '' ? undefined : Number(editGender),
        birthDate: editBirthDate,
        description: editDescription,
      })
      let linkedMessage: string | undefined
      let linkedCount = 0
      if (autoLinkMatched) {
        const linkRes = await bridge.linkActorMatchedMovies(actor.id)
        linkedMessage = linkRes.message
        linkedCount = linkRes.linkedCount
      }
      const refreshed = await bridge.actor(actor.id)
      onClose()
      onSaved(refreshed, linkedMessage, linkedCount)
    } catch (reason) {
      onError((reason as Error).message)
    } finally {
      setSavingEdit(false)
    }
  }

  return <Dialog open={open} onClose={() => !savingEdit && onClose()} fullWidth maxWidth="sm">
    <DialogTitle>编辑演员资料</DialogTitle>
    <DialogContent dividers>
      <Stack spacing={1.5} sx={{ pt: .5 }}>
        <TextField autoFocus fullWidth label="名称" value={editName} onChange={(e) => setEditName(e.target.value)} />
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 130px 160px' }, gap: 1.5 }}>
          <TextField label="别名" value={editAlias} onChange={(e) => setEditAlias(e.target.value)} />
          <TextField select label="性别" value={editGender} onChange={(e) => setEditGender(e.target.value)}>
            <MenuItem value="">未设置</MenuItem>
            <MenuItem value="0">未知</MenuItem>
            <MenuItem value="1">男</MenuItem>
            <MenuItem value="2">女</MenuItem>
          </TextField>
          <TextField label="生日" type="date" value={editBirthDate.slice(0, 10)} onChange={(e) => setEditBirthDate(e.target.value)} slotProps={{ inputLabel: { shrink: true } }} />
        </Box>
        <TextField label="简介" multiline minRows={3} value={editDescription} onChange={(e) => setEditDescription(e.target.value)} />
        <FormControlLabel
          control={<Checkbox size="small" checked={autoLinkMatched} onChange={(e) => setAutoLinkMatched(e.target.checked)} />}
          label={<Typography variant="body2">保存后自动扫描并关联库内匹配影片</Typography>}
        />
      </Stack>
    </DialogContent>
    <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}>
      <Button onClick={onClose} disabled={savingEdit}>取消</Button>
      <Button variant="contained" disabled={!editName.trim() || savingEdit} onClick={() => void saveEdit()}>{savingEdit ? '保存中…' : '保存'}</Button>
    </DialogActions>
  </Dialog>
}

export default function ActorDetailPage() {
  const { id } = useParams()
  const navigate = useNavigate()
  const actorId = Number(id || 0)
  const validActorId = Number.isFinite(actorId) && actorId > 0
  const [actor, setActor] = useState<ActorDetail>()
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [completing, setCompleting] = useState(false)
  const [completionMessage, setCompletionMessage] = useState('')
  const [completionTone, setCompletionTone] = useState<'info' | 'warning' | 'error'>('info')
  const [avatarVersion, setAvatarVersion] = useState(0)
  const [candidateDialog, setCandidateDialog] = useState<ActorProfileCandidate[]>()
  const [editOpen, setEditOpen] = useState(false)
  const [notice, setNotice] = useState('')
  const [linkingMatched, setLinkingMatched] = useState(false)
  const [uploadingAvatar, setUploadingAvatar] = useState(false)
  const [coverPickerOpen, setCoverPickerOpen] = useState(false)
  const [coverPickerLoading, setCoverPickerLoading] = useState(false)
  const [coverCandidates, setCoverCandidates] = useState<MediaItem[]>([])
  const { isMobile } = useMobileLayout()
  const [mobileMoreAnchor, setMobileMoreAnchor] = useState<HTMLElement | null>(null)
  const [mobileInfoOpen, setMobileInfoOpen] = useState(false)
  const [wallReloadSignal, setWallReloadSignal] = useState(0)
  const loadSeq = useRef(0)

  useEffect(() => {
    if (editOpen || Boolean(candidateDialog) || coverPickerOpen) return
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.ctrlKey || event.altKey || event.metaKey || event.key !== 'Escape') return
      if (document.querySelector('.MuiModal-root, .MuiPopover-root')) return
      const target = event.target
      if (target instanceof HTMLElement && (target.isContentEditable || /^(input|textarea|select)$/.test(target.tagName.toLowerCase()))) return
      event.preventDefault()
      navigate(-1)
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [candidateDialog, coverPickerOpen, editOpen, navigate])

  const fallbackCopy = (value: string) => {
    try {
      const textarea = document.createElement('textarea')
      textarea.value = value
      textarea.setAttribute('readonly', '')
      textarea.style.position = 'fixed'
      textarea.style.opacity = '0'
      document.body.appendChild(textarea)
      textarea.select()
      const copied = document.execCommand('copy')
      document.body.removeChild(textarea)
      return copied
    } catch {
      return false
    }
  }

  const copyActorName = (value: string) => {
    if (!value) return
    if (navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(value)
        .then(() => setNotice('已复制演员姓名'))
        .catch(() => setNotice(fallbackCopy(value) ? '已复制演员姓名' : '复制失败，请手动选中复制。'))
    } else {
      setNotice(fallbackCopy(value) ? '已复制演员姓名' : '当前环境不支持自动复制，请手动复制。')
    }
  }

  useEffect(() => {
    setEditOpen(false)
    setMobileInfoOpen(false)
    setCandidateDialog(undefined)
    setCoverPickerOpen(false)
    if (!validActorId) {
      setError('演员不存在。')
      setLoading(false)
      return
    }
    const seq = ++loadSeq.current
    setLoading(true)
    setError('')
    bridge.actor(actorId)
      .then((value) => { if (seq === loadSeq.current) setActor(value) })
      .catch((reason: Error) => { if (seq === loadSeq.current) setError(reason.message) })
      .finally(() => { if (seq === loadSeq.current) setLoading(false) })
    return () => { loadSeq.current += 1 }
  }, [actorId, validActorId])

  const fields = useMemo(() => {
    if (!actor) return []
    const displayAlias = cleanAliasesForDisplay(actor.name, actor.alias)
    const all = [
      { label: '别名', value: displayAlias, icon: <BadgeRoundedIcon fontSize="small"/>, hasValue: Boolean(displayAlias) },
      { label: '生日', value: actor.birthDate?.slice(0, 10) || '', icon: <CakeRoundedIcon fontSize="small"/>, hasValue: Boolean(actor.birthDate?.trim()) },
      { label: '身高', value: actor.heightCm ? `${actor.heightCm} cm` : '', icon: <FitnessCenterRoundedIcon fontSize="small"/>, hasValue: Boolean(actor.heightCm) },
      { label: '罩杯', value: actor.cup?.trim() || '', icon: <LocalOfferRoundedIcon fontSize="small"/>, hasValue: Boolean(actor.cup?.trim()) },
      { label: '出生地', value: actor.birthPlace?.trim() || '', icon: <PlaceRoundedIcon fontSize="small"/>, hasValue: Boolean(actor.birthPlace?.trim()) },
      { label: '性别', value: genderText(actor.gender), icon: <BadgeRoundedIcon fontSize="small"/>, hasValue: actor.gender === 1 || actor.gender === 2 },
      { label: '活动时期', value: actor.activityPeriod?.trim() || '', icon: <BadgeRoundedIcon fontSize="small"/>, hasValue: Boolean(actor.activityPeriod?.trim()) },
    ]
    return all.filter(item => item.hasValue)
  }, [actor])

  const movieWallDefaults = useMemo(() => ({ actorId: validActorId ? actorId : 0 }), [actorId, validActorId])

  if (!validActorId || (!loading && (error || !actor))) {
    return <Alert severity="error" action={<Stack direction="row" spacing={.75}>
      {validActorId && <Button color="inherit" size="small" onClick={() => {
        const seq = ++loadSeq.current
        setLoading(true); setError('')
        bridge.actor(actorId)
          .then((value) => { if (seq === loadSeq.current) setActor(value) })
          .catch((reason: Error) => { if (seq === loadSeq.current) setError(reason.message) })
          .finally(() => setLoading(false))
      }}>重试</Button>}
      <Button color="inherit" size="small" onClick={() => navigate(-1)}>返回</Button>
    </Stack>}>{error || '演员不存在。'}</Alert>
  }

  const avatarUrl = actorAvatarUrl(actorId)
  const isCustomActor = actor?.source === 'User'

  const uploadAvatar = async () => {
    if (!actor || uploadingAvatar) return
    setUploadingAvatar(true)
    setCompletionMessage('')
    try {
      const result = await chooseAndReplaceActorAvatar(actor.id)
      if (!result) return
      setAvatarVersion(value => value + 1)
      setCompletionTone('info')
      setCompletionMessage(result.message)
      setNotice('头像已更新')
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
    } finally {
      setUploadingAvatar(false)
    }
  }

  const openCoverAvatarPicker = async () => {
    if (!actor) return
    setCoverPickerOpen(true)
    setCoverPickerLoading(true)
    setCoverCandidates([])
    try {
      const page = await bridge.advancedSearch({
        query: '',
        actorId: actor.id,
        sort: 'newest',
        limit: 48,
        offset: 0,
      })
      const withCovers = page.items.filter(item => Boolean(item.coverUrl))
      if (withCovers.length > 0) void prefetchMovieImageTickets(withCovers.map(item => item.dataId))
      setCoverCandidates(withCovers)
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
      setCoverPickerOpen(false)
    } finally {
      setCoverPickerLoading(false)
    }
  }

  const pickMovieCoverAsAvatar = async (movie: MediaItem) => {
    if (!actor || uploadingAvatar) return
    setUploadingAvatar(true)
    try {
      const result = await bridge.setActorAvatarFromMovie(actor.id, movie.dataId)
      invalidateActorAvatar(actor.id)
      setAvatarVersion(value => value + 1)
      setCoverPickerOpen(false)
      setCompletionTone('info')
      setCompletionMessage(result.message)
      setNotice('已将所选作品封面设为头像')
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
    } finally {
      setUploadingAvatar(false)
    }
  }

  const scanAndLinkMatched = async () => {
    if (!actor || linkingMatched) return
    setLinkingMatched(true)
    setCompletionMessage('')
    setCompletionTone('info')
    try {
      const result = await bridge.linkActorMatchedMovies(actor.id)
      setCompletionTone('info')
      setCompletionMessage(result.message)
      if (result.linkedCount > 0) setWallReloadSignal(value => value + 1)
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
    } finally {
      setLinkingMatched(false)
    }
  }

  const applyCandidate = async (candidate: ActorProfileCandidate) => {
    if (!actor) return
    setCandidateDialog(undefined)
    setCompleting(true)
    try {
      const result = await bridge.applyActorProfile(actor.id, candidate)
      invalidateImageResource({ type: 'actor', id: actor.id, path: `/api/actors/${actor.id}/image?variant=thumbnail` })
      invalidateActorAvatar(actor.id)
      setAvatarVersion(value => value + 1)
      const message = result.updatedFields.length
        ? `已补充：${result.updatedFields.join('、')}`
        : result.conflicts.length ? '已有资料受到保护，检测到来源冲突。' : '没有需要补充的字段。'
      setCompletionTone('info')
      setCompletionMessage(message)
      try { setActor(await bridge.actor(actor.id)) }
      catch { setCompletionTone('warning'); setCompletionMessage(`${message} 资料刷新失败，请重新打开页面核对。`) }
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
    } finally {
      setCompleting(false)
    }
  }

  const completeProfile = async () => {
    if (!actor || completing) return
    setCompleting(true)
    setCompletionMessage('')
    setCompletionTone('info')
    try {
      const preview = await bridge.actorProfilePreview(actor.id)
      if (preview.candidates.length === 0) {
        setCompletionTone('warning')
        setCompletionMessage(preview.warnings[0] || '未找到可匹配的来源候选。')
        return
      }
      if (preview.candidates.length > 1) {
        setCandidateDialog(preview.candidates)
        return
      }
      await applyCandidate(preview.candidates[0])
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
    } finally {
      setCompleting(false)
    }
  }

  const refreshAvatar = async () => {
    if (!actor || uploadingAvatar || completing) return
    setUploadingAvatar(true)
    setCompletionMessage('')
    try {
      const result = await bridge.refreshActorAvatar(actor.id)
      if (result.downloaded) {
        invalidateImageResource({ type: 'actor', id: actor.id, path: `/api/actors/${actor.id}/image?variant=thumbnail` })
        invalidateActorAvatar(actor.id)
        setAvatarVersion(value => value + 1)
        setCompletionTone('info')
      } else {
        setCompletionTone(result.avatarFetchStatus === 'TransientFailure' ? 'error' : 'warning')
      }
      setCompletionMessage(result.message)
      try { setActor(await bridge.actor(actor.id)) } catch { }
    } catch (reason) {
      setCompletionTone('error')
      setCompletionMessage((reason as Error).message)
    } finally {
      setUploadingAvatar(false)
    }
  }

  return <Stack spacing={isMobile ? 1 : 2.25}>
    {isMobile ? (
      <>
        <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', minWidth: 0 }}>
          <Button size="small" variant="text" startIcon={<ArrowBackRoundedIcon/>} onClick={() => navigate(-1)} sx={{ minWidth: 0, px: 0.5 }}>返回</Button>
          <Box sx={{ flex: 1 }}/>
          <IconButton size="small" aria-label="演员更多操作" onClick={(event) => setMobileMoreAnchor(event.currentTarget)}>
            <MoreVertRoundedIcon/>
          </IconButton>
        </Stack>
        <Menu anchorEl={mobileMoreAnchor} open={Boolean(mobileMoreAnchor)} onClose={() => setMobileMoreAnchor(null)}>
          <MenuItem disabled={completing || !actor} onClick={() => { setMobileMoreAnchor(null); void completeProfile() }}>
            <ListItemIcon sx={{ minWidth: 32 }}><AutoFixHighRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary={completing ? '正在检查来源…' : (isCustomActor ? '联网补全日系资料' : '补全缺失资料与头像')}/>
          </MenuItem>
          <MenuItem disabled={uploadingAvatar || !actor} onClick={() => { setMobileMoreAnchor(null); void uploadAvatar() }}>
            <ListItemIcon sx={{ minWidth: 32 }}><AddAPhotoRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary={uploadingAvatar ? '上传中…' : '上传头像'}/>
          </MenuItem>
          <MenuItem disabled={uploadingAvatar || !actor} onClick={() => { setMobileMoreAnchor(null); void openCoverAvatarPicker() }}>
            <ListItemIcon sx={{ minWidth: 32 }}><CollectionsRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary="从作品选头像"/>
          </MenuItem>
          <MenuItem disabled={uploadingAvatar || completing || !actor} onClick={() => { setMobileMoreAnchor(null); void refreshAvatar() }}>
            <ListItemIcon sx={{ minWidth: 32 }}><RefreshRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary="重新拉取头像"/>
          </MenuItem>
          <MenuItem disabled={linkingMatched || !actor} onClick={() => { setMobileMoreAnchor(null); void scanAndLinkMatched() }}>
            <ListItemIcon sx={{ minWidth: 32 }}><LinkRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary={linkingMatched ? '扫描关联中…' : '扫描关联匹配影片'}/>
          </MenuItem>
          <Divider/>
          <MenuItem disabled={!actor} onClick={() => { setMobileMoreAnchor(null); setEditOpen(true) }}>
            <ListItemIcon sx={{ minWidth: 32 }}><EditRoundedIcon fontSize="small"/></ListItemIcon>
            <ListItemText primary="编辑资料"/>
          </MenuItem>
        </Menu>
      </>
    ) : (
      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
        <Tooltip title="返回 (Esc)"><Button variant="outlined" startIcon={<ArrowBackRoundedIcon/>} onClick={() => navigate(-1)}>返回</Button></Tooltip>
        {isCustomActor ? (
          <>
            <Button variant="contained" startIcon={<AddAPhotoRoundedIcon/>} disabled={uploadingAvatar || !actor} onClick={() => void uploadAvatar()}>
              {uploadingAvatar ? '上传中…' : '上传头像'}
            </Button>
            <Button variant="outlined" startIcon={<CollectionsRoundedIcon/>} disabled={uploadingAvatar || !actor} onClick={() => void openCoverAvatarPicker()}>
              从作品选头像
            </Button>
            <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={uploadingAvatar || completing || !actor} onClick={() => void refreshAvatar()}>
              重新拉取头像
            </Button>
            <Button variant="outlined" startIcon={<LinkRoundedIcon/>} disabled={linkingMatched || !actor} onClick={() => void scanAndLinkMatched()}>
              {linkingMatched ? '扫描关联中…' : '扫描关联匹配影片'}
            </Button>
            <Button variant="outlined" startIcon={<EditRoundedIcon/>} disabled={!actor} onClick={() => setEditOpen(true)}>编辑资料</Button>
            <Button variant="outlined" color="inherit" startIcon={<AutoFixHighRoundedIcon/>} disabled={completing || !actor} onClick={() => void completeProfile()}>
              {completing ? '正在检查来源…' : '联网补全日系资料'}
            </Button>
          </>
        ) : (
          <>
            <Button variant="contained" startIcon={<AutoFixHighRoundedIcon/>} disabled={completing || !actor} onClick={() => void completeProfile()}>
              {completing ? '正在检查来源…' : '补全缺失资料与头像'}
            </Button>
            <Button variant="outlined" startIcon={<AddAPhotoRoundedIcon/>} disabled={uploadingAvatar || !actor} onClick={() => void uploadAvatar()}>
              {uploadingAvatar ? '上传中…' : '上传头像'}
            </Button>
            <Button variant="outlined" startIcon={<CollectionsRoundedIcon/>} disabled={uploadingAvatar || !actor} onClick={() => void openCoverAvatarPicker()}>
              从作品选头像
            </Button>
            <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={uploadingAvatar || completing || !actor} onClick={() => void refreshAvatar()}>
              重新拉取头像
            </Button>
            <Button variant="outlined" startIcon={<LinkRoundedIcon/>} disabled={linkingMatched || !actor} onClick={() => void scanAndLinkMatched()}>
              {linkingMatched ? '扫描关联中…' : '扫描关联匹配影片'}
            </Button>
            <Button variant="outlined" startIcon={<EditRoundedIcon/>} disabled={!actor} onClick={() => setEditOpen(true)}>编辑资料</Button>
          </>
        )}
      </Stack>
    )}

    {completionMessage && <Alert severity={completionTone} onClose={() => setCompletionMessage('')}>{completionMessage}</Alert>}

    <Paper variant="outlined" sx={isMobile ? { p: 1.1, borderRadius: 2, position: 'relative', overflow: 'hidden' } : { p: 2.5, borderRadius: 2.5, position: 'relative', overflow: 'hidden' }}>
      {!isMobile && actor && (
        <Box aria-hidden="true" sx={{ position: 'absolute', inset: 0, pointerEvents: 'none', zIndex: 0, overflow: 'hidden' }}>
          <Box sx={{ position: 'absolute', inset: -24, filter: 'blur(42px) saturate(140%)', transform: 'scale(1.12)', opacity: (theme) => theme.palette.mode === 'dark' ? 0.22 : 0.1 }}>
            <SmartImage src={avatarUrl} alt="" eager fit="cover" bgcolor="transparent"/>
          </Box>
          <Box sx={(theme) => ({ position: 'absolute', inset: 0, background: theme.palette.mode === 'dark' ? 'linear-gradient(180deg, rgba(19,24,35,.55) 0%, #131823 85%)' : 'linear-gradient(180deg, rgba(255,255,255,.65) 0%, #ffffff 85%)' })}/>
        </Box>
      )}
      <Box sx={{ position: 'relative', zIndex: 1 }}>
      {actor ? (isMobile ? (
        <Stack spacing={0.75}>
          <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center', minWidth: 0 }}>
            <Box
              role="button"
              tabIndex={0}
              aria-label="点击上传自定义头像"
              onClick={() => void uploadAvatar()}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); void uploadAvatar() } }}
              sx={{ width: 56, height: 56, flexShrink: 0, borderRadius: '50%', cursor: uploadingAvatar ? 'progress' : 'pointer' }}
            >
              <ResourceAvatar
                key={avatarVersion}
                src={avatarUrl}
                alt={actor.name}
                sx={{ width: 56, height: 56, bgcolor: 'action.selected', color: 'text.secondary', border: 1, borderColor: 'divider', fontSize: 22, fontWeight: 750 }}
              >
                {actor.name.slice(0, 1)}
              </ResourceAvatar>
            </Box>
            <Box sx={{ flex: 1, minWidth: 0 }}>
              <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', minWidth: 0 }}>
                <Typography variant="h6" noWrap sx={{ fontWeight: 750, minWidth: 0 }}>{actor.name}</Typography>
                <IconButton size="small" aria-label="复制姓名" onClick={() => copyActorName(actor.name)} sx={{ color: 'text.secondary', p: 0.35 }}>
                  <ContentCopyRoundedIcon sx={{ fontSize: 15 }}/>
                </IconButton>
              </Stack>
              <Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block' }}>
                {fields.slice(0, 3).map(item => `${item.label}: ${item.value}`).join(' · ') || '暂无更多资料'}
              </Typography>
              {(fields.length > 0 || Boolean(actor.description)) && (
                <Button
                  size="small"
                  variant="text"
                  endIcon={mobileInfoOpen ? <ExpandLessRoundedIcon fontSize="small"/> : <ExpandMoreRoundedIcon fontSize="small"/>}
                  onClick={() => setMobileInfoOpen(value => !value)}
                  sx={{ mt: 0.25, px: 0.5, py: 0, minHeight: 22, fontSize: '0.72rem' }}
                >
                  {mobileInfoOpen ? '收起资料' : '查看资料'}
                </Button>
              )}
            </Box>
          </Stack>
          <Collapse in={mobileInfoOpen}>
            <Stack spacing={0.75} sx={{ pt: 0.5, borderTop: 1, borderColor: 'divider' }}>
              {actor.avatarFetchStatus === 'NoSource' && <StatusBadge tone="neutral" label="无可用头像源（批量已跳过）"/>}
              {actor.avatarFetchStatus === 'InvalidPlaceholder' && <StatusBadge tone="warning" label="已拦截占位图（批量已跳过）"/>}
              {actor.avatarFetchReason && (actor.avatarFetchStatus === 'NoSource' || actor.avatarFetchStatus === 'InvalidPlaceholder') && (
                <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>{actor.avatarFetchReason}</Typography>
              )}
              {actor.description && <Typography variant="caption" color="text.secondary" sx={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', lineHeight: 1.5 }}>{actor.description}</Typography>}
              {fields.length > 0 && (
                <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: 0.65 }}>
                  {fields.map((item) => (
                    <Paper key={item.label} variant="outlined" sx={{ px: 0.85, py: 0.6, borderRadius: 1.5, minWidth: 0 }}>
                      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', fontSize: '0.68rem' }}>{item.label}</Typography>
                      <Typography variant="body2" sx={{ overflowWrap: 'anywhere', fontSize: '0.76rem' }}>{item.value}</Typography>
                    </Paper>
                  ))}
                </Box>
              )}
            </Stack>
          </Collapse>
        </Stack>
      ) : (
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: '132px minmax(0,1fr)' }, gap: 2.25, alignItems: 'start' }}>
          <Tooltip title="点击上传自定义头像">
            <Box
              role="button"
              tabIndex={0}
              aria-label="点击上传自定义头像"
              onClick={() => void uploadAvatar()}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); void uploadAvatar() } }}
              sx={{
                position: 'relative',
                width: 116,
                height: 116,
                mx: { xs: 'auto', md: 0 },
                borderRadius: '50%',
                cursor: uploadingAvatar ? 'progress' : 'pointer',
                '&:hover .avatar-upload-badge, &:focus-visible .avatar-upload-badge': { opacity: 1 },
              }}
            >
              <ResourceAvatar
                key={avatarVersion}
                src={avatarUrl}
                alt={actor.name}
                sx={{ width: 116, height: 116, bgcolor: 'action.selected', color: 'text.secondary', border: 2, borderColor: 'background.paper', boxShadow: '0 8px 24px rgba(0,0,0,.22)', fontSize: 42, fontWeight: 850 }}
              >
                {actor.name.slice(0, 1)}
              </ResourceAvatar>
              <Box
                className="avatar-upload-badge"
                sx={{
                  position: 'absolute',
                  inset: 0,
                  borderRadius: '50%',
                  bgcolor: 'rgba(0,0,0,.45)',
                  color: '#fff',
                  display: 'flex',
                  flexDirection: 'column',
                  alignItems: 'center',
                  justifyContent: 'center',
                  gap: .25,
                  opacity: 0,
                  transition: 'opacity .15s',
                }}
              >
                <AddAPhotoRoundedIcon fontSize="small"/>
                <Typography variant="caption" sx={{ fontWeight: 700, fontSize: '.7rem' }}>更换头像</Typography>
              </Box>
            </Box>
          </Tooltip>
          <Stack spacing={1.5} sx={{ minWidth: 0 }}>
            <Box sx={{ minWidth: 0 }}>
              <Stack direction="row" spacing={.75} sx={{ alignItems: 'center', minWidth: 0 }}>
                <Typography variant="h5" sx={{ fontWeight: 850, minWidth: 0, overflowWrap: 'anywhere' }}>{actor.name}</Typography>
                <Tooltip title="复制姓名">
                  <IconButton size="small" aria-label="复制姓名" onClick={() => copyActorName(actor.name)} sx={{ color: 'text.secondary' }}>
                    <ContentCopyRoundedIcon sx={{ fontSize: 16 }}/>
                  </IconButton>
                </Tooltip>
                {actor.avatarFetchStatus === 'NoSource' && <StatusBadge tone="neutral" label="无可用头像源（批量已跳过）"/>}
                {actor.avatarFetchStatus === 'InvalidPlaceholder' && <StatusBadge tone="warning" label="已拦截占位图（批量已跳过）"/>}
              </Stack>
              {actor.avatarFetchReason && (actor.avatarFetchStatus === 'NoSource' || actor.avatarFetchStatus === 'InvalidPlaceholder') && (
                <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.25 }}>
                  {actor.avatarFetchReason}
                </Typography>
              )}
              {actor.description && <Typography variant="body2" color="text.secondary" sx={{ mt: .75, lineHeight: 1.7, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{actor.description}</Typography>}
            </Box>
            {fields.length ? (
              <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(auto-fit, minmax(170px, 1fr))' }, gap: 1 }}>
                {fields.map((item) => <Paper key={item.label} variant="outlined" sx={{ p: 1.25, borderRadius: 2, minWidth: 0 }}>
                  <Stack direction="row" spacing={.75} sx={{ alignItems: 'center', color: 'primary.main', mb: .5 }}>
                    {item.icon}
                    <Typography variant="caption" sx={{ fontWeight: 800 }}>{item.label}</Typography>
                  </Stack>
                  <Typography variant="body2" sx={{ overflowWrap: 'anywhere' }}>{item.value}</Typography>
                </Paper>)}
              </Box>
            ) : (
              <Typography variant="body2" color="text.secondary">暂无更多资料，可点击上方“补全缺失资料与头像”或“编辑资料”补充。</Typography>
            )}
          </Stack>
        </Box>
      )) : <Box sx={{ minHeight: isMobile ? 72 : 132, display: 'grid', placeItems: 'center' }}><CircularProgress size={28}/></Box>}
      </Box>
    </Paper>

    <MovieWall
      key={actorId}
      title="该演员所有影片"
      description={(total) => `共 ${total} 部影片`}
      stateKey={`lmm.actor.${actorId}.movies`}
      defaults={movieWallDefaults}
      defaultLabel={actor ? <StatusBadge tone="info" label={`演员：${actor.name}`}/> : undefined}
      emptyTitle="暂无关联影片"
      emptyDescription="当前没有关联到该演员的影片，可点击上方“扫描关联匹配影片”自动从库内匹配。"
      reloadSignal={wallReloadSignal}
    />

    <Dialog open={Boolean(candidateDialog)} onClose={() => setCandidateDialog(undefined)} fullWidth maxWidth="sm">
      <DialogTitle>选择演员资料候选</DialogTitle>
      <DialogContent dividers>
        <Typography variant="body2" color="text.secondary" sx={{ mb: 1 }}>检测到多个匹配候选，点击要应用的候选资料：</Typography>
        <List disablePadding>
          {(candidateDialog ?? []).map((candidate, index) => (
            <ListItemButton key={`${candidate.source}-${candidate.matchedName}-${index}`} onClick={() => void applyCandidate(candidate)} sx={{ borderRadius: 1, mb: .5, border: 1, borderColor: 'divider' }}>
              <ListItemText
                primary={`${candidate.matchedName} · ${candidate.source}`}
                secondary={[candidate.profile.aliases?.length && `别名：${candidate.profile.aliases.join(' / ')}`, candidate.profile.birthDate && `生日：${candidate.profile.birthDate.slice(0, 10)}`, candidate.profile.heightCm && `身高：${candidate.profile.heightCm}cm`, candidate.profile.cup && `罩杯：${candidate.profile.cup}`].filter(Boolean).join(' · ') || '点击应用该来源资料'}
              />
            </ListItemButton>
          ))}
        </List>
      </DialogContent>
      <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}><Button onClick={() => setCandidateDialog(undefined)}>取消</Button></DialogActions>
    </Dialog>

    <Dialog open={coverPickerOpen} onClose={() => !uploadingAvatar && setCoverPickerOpen(false)} fullWidth maxWidth="md">
      <DialogTitle>从关联作品封面选用头像</DialogTitle>
      <DialogContent dividers>
        {coverPickerLoading ? (
          <Box sx={{ minHeight: 160, display: 'grid', placeItems: 'center' }}><CircularProgress size={28}/></Box>
        ) : coverCandidates.length === 0 ? (
          <Alert severity="info">该演员关联的影片暂无可用封面或截图，请直接点击“上传头像”选择本地图片。</Alert>
        ) : (
          <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(150px, 1fr))', gap: 1.25 }}>
            {coverCandidates.map((item) => (
              <Card key={item.dataId} variant="outlined">
                <CardActionArea disabled={uploadingAvatar} onClick={() => void pickMovieCoverAsAvatar(item)}>
                  <Box sx={{ width: '100%', aspectRatio: '16 / 10', overflow: 'hidden', bgcolor: 'action.hover' }}>
                    <SmartImage src={item.coverUrl} alt={item.title || item.code} fit="cover"/>
                  </Box>
                  <CardContent sx={{ p: 1, '&:last-child': { pb: 1 } }}>
                    <Typography noWrap variant="caption" sx={{ fontWeight: 700, display: 'block' }} title={item.title || item.code}>
                      {item.title || item.code || `#${item.dataId}`}
                    </Typography>
                  </CardContent>
                </CardActionArea>
              </Card>
            ))}
          </Box>
        )}
      </DialogContent>
      <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}><Button disabled={uploadingAvatar} onClick={() => setCoverPickerOpen(false)}>关闭</Button></DialogActions>
    </Dialog>

    <ActorEditDialog
      actor={actor}
      open={editOpen}
      onClose={() => setEditOpen(false)}
      onSaved={(updated, linkedMessage, linkedCount) => {
        setActor(updated)
        setCompletionTone('info')
        setCompletionMessage(linkedMessage ? `演员资料已保存；${linkedMessage}` : '演员资料已保存。')
        if ((linkedCount ?? 0) > 0) setWallReloadSignal(value => value + 1)
      }}
      onError={(message) => { setCompletionTone('error'); setCompletionMessage(message) }}
    />
    <Snackbar open={Boolean(notice)} autoHideDuration={2500} onClose={() => setNotice('')} message={notice}/>
  </Stack>
}
