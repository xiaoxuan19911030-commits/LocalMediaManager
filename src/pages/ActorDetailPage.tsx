import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import AutoFixHighRoundedIcon from '@mui/icons-material/AutoFixHighRounded'
import BadgeRoundedIcon from '@mui/icons-material/BadgeRounded'
import CakeRoundedIcon from '@mui/icons-material/CakeRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import FitnessCenterRoundedIcon from '@mui/icons-material/FitnessCenterRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import PlaceRoundedIcon from '@mui/icons-material/PlaceRounded'
import { Alert, Box, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, IconButton, List, ListItemButton, ListItemText, MenuItem, Paper, Snackbar, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { MovieWall } from '@/components/workspace/MovieWall'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge } from '@/services/bridge'
import { actorAvatarUrl, invalidateImageResource } from '@/services/imageResources'
import type { ActorDetail, ActorProfileCandidate } from '@/types/media'

const genderText = (value?: number) => value === 1 ? '男' : value === 2 ? '女' : value === 0 ? '未知' : '暂无'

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
  onSaved: (updated: ActorDetail) => void
  onError: (message: string) => void
}) {
  const [editName, setEditName] = useState('')
  const [editAlias, setEditAlias] = useState('')
  const [editGender, setEditGender] = useState('')
  const [editBirthDate, setEditBirthDate] = useState('')
  const [editDescription, setEditDescription] = useState('')
  const [savingEdit, setSavingEdit] = useState(false)

  useEffect(() => {
    if (!open || !actor) return
    setEditName(actor.name)
    setEditAlias(actor.alias || '')
    setEditGender(actor.gender === undefined || actor.gender === null ? '' : String(actor.gender))
    setEditBirthDate(actor.birthDate || '')
    setEditDescription(actor.description || '')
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
      const refreshed = await bridge.actor(actor.id)
      onClose()
      onSaved(refreshed)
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
      </Stack>
    </DialogContent>
    <DialogActions>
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
  const loadSeq = useRef(0)

  useEffect(() => {
    if (editOpen || Boolean(candidateDialog)) return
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
  }, [candidateDialog, editOpen, navigate])

  const copyActorName = (value: string) => {
    if (!value) return
    if (navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(value)
        .then(() => setNotice('已复制演员姓名'))
        .catch(() => setNotice('复制失败，请手动选中复制。'))
    } else {
      setNotice('当前环境不支持自动复制，请手动复制。')
    }
  }

  useEffect(() => {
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
      .finally(() => setLoading(false))
  }, [actorId, validActorId])

  const fields = useMemo(() => {
    if (!actor) return []
    const all = [
      { label: '别名', value: actor.alias?.trim() || '', icon: <BadgeRoundedIcon fontSize="small"/>, hasValue: Boolean(actor.alias?.trim()) },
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

  const applyCandidate = async (candidate: ActorProfileCandidate) => {
    if (!actor) return
    setCandidateDialog(undefined)
    setCompleting(true)
    try {
      const result = await bridge.applyActorProfile(actor.id, candidate)
      invalidateImageResource({ type: 'actor', id: actor.id, path: `/api/actors/${actor.id}/image?variant=thumbnail` })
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

  return <Stack spacing={2.25}>
    <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
      <Tooltip title="返回 (Esc)"><Button variant="outlined" startIcon={<ArrowBackRoundedIcon/>} onClick={() => navigate(-1)}>返回</Button></Tooltip>
      <Button variant="contained" startIcon={<AutoFixHighRoundedIcon/>} disabled={completing || !actor} onClick={() => void completeProfile()}>
        {completing ? '正在检查来源…' : '补全缺失资料与头像'}
      </Button>
      <Button variant="outlined" startIcon={<EditRoundedIcon/>} disabled={!actor} onClick={() => setEditOpen(true)}>编辑资料</Button>
    </Stack>

    {completionMessage && <Alert severity={completionTone} onClose={() => setCompletionMessage('')}>{completionMessage}</Alert>}

    <Paper variant="outlined" sx={{ p: { xs: 2, md: 2.5 }, borderRadius: 1 }}>
      {actor ? <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: '132px minmax(0,1fr)' }, gap: 2.25, alignItems: 'start' }}>
        <ResourceAvatar
          key={avatarVersion}
          src={avatarUrl}
          alt={actor.name}
          sx={{ width: 116, height: 116, bgcolor: 'action.selected', color: 'text.secondary', border: 1, borderColor: 'divider', mx: { xs: 'auto', md: 0 }, fontSize: 42, fontWeight: 850 }}
        >
          {actor.name.slice(0, 1)}
        </ResourceAvatar>
        <Stack spacing={1.5} sx={{ minWidth: 0 }}>
          <Box sx={{ minWidth: 0 }}>
            <Stack direction="row" spacing={.75} sx={{ alignItems: 'center', minWidth: 0 }}>
              <Typography variant="h5" sx={{ fontWeight: 850, minWidth: 0, overflowWrap: 'anywhere' }}>{actor.name}</Typography>
              <Tooltip title="复制姓名">
                <IconButton size="small" aria-label="复制姓名" onClick={() => copyActorName(actor.name)} sx={{ color: 'text.secondary' }}>
                  <ContentCopyRoundedIcon sx={{ fontSize: 16 }}/>
                </IconButton>
              </Tooltip>
            </Stack>
            {actor.description && <Typography variant="body2" color="text.secondary" sx={{ mt: .75, lineHeight: 1.7, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{actor.description}</Typography>}
          </Box>
          {fields.length ? (
            <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(auto-fit, minmax(170px, 1fr))' }, gap: 1 }}>
              {fields.map((item) => <Paper key={item.label} variant="outlined" sx={{ p: 1.25, borderRadius: 1, minWidth: 0 }}>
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
      </Box> : <Box sx={{ minHeight: 132, display: 'grid', placeItems: 'center' }}><CircularProgress size={28}/></Box>}
    </Paper>

    <MovieWall
      title="该演员所有影片"
      description={(total) => `共 ${total} 部影片`}
      stateKey={`lmm.actor.${actorId}.movies`}
      defaults={movieWallDefaults}
      defaultLabel={actor ? <StatusBadge tone="info" label={`演员：${actor.name}`}/> : undefined}
      emptyTitle="暂无关联影片"
      emptyDescription="当前没有关联到该演员的影片。"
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
      <DialogActions><Button onClick={() => setCandidateDialog(undefined)}>取消</Button></DialogActions>
    </Dialog>

    <ActorEditDialog
      actor={actor}
      open={editOpen}
      onClose={() => setEditOpen(false)}
      onSaved={(updated) => { setActor(updated); setCompletionTone('info'); setCompletionMessage('演员资料已保存。') }}
      onError={(message) => { setCompletionTone('error'); setCompletionMessage(message) }}
    />
    <Snackbar open={Boolean(notice)} autoHideDuration={2500} onClose={() => setNotice('')} message={notice}/>
  </Stack>
}
