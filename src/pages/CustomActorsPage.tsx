import AddRoundedIcon from '@mui/icons-material/AddRounded'
import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import OpenInNewRoundedIcon from '@mui/icons-material/OpenInNewRounded'
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Checkbox,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControlLabel,
  IconButton,
  MenuItem,
  Paper,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { UnifiedSearchField } from '@/components/UnifiedSearchField'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import { prefetchActorImageTickets } from '@/services/imageResources'
import type { ActorCategory, ActorRecommendation, CustomActorOption } from '@/types/media'

const readable = (value: string) => value && !value.includes('\uFFFD') ? value : '名称待修复'

export default function CustomActorsPage() {
  const navigate = useNavigate()
  const [categories, setCategories] = useState<ActorCategory[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [input, setInput] = useState('')
  const [query, setQuery] = useState('')

  // Selection for merge & drag-and-drop state
  const [batchActorIds, setBatchActorIds] = useState<number[]>([])
  const [dragCategoryId, setDragCategoryId] = useState<number>()
  const [dragActorId, setDragActorId] = useState<number>()
  const [dragOverCategoryId, setDragOverCategoryId] = useState<number>()

  // Inline category rename state
  const [categoryEditId, setCategoryEditId] = useState<number>()
  const [categoryName, setCategoryName] = useState('')

  // Create / edit custom actor dialog state
  const [editActor, setEditActor] = useState<CustomActorOption | null>(null)
  const [creating, setCreating] = useState(false)
  const [actorName, setActorName] = useState('')
  const [actorAlias, setActorAlias] = useState('')
  const [actorGender, setActorGender] = useState('')
  const [actorDescription, setActorDescription] = useState('')
  const [actorCategoryId, setActorCategoryId] = useState<number | '' | 'new'>('')
  const [newCategoryName, setNewCategoryName] = useState('')

  // Merge dialog state
  const [mergeOpen, setMergeOpen] = useState(false)
  const [mergeTargetName, setMergeTargetName] = useState('')
  const [mergeCategoryId, setMergeCategoryId] = useState<number | ''>('')

  // Safe delete dialog state
  const [deletePreview, setDeletePreview] = useState<{ actor: CustomActorOption; token: string; count: number } | null>(null)
  const [deleteFeedback, setDeleteFeedback] = useState<{ title: string; message: string } | null>(null)
  const [deletePending, setDeletePending] = useState(false)

  // In-DB Recommendations dialog state
  const [recOpen, setRecOpen] = useState(false)
  const [recLoading, setRecLoading] = useState(false)
  const [recommendations, setRecommendations] = useState<ActorRecommendation[]>([])
  const [recSearch, setRecSearch] = useState('')
  const [recSourceFilter, setRecSourceFilter] = useState<'all' | 'folder' | 'title_bracket' | 'western_pattern'>('all')
  const [recSelected, setRecSelected] = useState<Set<string>>(new Set())
  const [recCategoryByName, setRecCategoryByName] = useState<Record<string, number>>({})
  const [recAliasByName, setRecAliasByName] = useState<Record<string, string>>({})
  const [recLinkMovies, setRecLinkMovies] = useState(true)
  const [recBusy, setRecBusy] = useState(false)

  const loadSeqRef = useRef(0)
  const load = useCallback(() => {
    const seq = ++loadSeqRef.current
    setLoading(true)
    setError('')
    bridge.actorGroups()
      .then((groups) => {
        if (seq !== loadSeqRef.current) return
        setCategories(groups)
        const ids = groups.flatMap(g => g.actors.map(a => a.id))
        if (ids.length) void prefetchActorImageTickets(ids)
      })
      .catch((reason: Error) => { if (seq === loadSeqRef.current) setError(reason.message) })
      .finally(() => { if (seq === loadSeqRef.current) setLoading(false) })
  }, [])

  useEffect(load, [load])

  const totalActors = useMemo(() => {
    const q = query.trim().toLocaleLowerCase()
    return categories
      .flatMap(c => c.actors)
      .filter(a => !q || a.name.toLocaleLowerCase().includes(q) || (a.alias ?? '').toLocaleLowerCase().includes(q))
      .length
  }, [categories, query])

  const resolveDefaultCategoryId = useCallback((suggestedName?: string) => {
    if (suggestedName) {
      const exact = categories.find(c => c.name === suggestedName)
      if (exact) return exact.id
    }
    return categories[0]?.id ?? 0
  }, [categories])

  const openCreate = () => {
    setCreating(true)
    setEditActor({ id: 0, name: '', movieCount: 0, categoryId: resolveDefaultCategoryId() })
    setActorName('')
    setActorAlias('')
    setActorGender('')
    setActorDescription('')
    setNewCategoryName('')
    setActorCategoryId(categories[0]?.id ?? 'new')
  }

  const openEdit = (actor: CustomActorOption) => {
    setCreating(false)
    setEditActor(actor)
    setActorName(readable(actor.name))
    setActorAlias(actor.alias ?? '')
    setActorCategoryId(actor.categoryId)
    setNewCategoryName('')
    bridge.actor(actor.id)
      .then((detail) => {
        setActorName(detail.name)
        setActorAlias(detail.alias ?? '')
        setActorGender(detail.gender === undefined ? '' : String(detail.gender))
        setActorDescription(detail.description ?? '')
      })
      .catch((reason: Error) => setError(reason.message))
  }

  const closeEditor = () => {
    setEditActor(null)
    setCreating(false)
    setNewCategoryName('')
    setActorCategoryId('')
  }

  const saveEditor = async () => {
    const trimmedName = actorName.trim()
    if (!trimmedName) return
    try {
      let targetCategoryId: number | undefined
      if (creating && actorCategoryId === 'new') {
        const catName = newCategoryName.trim()
        if (!catName) {
          setError('请输入新的分类名称。')
          return
        }
        const catResult = await bridge.createActorCategory(catName)
        targetCategoryId = catResult.id
      } else if (typeof actorCategoryId === 'number') {
        targetCategoryId = actorCategoryId
      }

      if (creating) {
        const res = await bridge.createActor({
          name: trimmedName,
          alias: actorAlias.trim() || undefined,
          gender: actorGender === '' ? undefined : Number(actorGender),
          description: actorDescription.trim() || undefined,
          categoryId: targetCategoryId,
        })
        setNotice(res.message)
      } else if (editActor) {
        const res = await bridge.updateActor(editActor.id, {
          name: trimmedName,
          alias: actorAlias.trim(),
          gender: actorGender === '' ? undefined : Number(actorGender),
          description: actorDescription.trim(),
        })
        if (targetCategoryId && targetCategoryId !== editActor.categoryId) {
          await bridge.moveActorCategory(editActor.id, targetCategoryId)
        }
        setNotice(res.message)
      }
      closeEditor()
      load()
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '保存失败。')
    }
  }

  const saveCategoryName = () => {
    const value = categoryName.trim()
    if (!value || !categoryEditId) return
    bridge.updateActorCategory(categoryEditId, value)
      .then((result) => {
        setNotice(result.message)
        setCategories(prev => prev.map(c => c.id === categoryEditId ? { ...c, name: value } : c))
        setCategoryEditId(undefined)
        setCategoryName('')
      })
      .catch((reason: Error) => setError(reason.message))
  }

  const reorderCategory = (sourceCategoryId: number) => {
    const from = categories.findIndex(c => c.id === sourceCategoryId)
    const to = categories.findIndex(c => c.id === dragOverCategoryId)
    if (from < 0 || to < 0 || from === to) return
    bridge.reorderActorCategory(sourceCategoryId, to)
      .then((result) => {
        setNotice(result.message)
        const next = [...categories]
        const [moved] = next.splice(from, 1)
        next.splice(to, 0, moved)
        setCategories(next.map((c, index) => ({ ...c, sortOrder: index })))
      })
      .catch((reason: Error) => setError(reason.message))
  }

  const moveActorToCategory = (actorId: number, categoryId: number) => {
    const sourceCat = categories.find(c => c.actors.some(a => a.id === actorId))
    if (!sourceCat || sourceCat.id === categoryId) return
    bridge.moveActorCategory(actorId, categoryId)
      .then((result) => {
        setNotice(result.message)
        setDragActorId(undefined)
        setDragOverCategoryId(undefined)
        const actor = categories.flatMap(c => c.actors).find(a => a.id === actorId)
        if (!actor) { load(); return }
        setCategories(prev => prev.map(c => {
          if (c.id === categoryId) {
            return {
              ...c,
              actors: [...c.actors, { ...actor, categoryId }]
                .sort((a, b) => b.movieCount - a.movieCount || a.name.localeCompare(b.name)),
            }
          }
          return { ...c, actors: c.actors.filter(a => a.id !== actorId) }
        }))
      })
      .catch((reason: Error) => {
        setError(reason.message)
        setDragActorId(undefined)
        setDragOverCategoryId(undefined)
      })
  }

  const requestDeleteActor = (actor: CustomActorOption) => {
    setDeleteFeedback(null)
    bridge.previewDeleteActor(actor.id)
      .then((preview) => setDeletePreview({ actor, token: preview.confirmationToken, count: preview.affectedMovies }))
      .catch((reason: Error) => setDeleteFeedback({ title: '无法删除演员', message: reason.message }))
  }

  const confirmDeleteActor = () => {
    if (!deletePreview || deletePending) return
    setDeletePending(true)
    const target = deletePreview
    bridge.deleteActor(target.actor.id, target.token)
      .then((result) => {
        setNotice(result.message)
        setDeletePreview(null)
        setBatchActorIds(ids => ids.filter(id => id !== target.actor.id))
        setCategories(prev => prev.map(c => ({ ...c, actors: c.actors.filter(a => a.id !== target.actor.id) })))
      })
      .catch((reason: Error) => {
        setDeletePreview(null)
        setDeleteFeedback({ title: '无法删除演员', message: reason.message })
      })
      .finally(() => setDeletePending(false))
  }

  const openMerge = () => {
    const selectedActors = categories.flatMap(c => c.actors).filter(a => batchActorIds.includes(a.id))
    setMergeTargetName(selectedActors[0]?.name ?? '')
    setMergeCategoryId(selectedActors[0]?.categoryId ?? categories[0]?.id ?? '')
    setMergeOpen(true)
  }

  const confirmMerge = () => {
    if (batchActorIds.length < 2 || !mergeTargetName.trim() || mergeCategoryId === '') return
    bridge.mergeActors(batchActorIds, mergeTargetName.trim(), mergeCategoryId)
      .then((result) => {
        setNotice(result.message)
        setMergeOpen(false)
        setBatchActorIds([])
        load()
      })
      .catch((reason: Error) => setError(reason.message))
  }

  const openRecommendations = () => {
    setRecOpen(true)
    setRecLoading(true)
    setRecSelected(new Set())
    bridge.actorRecommendations(undefined, 100)
      .then((list) => {
        setRecommendations(list)
        const catMap: Record<string, number> = {}
        for (const item of list) {
          catMap[item.name] = resolveDefaultCategoryId(item.suggestedCategory)
        }
        setRecCategoryByName(catMap)
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setRecLoading(false))
  }

  const filteredRecommendations = useMemo(() => {
    const q = recSearch.trim().toLocaleLowerCase()
    return recommendations.filter((item) => {
      if (recSourceFilter !== 'all' && item.source !== recSourceFilter) return false
      if (!q) return true
      return item.name.toLocaleLowerCase().includes(q)
        || item.sampleTitles.some(t => t.toLocaleLowerCase().includes(q))
    })
  }, [recSearch, recSourceFilter, recommendations])

  const adoptItems = async (targets: ActorRecommendation[]) => {
    if (!targets.length || recBusy) return
    setRecBusy(true)
    try {
      const payload = targets.map((item) => ({
        name: item.name,
        alias: (recAliasByName[item.name] ?? '').trim() || undefined,
        categoryId: recCategoryByName[item.name] || resolveDefaultCategoryId(item.suggestedCategory),
        linkMatchedMovies: recLinkMovies,
        movieIds: recLinkMovies ? item.movieIds : undefined,
      }))
      const result = await bridge.adoptActorRecommendations(payload)
      setNotice(result.message)
      const adoptedSet = new Set(targets.map(t => t.name))
      setRecommendations(prev => prev.filter(item => !adoptedSet.has(item.name)))
      setRecSelected(prev => {
        const next = new Set(prev)
        for (const name of adoptedSet) next.delete(name)
        return next
      })
      load()
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '添加失败。')
    } finally {
      setRecBusy(false)
    }
  }

  const ignoreRecommendation = async (name: string) => {
    try {
      await bridge.ignoreActorRecommendations([name])
      setRecommendations(prev => prev.filter(item => item.name !== name))
      setRecSelected(prev => {
        const next = new Set(prev)
        next.delete(name)
        return next
      })
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '忽略失败。')
    }
  }

  const clearIgnoredRecommendations = () => {
    setRecLoading(true)
    bridge.clearIgnoredActorRecommendations()
      .then(() => bridge.actorRecommendations(undefined, 100))
      .then((list) => {
        setRecommendations(list)
        const catMap: Record<string, number> = {}
        for (const item of list) catMap[item.name] = resolveDefaultCategoryId(item.suggestedCategory)
        setRecCategoryByName(catMap)
        setNotice('已恢复全部已忽略的候选演员。')
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setRecLoading(false))
  }

  const allCustomActors = useMemo(() => categories.flatMap(c => c.actors), [categories])

  return (
    <WorkspacePage
      listToolbar={false}
      title="自定义演员分类"
      description="按个人习惯分组管理网红、博主、探花与欧美演员，支持别名识别与重命名自动前置。"
      stats={
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          <StatusBadge tone="info" label={`${totalActors} 位自定义演员`} />
          <StatusBadge tone="neutral" label={`${categories.length} 个分类`} />
          {query && <StatusBadge tone="warning" label={`搜索：${query}`} />}
        </Stack>
      }
      headerSearch={
        <UnifiedSearchField
          value={input}
          onChange={setInput}
          onSubmit={() => setQuery(input.trim())}
          onClear={() => { setInput(''); setQuery('') }}
          placeholder="搜索自定义演员名称或别名"
          sx={{ width: 'min(600px, 100%)', maxWidth: '100%' }}
        />
      }
      loading={loading}
      error={error}
      primaryActions={[
        { key: 'create', label: '新建演员', icon: <AddRoundedIcon />, variant: 'contained', onClick: openCreate },
        { key: 'recommend', label: '库内识别推荐', icon: <AutoAwesomeRoundedIcon />, variant: 'outlined', onClick: openRecommendations },
        { key: 'merge', label: '合并演员', icon: <GroupsRoundedIcon />, variant: 'outlined', disabled: batchActorIds.length < 2, onClick: openMerge },
      ]}
      secondaryActions={[
        { key: 'all-actors', label: '返回全部演员', variant: 'outlined', onClick: () => navigate('/actors') },
        refreshAction(load),
      ]}
    >
      {notice && <Alert severity="info" onClose={() => setNotice('')} sx={{ mb: 2 }}>{notice}</Alert>}
      {batchActorIds.length > 0 && (
        <Alert severity="info" sx={{ mb: 2 }} action={<Button color="inherit" size="small" onClick={() => setBatchActorIds([])}>清除选择</Button>}>
          已选择 {batchActorIds.length} 位自定义演员。点击“合并演员”可合并重复人名并自动保留全部别名与关联影片。
        </Alert>
      )}

      <Box sx={{ display: 'flex', gap: 1.5, alignItems: 'flex-start', overflowX: 'auto', pb: 1, mb: 2 }}>
        {categories.map((category) => {
          const q = query.trim().toLocaleLowerCase()
          const actors = category.actors.filter(a => !q || a.name.toLocaleLowerCase().includes(q) || (a.alias ?? '').toLocaleLowerCase().includes(q))
          return (
            <Card
              key={category.id}
              onDragOver={(event) => { event.preventDefault(); setDragOverCategoryId(curr => curr === category.id ? curr : category.id) }}
              onDragLeave={(event) => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDragOverCategoryId(undefined) }}
              onDrop={(event) => {
                event.preventDefault()
                if (dragActorId) moveActorToCategory(dragActorId, category.id)
                else if (dragCategoryId) reorderCategory(dragCategoryId)
                setDragCategoryId(undefined)
                setDragOverCategoryId(undefined)
              }}
              sx={{
                width: 265,
                flex: '0 0 265px',
                minWidth: 265,
                border: dragOverCategoryId === category.id ? 2 : 1,
                borderColor: dragOverCategoryId === category.id ? 'primary.main' : 'divider',
                transition: 'border-color .15s',
              }}
            >
              <CardContent sx={{ p: 1, '&:last-child': { pb: 1 } }}>
                <Box
                  draggable={categoryEditId !== category.id}
                  onDragStart={() => setDragCategoryId(category.id)}
                  onDragEnd={() => { setDragCategoryId(undefined); setDragOverCategoryId(undefined) }}
                  sx={{ cursor: categoryEditId === category.id ? 'default' : 'grab', p: 1, mb: 1, borderRadius: 1.5, bgcolor: 'action.hover', '&:active': { cursor: 'grabbing' } }}
                >
                  {categoryEditId === category.id ? (
                    <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
                      <TextField autoFocus size="small" value={categoryName} onChange={(e) => setCategoryName(e.target.value)} error={!categoryName.trim()} sx={{ flex: 1 }} />
                      <Button size="small" disabled={!categoryName.trim()} onMouseDown={(e) => e.stopPropagation()} onClick={(e) => { e.stopPropagation(); saveCategoryName() }}>保存</Button>
                      <Button size="small" onMouseDown={(e) => e.stopPropagation()} onClick={(e) => { e.stopPropagation(); setCategoryEditId(undefined); setCategoryName('') }}>取消</Button>
                    </Stack>
                  ) : (
                    <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
                      <Box sx={{ flex: 1, minWidth: 0 }}>
                        <Typography noWrap sx={{ fontWeight: 900 }} title={category.name}>{category.name}</Typography>
                        <Typography variant="caption" color="text.secondary">{category.actors.length} 位 · 拖动标题排序</Typography>
                      </Box>
                      <Tooltip title="分类改名">
                        <IconButton size="small" onMouseDown={(e) => e.stopPropagation()} onClick={(e) => { e.stopPropagation(); setCategoryEditId(category.id); setCategoryName(category.name) }}>
                          <EditRoundedIcon sx={{ fontSize: 16 }} />
                        </IconButton>
                      </Tooltip>
                      {category.actors.length === 0 && (
                        <Tooltip title="删除空分类">
                          <IconButton
                            size="small"
                            color="error"
                            onMouseDown={(e) => e.stopPropagation()}
                            onClick={(e) => {
                              e.stopPropagation()
                              bridge.deleteActorCategory(category.id)
                                .then((result) => {
                                  setNotice(result.message)
                                  setCategories(prev => prev.filter(item => item.id !== category.id))
                                })
                                .catch((reason: Error) => setDeleteFeedback({ title: '无法删除分类', message: reason.message }))
                            }}
                          >
                            <DeleteOutlineRoundedIcon sx={{ fontSize: 16 }} />
                          </IconButton>
                        </Tooltip>
                      )}
                    </Stack>
                  )}
                </Box>

                <Stack spacing={0.5}>
                  {actors.map((actor) => {
                    const selected = batchActorIds.includes(actor.id)
                    return (
                      <Box
                        key={actor.id}
                        draggable
                        onDragStart={(e) => { e.stopPropagation(); setDragActorId(actor.id) }}
                        onDragEnd={() => { setDragActorId(undefined); setDragOverCategoryId(undefined) }}
                        onClick={() => setBatchActorIds(curr => curr.includes(actor.id) ? curr.filter(id => id !== actor.id) : [...curr, actor.id])}
                        sx={{
                          display: 'flex',
                          alignItems: 'center',
                          gap: 0.75,
                          minHeight: 42,
                          px: 0.75,
                          py: 0.35,
                          borderRadius: 1,
                          border: 1,
                          borderColor: selected ? 'primary.main' : 'divider',
                          bgcolor: selected ? 'action.selected' : 'background.paper',
                          cursor: 'grab',
                          userSelect: 'none',
                          '&:hover': { bgcolor: 'action.hover' },
                        }}
                      >
                        <ResourceAvatar src={actor.imageUrl} alt={readable(actor.name)} sx={{ width: 26, height: 26, fontSize: '.75rem', bgcolor: 'action.hover' }}>
                          {readable(actor.name).slice(0, 1)}
                        </ResourceAvatar>
                        <Box sx={{ flex: 1, minWidth: 0 }}>
                          <Typography noWrap title={readable(actor.name)} sx={{ fontWeight: 700, fontSize: '.86rem' }}>
                            {readable(actor.name)}
                          </Typography>
                          {actor.alias && (
                            <Typography noWrap variant="caption" color="text.secondary" title={actor.alias} sx={{ display: 'block', lineHeight: 1.2 }}>
                              别名：{actor.alias}
                            </Typography>
                          )}
                        </Box>
                        <Typography variant="caption" color="text.secondary" sx={{ whiteSpace: 'nowrap' }}>{actor.movieCount}</Typography>
                        <Tooltip title="查看演员作品">
                          <IconButton size="small" sx={{ p: 0.3 }} onMouseDown={(e) => e.stopPropagation()} onClick={(e) => { e.stopPropagation(); navigate(`/actors/${actor.id}`) }}>
                            <OpenInNewRoundedIcon sx={{ fontSize: 15 }} />
                          </IconButton>
                        </Tooltip>
                        <Tooltip title="编辑">
                          <IconButton size="small" sx={{ p: 0.3 }} onMouseDown={(e) => e.stopPropagation()} onClick={(e) => { e.stopPropagation(); openEdit(actor) }}>
                            <EditRoundedIcon sx={{ fontSize: 15 }} />
                          </IconButton>
                        </Tooltip>
                        <Tooltip title="删除">
                          <IconButton size="small" color="error" sx={{ p: 0.3 }} onMouseDown={(e) => e.stopPropagation()} onClick={(e) => { e.stopPropagation(); requestDeleteActor(actor) }}>
                            <DeleteOutlineRoundedIcon sx={{ fontSize: 15 }} />
                          </IconButton>
                        </Tooltip>
                      </Box>
                    )
                  })}
                  {!actors.length && <Typography variant="body2" color="text.secondary" sx={{ py: 1 }}>暂无匹配演员</Typography>}
                </Stack>
              </CardContent>
            </Card>
          )
        })}
      </Box>

      {/* Create / Edit Custom Actor Dialog */}
      <Dialog open={Boolean(editActor)} onClose={closeEditor} fullWidth maxWidth="sm">
        <DialogTitle>{creating ? '新建自定义演员' : '编辑自定义演员'}</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5} sx={{ pt: 0.5 }}>
            <TextField
              autoFocus
              fullWidth
              label="主名称"
              value={actorName}
              onChange={(e) => setActorName(e.target.value)}
              slotProps={{ htmlInput: { maxLength: 100 } }}
              helperText="重命名无番号影片时将以此主名称前置，例如「玩偶姐姐」「热带鱼」。"
            />
            <TextField
              fullWidth
              label="别名 / 原站名（多个用逗号或斜杠分隔）"
              value={actorAlias}
              onChange={(e) => setActorAlias(e.target.value)}
              placeholder="例如：HongKongDoll, 玩偶姐姐系列"
              helperText="重命名、搜索与推荐匹配时会自动识别这些别名并统一归并到主名称。"
            />
            <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 160px' }, gap: 1.5 }}>
              <TextField
                select
                label="所属分类"
                value={actorCategoryId}
                onChange={(e) => setActorCategoryId(e.target.value === 'new' ? 'new' : Number(e.target.value))}
              >
                {categories.map(c => <MenuItem key={c.id} value={c.id}>{c.name}</MenuItem>)}
                {creating && <MenuItem value="new">＋ 新建主分类</MenuItem>}
              </TextField>
              <TextField
                select
                label="性别"
                value={actorGender}
                onChange={(e) => setActorGender(e.target.value)}
              >
                <MenuItem value="">未设置</MenuItem>
                <MenuItem value="0">未知</MenuItem>
                <MenuItem value="1">男</MenuItem>
                <MenuItem value="2">女</MenuItem>
              </TextField>
            </Box>
            {creating && actorCategoryId === 'new' && (
              <TextField
                fullWidth
                label="新分类名称"
                value={newCategoryName}
                onChange={(e) => setNewCategoryName(e.target.value)}
                slotProps={{ htmlInput: { maxLength: 100 } }}
              />
            )}
            <TextField
              fullWidth
              label="备注 / 简介"
              multiline
              minRows={2}
              value={actorDescription}
              onChange={(e) => setActorDescription(e.target.value)}
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={closeEditor}>取消</Button>
          <Button variant="contained" disabled={!actorName.trim() || (creating && actorCategoryId === 'new' && !newCategoryName.trim())} onClick={() => void saveEditor()}>保存</Button>
        </DialogActions>
      </Dialog>

      {/* Merge Actors Dialog */}
      <Dialog open={mergeOpen} onClose={() => setMergeOpen(false)} fullWidth maxWidth="xs">
        <DialogTitle>合并自定义演员</DialogTitle>
        <DialogContent dividers>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 0.75 }}>已选择 {batchActorIds.length} 位演员</Typography>
          <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75, mb: 1.5 }}>
            {batchActorIds.map((id) => {
              const actor = allCustomActors.find(a => a.id === id)
              return actor ? <Box key={actor.id} sx={{ px: 1, py: 0.4, border: 1, borderColor: 'divider', borderRadius: 1.5, bgcolor: 'action.hover' }}>{actor.name}</Box> : null
            })}
          </Box>
          <TextField autoFocus fullWidth size="small" label="合并后的主名称" value={mergeTargetName} onChange={(e) => setMergeTargetName(e.target.value)} sx={{ mb: 1.5 }} />
          <TextField select fullWidth size="small" label="合并后所属分类" value={mergeCategoryId} onChange={(e) => setMergeCategoryId(Number(e.target.value))}>
            {categories.map(c => <MenuItem key={c.id} value={c.id}>{c.name}</MenuItem>)}
          </TextField>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 1 }}>
            原演员名称会自动保留为别名，全部关联影片关系合并并去重。
          </Typography>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setMergeOpen(false)}>取消</Button>
          <Button variant="contained" disabled={batchActorIds.length < 2 || !mergeTargetName.trim() || mergeCategoryId === ''} onClick={confirmMerge}>确认合并</Button>
        </DialogActions>
      </Dialog>

      {/* Safe Delete Dialog */}
      <Dialog open={Boolean(deletePreview || deleteFeedback)} onClose={() => { if (deletePending) return; setDeletePreview(null); setDeleteFeedback(null) }} fullWidth maxWidth="xs">
        <DialogTitle>{deleteFeedback?.title ?? (deletePreview && deletePreview.count > 0 ? '无法删除自定义演员' : '确认删除自定义演员')}</DialogTitle>
        <DialogContent dividers>
          <DialogContentText>
            {deletePending
              ? '正在处理，请稍候…'
              : deleteFeedback?.message ?? (deletePreview && deletePreview.count > 0
                ? `演员“${deletePreview.actor.name}”当前关联 ${deletePreview.count} 部影片，请先解除影片关联或使用“合并演员”。`
                : `确定删除自定义演员“${deletePreview?.actor.name ?? ''}”吗？当前没有关联影片。`)}
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          {deleteFeedback ? (
            <Button onClick={() => { setDeletePreview(null); setDeleteFeedback(null) }}>关闭</Button>
          ) : (
            <>
              <Button disabled={deletePending} onClick={() => setDeletePreview(null)}>取消</Button>
              {deletePreview && deletePreview.count > 0 ? (
                <Button variant="contained" onClick={() => { const id = deletePreview.actor.id; setDeletePreview(null); navigate(`/actors/${id}`) }}>查看关联影片</Button>
              ) : (
                <Button color="error" variant="contained" disabled={deletePending} onClick={confirmDeleteActor}>{deletePending ? '删除中…' : '确认删除'}</Button>
              )}
            </>
          )}
        </DialogActions>
      </Dialog>

      {/* In-DB Smart Recommendations Dialog */}
      <Dialog open={recOpen} onClose={() => !recBusy && setRecOpen(false)} fullWidth maxWidth="md">
        <DialogTitle>库内识别推荐演员（基于文件夹与标题提取）</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
              <TextField
                size="small"
                fullWidth
                placeholder="筛选候选名称或示例片名…"
                value={recSearch}
                onChange={(e) => setRecSearch(e.target.value)}
              />
              <TextField
                select
                size="small"
                label="识别来源"
                value={recSourceFilter}
                onChange={(e) => setRecSourceFilter(e.target.value as typeof recSourceFilter)}
                sx={{ width: { xs: '100%', sm: 170 }, flexShrink: 0 }}
              >
                <MenuItem value="all">全部来源</MenuItem>
                <MenuItem value="folder">文件夹名识别</MenuItem>
                <MenuItem value="title_bracket">标题括号识别</MenuItem>
                <MenuItem value="western_pattern">欧美片名识别</MenuItem>
              </TextField>
              <Button size="small" variant="outlined" onClick={() => setRecSelected(new Set(filteredRecommendations.map(r => r.name)))} sx={{ flexShrink: 0 }}>
                全选当前
              </Button>
              <Button size="small" variant="text" onClick={clearIgnoredRecommendations} sx={{ flexShrink: 0 }}>
                恢复已忽略
              </Button>
            </Stack>

            {recLoading ? (
              <Typography variant="body2" color="text.secondary" sx={{ py: 3, textAlign: 'center' }}>正在从本地数据库扫描无番号影片线索…</Typography>
            ) : filteredRecommendations.length === 0 ? (
              <Alert severity="info">没有更多匹配的未建档候选演员。</Alert>
            ) : (
              <Stack spacing={1} sx={{ maxHeight: '52vh', overflowY: 'auto', pr: 0.5 }}>
                {filteredRecommendations.map((item) => {
                  const checked = recSelected.has(item.name)
                  const selectedCatId = recCategoryByName[item.name] ?? resolveDefaultCategoryId(item.suggestedCategory)
                  return (
                    <Paper key={item.name} variant="outlined" sx={{ p: 1.25, borderRadius: 2 }}>
                      <Stack spacing={0.75}>
                        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
                          <FormControlLabel
                            control={
                              <Checkbox
                                size="small"
                                checked={checked}
                                onChange={(e) => setRecSelected((prev) => {
                                  const next = new Set(prev)
                                  if (e.target.checked) next.add(item.name)
                                  else next.delete(item.name)
                                  return next
                                })}
                              />
                            }
                            label={
                              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                                <Typography sx={{ fontWeight: 800 }}>{item.name}</Typography>
                                <StatusBadge tone="info" label={item.sourceLabel} />
                                <StatusBadge tone="neutral" label={`${item.movieCount} 部匹配影片`} />
                              </Stack>
                            }
                            sx={{ flex: 1, m: 0 }}
                          />
                          <TextField
                            select
                            size="small"
                            label="放入分类"
                            value={selectedCatId || ''}
                            onChange={(e) => setRecCategoryByName(prev => ({ ...prev, [item.name]: Number(e.target.value) }))}
                            sx={{ width: { xs: '100%', sm: 165 } }}
                          >
                            {categories.map(c => <MenuItem key={c.id} value={c.id}>{c.name}</MenuItem>)}
                          </TextField>
                          <TextField
                            size="small"
                            label="补充别名(可选)"
                            value={recAliasByName[item.name] ?? ''}
                            onChange={(e) => setRecAliasByName(prev => ({ ...prev, [item.name]: e.target.value }))}
                            sx={{ width: { xs: '100%', sm: 160 } }}
                          />
                          <Stack direction="row" spacing={0.5} sx={{ flexShrink: 0 }}>
                            <Button size="small" variant="contained" disabled={recBusy} onClick={() => void adoptItems([item])}>添加</Button>
                            <Button size="small" color="inherit" disabled={recBusy} onClick={() => void ignoreRecommendation(item.name)}>忽略</Button>
                          </Stack>
                        </Stack>
                        {item.sampleTitles.length > 0 && (
                          <Typography variant="caption" color="text.secondary" noWrap title={item.sampleTitles.join('\n')}>
                            示例：{item.sampleTitles.slice(0, 2).join(' ｜ ')}
                          </Typography>
                        )}
                      </Stack>
                    </Paper>
                  )
                })}
              </Stack>
            )}

            <FormControlLabel
              control={<Checkbox size="small" checked={recLinkMovies} onChange={(e) => setRecLinkMovies(e.target.checked)} />}
              label={<Typography variant="body2">添加时自动关联匹配到的影片</Typography>}
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button disabled={recBusy} onClick={() => setRecOpen(false)}>关闭</Button>
          <Button
            variant="contained"
            disabled={recBusy || recSelected.size === 0}
            onClick={() => void adoptItems(recommendations.filter(r => recSelected.has(r.name)))}
          >
            {recBusy ? '添加中…' : `批量添加已选 (${recSelected.size})`}
          </Button>
        </DialogActions>
      </Dialog>
    </WorkspacePage>
  )
}
