import AddRoundedIcon from '@mui/icons-material/AddRounded'
import CleaningServicesRoundedIcon from '@mui/icons-material/CleaningServicesRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import HandymanRoundedIcon from '@mui/icons-material/HandymanRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import MoreVertRoundedIcon from '@mui/icons-material/MoreVertRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import SettingsSuggestRoundedIcon from '@mui/icons-material/SettingsSuggestRounded'
import StarBorderRoundedIcon from '@mui/icons-material/StarBorderRounded'
import StarRoundedIcon from '@mui/icons-material/StarRounded'
import { Alert, Box, Button, Card, CardActionArea, CardActions, CardContent, Checkbox, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, FormControlLabel, IconButton, ListItemIcon, ListItemText, Menu, MenuItem, Paper, Stack, TextField, ToggleButton, ToggleButtonGroup, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { AutoTagBackfillDialog } from '@/components/AutoTagBackfillDialog'
import { useMobileLayout } from '@/hooks/useMobileLayout'
import { UnifiedSearchField } from '@/components/UnifiedSearchField'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { FloatingPagination } from '@/components/workspace/FloatingPagination'
import { WorkspacePage, refreshAction, type WorkspaceAction } from '@/components/workspace/Workspace'
import { useAdaptiveGridPageSize } from '@/components/workspace/useAdaptiveGridPageSize'
import { bridge } from '@/services/bridge'
import { prefetchActorImageTickets, actorAvatarUrl } from '@/services/imageResources'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { getMainScrollTop, scrollMainTo } from '@/utils/mainScroll'
import type { ActorRepairPreview, EmptyActorCleanPreview, EntityCard, FavoriteEntityType, MediaLibrary, TagCategory } from '@/types/media'

const defaultPageSize = 48
const readable = (value: string) => value && !value.includes('\uFFFD') ? value : '名称待修复'
type EntityPageType = 'actors' | 'directors' | 'series' | 'studios' | 'genres' | 'tags' | 'movie-tags'
type EntityBrowseState = { input?: string; query?: string; sort?: string; page?: number; libraryId?: number; actorCategoryId?: number; favoriteOnly?: boolean; scrollY?: number; restoreScroll?: boolean }
const entityBrowseStateKey = (type: EntityPageType) => type === 'movie-tags' ? 'lmm:movie-tag-browse-state' : `lmm:entity-browse-state:${type}`
const readEntityBrowseState = (type: EntityPageType): EntityBrowseState => {
  try { return JSON.parse(sessionStorage.getItem(entityBrowseStateKey(type)) ?? '{}') as EntityBrowseState }
  catch { return {} }
}
const pageMeta: Record<EntityPageType, { title: string; description: string; searchPlaceholder: string; mediaParam: string; mediaNameParam: string; noun: string }> = {
  tags: { title: '自定义标签', description: '浏览用户手动创建和维护的自定义标签。', searchPlaceholder: '搜索自定义标签', mediaParam: 'customTagId', mediaNameParam: 'customTagName', noun: '自定义标签' },
  'movie-tags': { title: '标签', description: '浏览影片已有标签。', searchPlaceholder: '搜索标签', mediaParam: 'movieTagId', mediaNameParam: 'movieTagName', noun: '标签' },
  genres: { title: '标签', description: '按同步标签浏览影片。', searchPlaceholder: '搜索标签', mediaParam: 'genreId', mediaNameParam: 'genreName', noun: '标签' },
  actors: { title: '演员', description: '按作品数量或名称浏览演员及其关联影片。', searchPlaceholder: '搜索演员', mediaParam: 'actorId', mediaNameParam: 'actorName', noun: '演员' },
  directors: { title: '导演', description: '按作品数量或名称浏览导演及其关联影片。', searchPlaceholder: '搜索导演', mediaParam: 'directorId', mediaNameParam: 'directorName', noun: '导演' },
  series: { title: '系列', description: '按作品数量或名称浏览系列及其关联影片。', searchPlaceholder: '搜索系列', mediaParam: 'seriesId', mediaNameParam: 'seriesName', noun: '系列' },
  studios: { title: '厂商', description: '按作品数量或名称浏览厂商及其关联影片。', searchPlaceholder: '搜索厂商', mediaParam: 'studioId', mediaNameParam: 'studioName', noun: '厂商' },
}

export default function EntityPage({ type }: { type: EntityPageType }) {
  const actorMode = type === 'actors'
  const customTagMode = type === 'tags'
  const movieTagMode = type === 'movie-tags'
  const favoriteEntityType: FavoriteEntityType | null =
    type === 'actors' ? 'actor'
      : type === 'genres' ? 'genre'
        : type === 'studios' ? 'studio'
          : type === 'directors' ? 'director'
            : type === 'series' ? 'series'
              : null
  const browseStateKey = entityBrowseStateKey(type)
  const savedBrowseState = useMemo(() => customTagMode ? {} : readEntityBrowseState(type), [customTagMode, type])
  const shouldRestoreScroll = useRef(Boolean(savedBrowseState.restoreScroll && (savedBrowseState.scrollY ?? 0) > 0))
  const savedScrollY = useRef(savedBrowseState.scrollY ?? 0)
  const meta = pageMeta[type]
  const navigate = useNavigate()
  const [items, setItems] = useState<EntityCard[]>([])
  const [libraries, setLibraries] = useState<MediaLibrary[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(savedBrowseState.page ?? 1)
  const { pageSize, gridRef } = useAdaptiveGridPageSize({ defaultPageSize, minCardWidth: actorMode ? 150 : 190, estimatedCardHeight: actorMode ? 192 : 76 })
  const [input, setInput] = useState(savedBrowseState.input ?? '')
  const [query, setQuery] = useState(savedBrowseState.query ?? '')
  const [sort, setSort] = useState(savedBrowseState.sort ?? 'count')
  const [libraryId, setLibraryId] = useState(actorMode ? (savedBrowseState.libraryId ?? 0) : 0)
  const [actorCategoryId, setActorCategoryId] = useState(
    actorMode && savedBrowseState.actorCategoryId === -1 ? -1 : 0,
  )
  const [favoriteOnly, setFavoriteOnly] = useState(Boolean(favoriteEntityType && savedBrowseState.favoriteOnly))
  const [entityCtxMenu, setEntityCtxMenu] = useState<{ mouseX: number; mouseY: number; item: EntityCard } | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [editItem, setEditItem] = useState<EntityCard | null>()
  const [editName, setEditName] = useState('')
  const [creating, setCreating] = useState(false)
  const [deletePreview, setDeletePreview] = useState<{ item: EntityCard; token: string; count: number } | null>(null)
  const [deleteFeedback, setDeleteFeedback] = useState<{ title: string; message: string; canRefreshPreview?: boolean } | null>(null)
  const [deletePending, setDeletePending] = useState(false)
  const deletePendingRef = useRef(false)
  const [actorRepair, setActorRepair] = useState<ActorRepairPreview>()
  const [actorAlias, setActorAlias] = useState('')
  const [actorGender, setActorGender] = useState('')
  const [actorBirthDate, setActorBirthDate] = useState('')
  const [actorDescription, setActorDescription] = useState('')
  const [undoAudit, setUndoAudit] = useState<number>()
  const [profileCompleting, setProfileCompleting] = useState(false)
  const [emptyCleanOpen, setEmptyCleanOpen] = useState(false)
  const [emptyCleanPreview, setEmptyCleanPreview] = useState<EmptyActorCleanPreview | null>(null)
  const [emptyCleanLoading, setEmptyCleanLoading] = useState(false)
  const [emptyCleanBusy, setEmptyCleanBusy] = useState(false)
  const [emptyCleanIncludeCustom, setEmptyCleanIncludeCustom] = useState(false)
  const [emptyCleanIncludeUserEdited, setEmptyCleanIncludeUserEdited] = useState(false)
  const [emptyCleanIncludeFavorites, setEmptyCleanIncludeFavorites] = useState(false)
  const [emptyCleanExcludedIds, setEmptyCleanExcludedIds] = useState<number[]>([])
  const [emptyCleanFilter, setEmptyCleanFilter] = useState('')
  const [emptyCleanError, setEmptyCleanError] = useState('')
  const [suffixBackfilling, setSuffixBackfilling] = useState(false)
  const [autoTagPromptOpen, setAutoTagPromptOpen] = useState(false)
  const { isMobile } = useMobileLayout()
  const [mobileMoreAnchor, setMobileMoreAnchor] = useState<HTMLElement | null>(null)
  const [mobileSearchOpen, setMobileSearchOpen] = useState(false)
  const [tagCategories, setTagCategories] = useState<TagCategory[]>([])
  const [batchTagIds, setBatchTagIds] = useState<number[]>([])
  const [tagCategoryId, setTagCategoryId] = useState<number | '' | 'new'>('')
  const [categoryName, setCategoryName] = useState('')
  const [categoryEditId, setCategoryEditId] = useState<number>()
  const [mergeTagIds, setMergeTagIds] = useState<number[]>([])
  const [mergeName, setMergeName] = useState('')
  const [mergeCategoryId, setMergeCategoryId] = useState<number | ''>('')
  const [mergeDialogOpen, setMergeDialogOpen] = useState(false)
  const [dragCategoryId, setDragCategoryId] = useState<number>()
  const [dragTagId, setDragTagId] = useState<number>()
  const [dragOverCategoryId, setDragOverCategoryId] = useState<number>()

  const loadSeqRef = useRef(0)
  const load = useCallback(() => {
    const seq = ++loadSeqRef.current
    setLoading(true)
    setError('')
    if (customTagMode) {
      bridge.tagGroups()
        .then((groups) => { if (seq === loadSeqRef.current) setTagCategories(groups) })
        .catch((reason: Error) => { if (seq === loadSeqRef.current) setError(reason.message) })
        .finally(() => { if (seq === loadSeqRef.current) setLoading(false) })
      return
    }
    bridge.entities(type, query, sort, pageSize, (page - 1) * pageSize, actorMode && libraryId ? libraryId : undefined, actorMode && actorCategoryId ? actorCategoryId : undefined, Boolean(favoriteEntityType && favoriteOnly))
      .then((result) => { if (seq !== loadSeqRef.current) return; if (actorMode) void prefetchActorImageTickets(result.items.map(item => item.id)); setItems(result.items); setTotal(result.total) })
      .catch((reason: Error) => { if (seq === loadSeqRef.current) setError(reason.message) })
      .finally(() => { if (seq === loadSeqRef.current) setLoading(false) })
  }, [actorCategoryId, actorMode, customTagMode, favoriteEntityType, favoriteOnly, libraryId, page, pageSize, query, sort, type])
  useEffect(load, [load])
  useEffect(() => {
    if (customTagMode) return
    sessionStorage.setItem(browseStateKey, JSON.stringify({
      input,
      query,
      sort,
      page,
      libraryId,
      actorCategoryId,
      favoriteOnly: favoriteEntityType ? favoriteOnly : undefined,
      scrollY: shouldRestoreScroll.current ? savedScrollY.current : undefined,
      restoreScroll: shouldRestoreScroll.current || undefined,
    }))
  }, [actorCategoryId, browseStateKey, customTagMode, favoriteEntityType, favoriteOnly, input, libraryId, page, query, sort])
  useLayoutEffect(() => {
    if (customTagMode || loading || !items.length || !shouldRestoreScroll.current) return
    shouldRestoreScroll.current = false
    const target = savedScrollY.current
    savedScrollY.current = 0
    scrollMainTo(target)
    sessionStorage.setItem(browseStateKey, JSON.stringify({ input, query, sort, page, libraryId, actorCategoryId, favoriteOnly: favoriteEntityType ? favoriteOnly : undefined }))
  }, [actorCategoryId, browseStateKey, customTagMode, favoriteEntityType, favoriteOnly, input, items.length, libraryId, loading, page, query, sort])
  useEffect(() => {
    if (!actorMode) return
    bridge.libraries().then(setLibraries).catch(() => undefined)
  }, [actorMode])
  useEffect(() => {
    if (!customTagMode) return
    const q = query.trim().toLocaleLowerCase()
    const count = tagCategories.filter(category => !category.isSystem).flatMap(category => category.tags).filter(tag => !q || tag.name.toLocaleLowerCase().includes(q)).length
    setTotal(count)
  }, [customTagMode, query, tagCategories])
  const totalPages = Math.max(1, Math.ceil(total / pageSize))
  useEffect(() => { if (!loading && total > 0 && page > totalPages) setPage(totalPages) }, [loading, page, total, totalPages])

  const open = (item: EntityCard) => {
    if (!customTagMode) {
      sessionStorage.setItem(browseStateKey, JSON.stringify({ input, query, sort, page, libraryId, actorCategoryId, scrollY: getMainScrollTop(), restoreScroll: true }))
    }
    if (actorMode) {
      navigate(`/actors/${item.id}`)
      return
    }
    const target = new URLSearchParams({ [meta.mediaParam]: String(item.id), [meta.mediaNameParam]: readable(item.name) })
    navigate(`/media?${target.toString()}`)
  }
  const clearSearch = () => { setInput(''); setQuery(''); setPage(1) }
  const clearFilters = () => { clearSearch(); setSort('count'); setLibraryId(0); setActorCategoryId(0); setFavoriteOnly(false); setBatchTagIds([]) }
  const toggleEntityFavorite = (item: EntityCard) => {
    if (!favoriteEntityType) return
    const nextFavorite = !item.isFavorite
    const prevItems = items
    const prevTotal = total
    setItems((current) => {
      if (!nextFavorite && favoriteOnly) return current.filter(entry => entry.id !== item.id)
      return current.map(entry => entry.id === item.id ? { ...entry, isFavorite: nextFavorite } : entry)
    })
    if (!nextFavorite && favoriteOnly) setTotal(value => Math.max(0, value - 1))
    bridge.setEntityFavorite(favoriteEntityType, item.id, nextFavorite)
      .then((res) => setNotice(res.message))
      .catch((reason: Error) => {
        setItems(prevItems)
        setTotal(prevTotal)
        setError(reason.message)
      })
  }
  const matchesCustomQuery = (name: string) => !query.trim() || name.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase())
  const startCreate = () => { setCreating(true); setEditItem({ id: 0, name: '', movieCount: 0 }); setEditName(''); setTagCategoryId(tagCategories.find(category => !category.isSystem)?.id ?? '') }
  const saveCategory = () => {
    const value = categoryName.trim(); if (!value) return
    const action = categoryEditId ? bridge.updateTagCategory(categoryEditId, value) : bridge.createTagCategory(value)
    action.then((result) => {
      setNotice(result.message)
      if (categoryEditId) setTagCategories(categories => categories.map(category => category.id === categoryEditId ? { ...category, name: value } : category))
      else if ('id' in result) setTagCategories(categories => [...categories, { id: Number(result.id), name: value, sortOrder: Math.max(-1, ...categories.map(category => category.sortOrder)) + 1, isSystem: false, tags: [] }])
      setCategoryName(''); setCategoryEditId(undefined)
    }).catch((reason: Error) => setError(reason.message))
  }
  const mergeTags = () => {
    if (mergeTagIds.length < 2 || !mergeName.trim() || mergeCategoryId === '') return
    bridge.mergeTags(mergeTagIds, mergeName.trim(), mergeCategoryId).then((result) => {
      const allTags = tagCategories.flatMap(category => category.tags)
      const selectedMatches = allTags.filter(tag => mergeTagIds.includes(tag.id) && matchesCustomQuery(tag.name)).length
      const priorTarget = allTags.find(tag => tag.name.trim().toLocaleLowerCase() === mergeName.trim().toLocaleLowerCase())
      const priorTargetMatches = priorTarget && !mergeTagIds.includes(priorTarget.id) && matchesCustomQuery(priorTarget.name) ? 1 : 0
      const newTargetMatches = matchesCustomQuery(mergeName.trim()) ? 1 : 0
      setNotice(result.message); setMergeTagIds([]); setBatchTagIds(ids => ids.filter(id => !mergeTagIds.includes(id))); setMergeName(''); setMergeDialogOpen(false)
      setTotal(value => Math.max(0, value - selectedMatches - priorTargetMatches + newTargetMatches))
      setTagCategories(categories => {
        const targetCategory = categories.find(category => category.id === mergeCategoryId)
        if (!targetCategory) return categories
        const targetTag = targetCategory.tags.find(tag => tag.id === result.targetId)
        const replacement = { id: result.targetId, name: mergeName.trim(), movieCount: result.movieCount, isRating: false, categoryId: mergeCategoryId }
        return categories.map(category => ({ ...category, tags: category.tags.filter(tag => !mergeTagIds.includes(tag.id) && tag.id !== result.targetId).concat(category.id === mergeCategoryId ? [targetTag ? { ...targetTag, name: mergeName.trim(), movieCount: result.movieCount } : replacement] : []) }))
      })
    }).catch((reason: Error) => setError(reason.message))
  }
  const reorderCategory = (categoryId: number) => {
    const categories = tagCategories.filter(category => !category.isSystem)
    const currentIndex = categories.findIndex(category => category.id === categoryId)
    const targetIndex = categories.findIndex(category => category.id === dragOverCategoryId)
    if (currentIndex < 0 || targetIndex < 0 || currentIndex === targetIndex) return
    bridge.reorderTagCategory(categoryId, targetIndex)
      .then((result) => {
        setNotice(result.message)
        const ordered = tagCategories.filter(category => !category.isSystem)
        const from = ordered.findIndex(category => category.id === categoryId)
        const to = ordered.findIndex(category => category.id === dragOverCategoryId)
        if (from >= 0 && to >= 0) { const next = [...ordered]; const [moved] = next.splice(from, 1); next.splice(to, 0, moved); setTagCategories(categories => { const system = categories.filter(category => category.isSystem); return [...system, ...next.map((category, index) => ({ ...category, sortOrder: index + 1 }))] }) }
      })
      .catch((reason: Error) => setError(reason.message))
  }
  const moveTagToCategory = (tagId: number, categoryId: number) => {
    const sourceCategory = tagCategories.find(category => category.tags.some(tag => tag.id === tagId))
    if (!sourceCategory || sourceCategory.id === categoryId) return
    bridge.moveTag(tagId, categoryId)
      .then((result) => { setNotice(result.message); setDragTagId(undefined); setDragOverCategoryId(undefined); setTagCategories(categories => categories.map(category => category.id === categoryId ? { ...category, tags: [...category.tags, ...categories.flatMap(item => item.tags).filter(tag => tag.id === tagId).map(tag => ({ ...tag, categoryId }))].sort((a, b) => b.movieCount - a.movieCount || a.name.localeCompare(b.name)) } : { ...category, tags: category.tags.filter(tag => tag.id !== tagId) })) })
      .catch((reason: Error) => { setError(reason.message); setDragTagId(undefined); setDragOverCategoryId(undefined) })
  }
  const startEdit = (item: EntityCard) => {
    setCreating(false)
    setEditItem(item)
    setEditName(readable(item.name))
    if (actorMode) {
      bridge.actor(item.id)
        .then((actor) => { setEditName(actor.name); setActorAlias(actor.alias || ''); setActorGender(actor.gender === undefined ? '' : String(actor.gender)); setActorBirthDate(actor.birthDate || ''); setActorDescription(actor.description || '') })
        .catch((reason: Error) => setError(reason.message))
    }
  }
  const saveEdit = () => {
    const value = editName.trim()
    if (!value) return
    if (creating && tagCategoryId === 'new') {
      bridge.createTagCategory(value).then((result) => {
        setNotice(result.message); setTagCategories(categories => [...categories, { id: Number(result.id), name: value, sortOrder: Math.max(-1, ...categories.map(category => category.sortOrder)) + 1, isSystem: false, tags: [] }]); setEditItem(null); setCreating(false); setTagCategoryId('')
      }).catch((reason: Error) => setError(reason.message))
      return
    }
    const action = creating
      ? bridge.createTag({ name: value, categoryId: tagCategoryId === '' || tagCategoryId === 'new' ? undefined : tagCategoryId })
      : actorMode
        ? bridge.updateActor(editItem!.id, { name: value, alias: actorAlias, gender: actorGender === '' ? undefined : Number(actorGender), birthDate: actorBirthDate, description: actorDescription })
        : bridge.updateTag(editItem!.id, { name: value })
    action.then((result) => {
      setNotice(result.message); setEditItem(null); setCreating(false)
      if (creating && tagCategoryId !== 'new' && tagCategoryId !== '' && 'id' in result) { setTagCategories(categories => categories.map(category => category.id === tagCategoryId ? { ...category, tags: [...category.tags, { id: Number(result.id), name: value, movieCount: 0, isRating: false, categoryId: tagCategoryId }] } : category)); setTotal(count => count + (matchesCustomQuery(value) ? 1 : 0)) }
      else if (!creating && customTagMode) { setTagCategories(categories => categories.map(category => ({ ...category, tags: category.tags.map(tag => tag.id === editItem?.id ? { ...tag, name: value } : tag) }))); setTotal(count => count + (matchesCustomQuery(value) ? 1 : 0) - (editItem && matchesCustomQuery(editItem.name) ? 1 : 0)) }
      else if (!creating && actorMode && editItem) { setItems(current => current.map(item => item.id === editItem.id ? { ...item, name: value } : item)) }
    }).catch((reason: Error) => setError(reason.message))
  }
  const requestDelete = (item: EntityCard) => {
    setDeleteFeedback(null)
    bridge.previewDeleteTag(item.id)
      .then((preview) => setDeletePreview({ item, token: preview.confirmationToken, count: preview.affectedMovies }))
      .catch((reason: Error) => setDeleteFeedback({ title: '无法删除标签', message: reason.message }))
  }
  const confirmDelete = () => {
    if (!deletePreview || deletePendingRef.current) return
    const target = deletePreview
    deletePendingRef.current = true
    setDeletePending(true)
    bridge.deleteTag(target.item.id, target.token)
      .then((result) => { setNotice(result.message); setUndoAudit(result.auditId); setBatchTagIds(ids => ids.filter(id => id !== target.item.id)); setTagCategories(categories => categories.map(category => ({ ...category, tags: category.tags.filter(tag => tag.id !== target.item.id) }))); if (matchesCustomQuery(target.item.name)) setTotal(value => Math.max(0, value - 1)); setDeletePreview(null); setDeleteFeedback(null) })
      .catch((reason: Error) => {
        const tokenExpired = reason.message.includes('确认令牌无效或已过期')
        setDeleteFeedback({ title: '无法删除标签', message: tokenExpired ? '删除确认已失效或过期。标签尚未删除，请重新获取删除预览后再确认。' : reason.message, canRefreshPreview: tokenExpired })
      })
      .finally(() => { deletePendingRef.current = false; setDeletePending(false) })
  }
  const refreshDeletePreview = () => {
    if (!deletePreview || deletePendingRef.current) return
    const item = deletePreview.item
    deletePendingRef.current = true
    setDeletePending(true)
    setDeleteFeedback(null)
    bridge.previewDeleteTag(item.id)
      .then((preview) => setDeletePreview({ item, token: preview.confirmationToken, count: preview.affectedMovies }))
      .catch((reason: Error) => setDeleteFeedback({ title: '无法重新获取删除预览', message: reason.message, canRefreshPreview: true }))
      .finally(() => { deletePendingRef.current = false; setDeletePending(false) })
  }
  const viewRelatedMovies = () => {
    if (!deletePreview) return
    const target = new URLSearchParams({ customTagId: String(deletePreview.item.id), customTagName: readable(deletePreview.item.name) })
    setDeletePreview(null); navigate(`/media?${target.toString()}`)
  }
  const undoDelete = () => { if (undoAudit) bridge.rollbackOperation(undoAudit).then((result) => { setNotice(result.message); setUndoAudit(undefined); load() }).catch((reason: Error) => setError(reason.message)) }
  const repairActors = () => bridge.previewActorRepair().then((preview) => {
    if (!preview.affectedRelations) {
      setNotice(preview.warnings.join(' ') || '未发现需要修复的演员关系。')
      return
    }
    setActorRepair(preview)
  }).catch((reason: Error) => setError(reason.message))
  const confirmActorRepair = () => {
    if (!actorRepair) return
    bridge.applyActorRepair(actorRepair.confirmationToken).then((result) => { setNotice(result.message); setActorRepair(undefined); load() }).catch((reason: Error) => setError(reason.message))
  }
  const completeActorProfiles = () => {
    if (!actorMode || profileCompleting) return
    setProfileCompleting(true)
    setError('')
    setNotice('正在创建全部演员资料补全任务...')
    bridge.completeActorProfiles(true)
      .then((result) => {
        setNotice(`${result.message} 可在任务中心查看。`)
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setProfileCompleting(false))
  }

  const loadEmptyActorsPreview = (includeCustom: boolean, includeUserEdited: boolean, includeFavorites = emptyCleanIncludeFavorites) => {
    setEmptyCleanLoading(true)
    setEmptyCleanError('')
    bridge.previewEmptyActorsClean(includeCustom, includeUserEdited, includeFavorites)
      .then((preview) => {
        setEmptyCleanPreview(preview)
        setEmptyCleanExcludedIds([])
      })
      .catch((reason: Error) => setEmptyCleanError(reason.message))
      .finally(() => setEmptyCleanLoading(false))
  }

  const openEmptyActorsDialog = () => {
    setEmptyCleanOpen(true)
    setEmptyCleanIncludeCustom(false)
    setEmptyCleanIncludeUserEdited(false)
    setEmptyCleanIncludeFavorites(false)
    setEmptyCleanFilter('')
    setEmptyCleanExcludedIds([])
    loadEmptyActorsPreview(false, false, false)
  }

  const confirmEmptyActorsClean = () => {
    if (!emptyCleanPreview || emptyCleanBusy) return
    const excludedSet = new Set(emptyCleanExcludedIds)
    const remainingCount = Math.max(0, emptyCleanPreview.eligibleCount - emptyCleanExcludedIds.length)
    if (remainingCount === 0) return
    setEmptyCleanBusy(true)
    setEmptyCleanError('')
    const useAllMatching = emptyCleanPreview.truncated
    bridge.cleanEmptyActors(
      useAllMatching
        ? {
            confirmationToken: emptyCleanPreview.confirmationToken,
            includeCustom: emptyCleanIncludeCustom,
            includeUserEdited: emptyCleanIncludeUserEdited,
            includeFavorites: emptyCleanIncludeFavorites,
            allMatching: true,
            excludedIds: emptyCleanExcludedIds,
          }
        : {
            confirmationToken: emptyCleanPreview.confirmationToken,
            includeCustom: emptyCleanIncludeCustom,
            includeUserEdited: emptyCleanIncludeUserEdited,
            includeFavorites: emptyCleanIncludeFavorites,
            actorIds: emptyCleanPreview.items.filter(item => !excludedSet.has(item.id)).map(item => item.id),
          },
    )
      .then((res) => {
        setEmptyCleanOpen(false)
        setEmptyCleanPreview(null)
        setNotice(res.message)
        load()
      })
      .catch((reason: Error) => setEmptyCleanError(reason.message))
      .finally(() => setEmptyCleanBusy(false))
  }

  const backfillSuffixTags = () => {
    if (!customTagMode || suffixBackfilling) return
    setSuffixBackfilling(true)
    setError('')
    bridge.backfillFilenameSuffixTags()
      .then((result) => {
        setAutoTagPromptOpen(false)
        setNotice(result.message)
        load()
      })
      .catch((reason: Error) => {
        setAutoTagPromptOpen(false)
        setError(reason.message)
      })
      .finally(() => setSuffixBackfilling(false))
  }

  const headerSearch = <UnifiedSearchField value={input} onChange={setInput} onSubmit={() => { setPage(1); setQuery(input.trim()) }} onClear={clearSearch} placeholder={meta.searchPlaceholder} sx={customTagMode ? { width: 'min(600px, 100%)', maxWidth: '100%' } : { width: '100%', minWidth: 0, maxWidth: '100%' }}/>
  const filters = <Box sx={{ display: 'flex', alignItems: 'center', gap: customTagMode ? 1.25 : .65, flexWrap: customTagMode ? 'wrap' : { xs: 'wrap', md: 'nowrap' }, minWidth: 0, width: '100%', overflowX: 'visible' }}>
    {actorMode && <TextField select size="small" label="媒体库" value={libraryId} onChange={(event) => { setPage(1); setLibraryId(Number(event.target.value)) }} sx={{ width: { xs: 'auto', md: 156 }, flex: { xs: '1 1 calc(50% - 4px)', md: '0 0 auto' }, minWidth: 0, '& .MuiInputBase-root': { height: { xs: 32, md: 40 } } }}><MenuItem value={0}>全部媒体库</MenuItem>{libraries.map((library) => <MenuItem key={library.id} value={library.id}>{library.name}</MenuItem>)}</TextField>}
    <TextField select size="small" label="排序" value={sort} onChange={(event) => { setPage(1); setSort(event.target.value) }} sx={customTagMode ? { width: 150 } : { width: { xs: 'auto', md: 132 }, flex: { xs: '1 1 calc(50% - 4px)', md: '0 0 auto' }, minWidth: 0, '& .MuiInputBase-root': { height: { xs: 32, md: 40 } } }}>
      {favoriteEntityType && <MenuItem value="favorite">收藏优先</MenuItem>}
      <MenuItem value="count">作品数量</MenuItem>
      <MenuItem value="name">名称排序</MenuItem>
    </TextField>
    {favoriteEntityType && !actorMode && (
      <ToggleButton
        value="favorite-only"
        selected={favoriteOnly}
        size="small"
        onChange={() => { setPage(1); setFavoriteOnly(value => !value) }}
        sx={{
          height: { xs: 32, md: 40 },
          px: 1.25,
          borderRadius: 1.5,
          whiteSpace: 'nowrap',
          gap: 0.5,
          flex: '0 0 auto',
          borderColor: favoriteOnly ? 'warning.main' : 'divider',
          color: favoriteOnly ? 'warning.main' : 'text.primary',
        }}
      >
        {favoriteOnly ? <StarRoundedIcon sx={{ fontSize: 17 }}/> : <StarBorderRoundedIcon sx={{ fontSize: 17 }}/>}
        <span>仅看收藏</span>
      </ToggleButton>
    )}
    {actorMode && (
      <ToggleButtonGroup
        exclusive
        size="small"
        value={favoriteOnly ? 'favorites' : actorCategoryId === -1 ? 'custom' : 'all'}
        onChange={(_, next: 'all' | 'favorites' | 'custom' | null) => {
          if (!next) return
          setPage(1)
          if (next === 'favorites') {
            setFavoriteOnly(true)
            setActorCategoryId(0)
          } else if (next === 'custom') {
            setFavoriteOnly(false)
            setActorCategoryId(-1)
          } else {
            setFavoriteOnly(false)
            setActorCategoryId(0)
          }
        }}
        sx={{
          flexWrap: 'nowrap',
          flex: '0 0 auto',
          gap: .6,
          '& .MuiToggleButtonGroup-grouped': {
            mx: 0,
            border: 1,
            borderColor: 'divider',
            borderRadius: 1.5,
            whiteSpace: 'nowrap',
            px: 1.15,
            height: { xs: 30, md: 36 },
          },
          '& .MuiToggleButton-root.Mui-selected': {
            bgcolor: 'primary.main',
            color: 'primary.contrastText',
            borderColor: 'primary.main',
            '&:hover': { bgcolor: 'primary.dark' },
          },
        }}
      >
        <ToggleButton value="all">全部</ToggleButton>
        <ToggleButton value="favorites">收藏</ToggleButton>
        <ToggleButton value="custom">自定义</ToggleButton>
      </ToggleButtonGroup>
    )}
  </Box>

  const stats = customTagMode ? <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
    <StatusBadge tone="info" label={`${total} 个${meta.noun}`}/>
    {query && <StatusBadge tone="warning" label={`搜索：${query}`}/>}
  </Stack> : undefined
  const description = customTagMode ? meta.description : actorMode ? `共 ${total} 位演员` : `共 ${total} 个${meta.noun}`
  const icon = actorMode ? <GroupsRoundedIcon/> : <LocalOfferRoundedIcon/>
  const primaryActions: WorkspaceAction[] | undefined = actorMode
    ? [
      { key: 'custom-actors', label: '自定义演员管理', icon: <SettingsSuggestRoundedIcon/>, variant: 'outlined', onClick: () => navigate('/actors/custom') },
      { key: 'clean-empty-actors', label: '清理空演员', icon: <CleaningServicesRoundedIcon/>, variant: 'outlined', onClick: openEmptyActorsDialog },
      { key: 'repair', label: '检查关系', icon: <HandymanRoundedIcon/>, variant: 'outlined', onClick: repairActors },
      { key: 'complete-profiles', label: profileCompleting ? '创建中' : '补全全部演员', icon: <GroupsRoundedIcon/>, variant: 'outlined', disabled: profileCompleting, onClick: completeActorProfiles },
    ]
    : customTagMode
      ? [
        { key: 'create', label: '新建标签', icon: <AddRoundedIcon/>, variant: 'outlined', onClick: startCreate },
        { key: 'suffix-backfill', label: suffixBackfilling ? '识别补全中…' : '按文件名后缀补全标签', icon: <LocalOfferRoundedIcon/>, variant: 'outlined', disabled: suffixBackfilling, onClick: () => setAutoTagPromptOpen(true) },
        { key: 'merge', label: '合并标签', icon: <GroupsRoundedIcon/>, variant: 'outlined', disabled: batchTagIds.length < 2, onClick: () => { setMergeTagIds(batchTagIds); setMergeCategoryId(tagCategories.find(category => !category.isSystem)?.id ?? ''); setMergeDialogOpen(true) } },
      ]
      : movieTagMode
        ? [{ key: 'custom-tags', label: '自定义标签管理', icon: <SettingsSuggestRoundedIcon/>, variant: 'outlined', onClick: () => navigate('/tags/custom') }]
      : undefined

  const allActions: WorkspaceAction[] = [...(primaryActions ?? []), refreshAction(load)]
  const activeFilterCount = (query ? 1 : 0) + (sort !== 'count' ? 1 : 0) + (libraryId ? 1 : 0) + (actorCategoryId ? 1 : 0) + (favoriteOnly ? 1 : 0)
  const entityGridAndDialogs = <>
    {notice && <Alert severity="info" onClose={() => setNotice('')} action={undoAudit ? <Button color="inherit" size="small" onClick={undoDelete}>撤销</Button> : undefined} sx={{ mb: 2 }}>{notice}</Alert>}
    {customTagMode && <>
      {batchTagIds.length > 0 && <Alert severity="info" sx={{ mb: 2 }} action={<Button color="inherit" size="small" onClick={() => setBatchTagIds([])}>清除选择</Button>}>已选择 {batchTagIds.length} 个普通标签。点击“合并标签”可将它们合并。</Alert>}
      <Box sx={{ display: 'flex', gap: 1.5, alignItems: 'flex-start', overflowX: 'auto', pb: 1, mb: 2 }}>
        {tagCategories.filter(category => !category.isSystem).map((category) => {
          const tags = category.tags.filter(tag => !query.trim() || tag.name.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase()))
          return <Card key={category.id} onDragOver={(event) => { event.preventDefault(); setDragOverCategoryId(current => current === category.id ? current : category.id) }} onDragLeave={(event) => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDragOverCategoryId(undefined) }} onDrop={(event) => { event.preventDefault(); if (dragTagId) moveTagToCategory(dragTagId, category.id); else if (dragCategoryId) reorderCategory(dragCategoryId); setDragCategoryId(undefined); setDragOverCategoryId(undefined) }} sx={{ width: 250, flex: '0 0 250px', minWidth: 250, border: dragOverCategoryId === category.id ? 2 : 1, borderColor: dragOverCategoryId === category.id ? 'primary.main' : 'divider', transition: 'border-color .15s' }}>
            <CardContent sx={{ p: 1, '&:last-child': { pb: 1 } }}>
              <Box draggable={categoryEditId !== category.id} onDragStart={() => setDragCategoryId(category.id)} onDragEnd={() => { setDragCategoryId(undefined); setDragOverCategoryId(undefined) }} sx={{ cursor: categoryEditId === category.id ? 'default' : 'grab', p: 1, mb: 1, borderRadius: 1.5, bgcolor: 'action.hover', '&:active': { cursor: 'grabbing' } }}>
                {categoryEditId === category.id ? <Stack direction="row" spacing={.5} sx={{ alignItems: 'center' }}><TextField autoFocus size="small" value={categoryName} onChange={(event) => setCategoryName(event.target.value)} error={!categoryName.trim()} sx={{ flex: 1 }} /><Button size="small" disabled={!categoryName.trim()} onMouseDown={(event) => event.stopPropagation()} onClick={(event) => { event.stopPropagation(); saveCategory() }}>保存</Button><Button size="small" onMouseDown={(event) => event.stopPropagation()} onClick={(event) => { event.stopPropagation(); setCategoryEditId(undefined); setCategoryName('') }}>取消</Button></Stack> : <Stack direction="row" spacing={.5} sx={{ alignItems: 'center' }}><Box sx={{ flex: 1, minWidth: 0 }}><Typography noWrap sx={{ fontWeight: 900 }} title={category.name}>{category.name}</Typography><Typography variant="caption" color="text.secondary">{category.tags.length} 个标签 · 拖动标题调整顺序</Typography></Box><Tooltip title="改名"><IconButton size="small" onMouseDown={(event) => event.stopPropagation()} onClick={(event) => { event.stopPropagation(); setCategoryEditId(category.id); setCategoryName(category.name) }}><EditRoundedIcon sx={{ fontSize: 16 }} /></IconButton></Tooltip>{category.tags.length === 0 && <Tooltip title="删除空分类"><IconButton size="small" color="error" onMouseDown={(event) => event.stopPropagation()} onClick={(event) => { event.stopPropagation(); bridge.deleteTagCategory(category.id).then(result => { setNotice(result.message); setTagCategories(categories => categories.filter(item => item.id !== category.id)) }).catch((reason: Error) => setDeleteFeedback({ title: '无法删除分类', message: reason.message })) }}><DeleteOutlineRoundedIcon sx={{ fontSize: 16 }} /></IconButton></Tooltip>}</Stack>}
              </Box>
              <Stack spacing={.5}>
                {tags.map(tag => <Box key={tag.id} draggable onDragStart={(event) => { event.stopPropagation(); setDragTagId(tag.id) }} onDragEnd={() => { setDragTagId(undefined); setDragOverCategoryId(undefined) }} onClick={() => setBatchTagIds(value => value.includes(tag.id) ? value.filter(id => id !== tag.id) : [...value, tag.id])} sx={{ display: 'flex', alignItems: 'center', gap: .5, minHeight: 38, px: .65, py: .25, borderRadius: 1, border: 1, borderColor: batchTagIds.includes(tag.id) ? 'primary.main' : 'divider', bgcolor: batchTagIds.includes(tag.id) ? 'action.selected' : 'background.paper', cursor: 'grab', userSelect: 'none', '&:hover': { bgcolor: 'action.hover' } }}>
                    <Typography noWrap title={readable(tag.name)} sx={{ flex: 1, minWidth: 0, fontWeight: 700, fontSize: '.86rem' }}>{readable(tag.name)}</Typography><Typography variant="caption" color="text.secondary" sx={{ whiteSpace: 'nowrap' }}>{tag.movieCount}</Typography>
                    <Tooltip title="编辑"><IconButton size="small" sx={{ p: .35 }} onMouseDown={(event) => event.stopPropagation()} onMouseUp={(event) => event.stopPropagation()} onClick={(event) => { event.stopPropagation(); startEdit({ id: tag.id, name: tag.name, movieCount: tag.movieCount }) }}><EditRoundedIcon sx={{ fontSize: 16 }} /></IconButton></Tooltip>
                    <Tooltip title="删除"><IconButton size="small" sx={{ p: .35 }} color="error" onMouseDown={(event) => event.stopPropagation()} onMouseUp={(event) => event.stopPropagation()} onClick={(event) => { event.stopPropagation(); requestDelete({ id: tag.id, name: tag.name, movieCount: tag.movieCount }) }}><DeleteOutlineRoundedIcon sx={{ fontSize: 16 }} /></IconButton></Tooltip>
                  </Box>)}
                {!tags.length && <Typography variant="body2" color="text.secondary" sx={{ py: 1 }}>没有匹配标签</Typography>}
              </Stack>
            </CardContent>
          </Card>
        })}
      </Box>
      <Dialog open={mergeDialogOpen} onClose={() => setMergeDialogOpen(false)} fullWidth maxWidth="xs"><DialogTitle>合并标签</DialogTitle><DialogContent dividers><Typography variant="body2" color="text.secondary" sx={{ mb: .75 }}>已选择 {mergeTagIds.length} 个标签</Typography><Box sx={{ display: 'flex', flexWrap: 'wrap', gap: .75, mb: 1.5 }}>{mergeTagIds.map(id => { const tag = tagCategories.flatMap(category => category.tags).find(item => item.id === id); return tag ? <Box key={tag.id} sx={{ px: 1, py: .4, border: 1, borderColor: 'divider', borderRadius: 1.5, bgcolor: 'action.hover' }}>{tag.name}</Box> : null })}</Box><TextField autoFocus fullWidth size="small" label="合并后的新名称" value={mergeName} onChange={(event) => setMergeName(event.target.value)} sx={{ mb: 1.5 }} /><TextField select fullWidth size="small" label="合并后所属分类" value={mergeCategoryId} onChange={(event) => setMergeCategoryId(Number(event.target.value))}>{tagCategories.filter(category => !category.isSystem).map(category => <MenuItem key={category.id} value={category.id}>{category.name}</MenuItem>)}</TextField><Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 1 }}>将保留来源标签的全部影片关联，并自动去重。</Typography></DialogContent><DialogActions><Button onClick={() => setMergeDialogOpen(false)}>取消</Button><Button variant="contained" disabled={mergeTagIds.length < 2 || !mergeName.trim() || mergeCategoryId === ''} onClick={mergeTags}>保存</Button></DialogActions></Dialog>
    </>}    {!customTagMode && (items.length ? <Box ref={gridRef} sx={{ display: 'grid', gridTemplateColumns: actorMode ? { xs: 'repeat(4,minmax(0,1fr))', sm: 'repeat(5,minmax(0,1fr))', md: 'repeat(auto-fill,minmax(min(100%,150px),1fr))' } : { xs: 'repeat(2,minmax(0,1fr))', md: 'repeat(auto-fill,minmax(min(100%,155px),1fr))' }, gap: { xs: 0.65, md: 1.25 }, pb: total > pageSize ? { xs: 9, md: 10 } : 0 }}>
      {items.map((item) => <Card key={item.id} sx={{
        position: 'relative',
        display: 'flex',
        flexDirection: 'column',
        minWidth: 0,
        border: favoriteEntityType && item.isFavorite ? 1 : undefined,
        borderColor: favoriteEntityType && item.isFavorite ? 'warning.main' : undefined,
        '&:hover .card-fav-btn, &:focus-within .card-fav-btn': { opacity: 1, pointerEvents: 'auto' },
      }}>
        <CardActionArea
          onClick={() => open(item)}
          onContextMenu={favoriteEntityType ? (event) => { event.preventDefault(); event.stopPropagation(); setEntityCtxMenu({ mouseX: event.clientX, mouseY: event.clientY, item }) } : undefined}
          sx={{ flex: 1 }}
        >
          <CardContent sx={{ p: { xs: 0.65, md: 2 }, '&:last-child': { pb: { xs: 0.7, md: 2 } }, display: 'flex', flexDirection: actorMode ? 'column' : 'row', alignItems: 'center', gap: { xs: 0.45, md: 1.25 }, textAlign: actorMode ? 'center' : 'left' }}>
            {actorMode ? <ResourceAvatar src={actorAvatarUrl(item.id)} alt={readable(item.name)} sx={{ width: { xs: 46, md: 82 }, height: { xs: 46, md: 82 }, bgcolor: 'action.selected' }}>{icon}</ResourceAvatar> : <Box sx={{ width: { xs: 28, md: 38 }, height: { xs: 28, md: 38 }, borderRadius: 1.5, bgcolor: 'action.hover', color: 'primary.main', display: 'grid', placeItems: 'center', flexShrink: 0 }}>{icon}</Box>}
            <Box sx={{ minWidth: 0, width: actorMode ? '100%' : 'auto', flex: 1 }}><Typography noWrap sx={{ fontWeight: { xs: 700, md: 800 }, fontSize: { xs: '0.75rem', md: '1rem' } }}>{readable(item.name)}</Typography><Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block', fontSize: { xs: '0.65rem', md: '0.75rem' } }}>{item.movieCount} 部影片</Typography></Box>
          </CardContent>
        </CardActionArea>
        {favoriteEntityType && (
          <Tooltip title={item.isFavorite ? '取消收藏' : '加入收藏'}>
            <IconButton
              className="card-fav-btn"
              size="small"
              aria-label={item.isFavorite ? `取消收藏${readable(item.name)}` : `收藏${readable(item.name)}`}
              onClick={(event) => { event.stopPropagation(); toggleEntityFavorite(item) }}
              sx={theme => ({
                position: 'absolute',
                top: 4,
                right: 4,
                zIndex: 2,
                width: 24,
                height: 24,
                p: 0,
                bgcolor: 'background.paper',
                border: 1,
                borderColor: item.isFavorite ? 'warning.main' : 'divider',
                color: item.isFavorite ? 'warning.main' : 'text.secondary',
                opacity: item.isFavorite ? 1 : { xs: 0.72, md: 0 },
                pointerEvents: item.isFavorite ? 'auto' : { xs: 'auto', md: 'none' },
                transition: theme.transitions.create(['opacity', 'border-color', 'color'], { duration: theme.transitions.duration.shortest }),
                '&:hover': { opacity: 1, pointerEvents: 'auto', color: 'warning.main', borderColor: 'warning.main', bgcolor: 'background.paper' },
              })}
            >
              {item.isFavorite ? <StarRoundedIcon sx={{ fontSize: 16 }}/> : <StarBorderRoundedIcon sx={{ fontSize: 16 }}/>}
            </IconButton>
          </Tooltip>
        )}
        {(actorMode || customTagMode) && <CardActions sx={{ display: actorMode ? { xs: 'none', md: 'flex' } : 'flex', justifyContent: 'flex-end', pt: 0, pb: { xs: 0.5, md: 1 }, px: { xs: 0.5, md: 1 } }}><Tooltip title="编辑"><IconButton size="small" onClick={() => startEdit(item)}><EditRoundedIcon fontSize="small"/></IconButton></Tooltip>{customTagMode && <Tooltip title="删除"><IconButton size="small" color="error" onClick={() => requestDelete(item)}><DeleteOutlineRoundedIcon fontSize="small"/></IconButton></Tooltip>}</CardActions>}
      </Card>)}
    </Box> : <EmptyState title={favoriteOnly ? '暂无收藏内容' : '没有匹配内容'} description={favoriteOnly ? `在详情页或本页点亮星标即可收藏${meta.noun}。` : '尝试清除搜索条件。'}/>)}
    {!customTagMode && total > pageSize && <FloatingPagination page={page} totalPages={totalPages} loading={loading} onPageChange={(value) => { setPage(value); scrollMainTo(0, 'smooth') }}/>}
    <Dialog open={Boolean(editItem)} onClose={() => { setEditItem(null); setCreating(false); setTagCategoryId('') }} fullWidth maxWidth={actorMode ? 'sm' : 'xs'}><DialogTitle>{creating ? (tagCategoryId === 'new' ? '新建主分类' : '新建标签') : `编辑${actorMode ? '演员' : '标签'}`}</DialogTitle><DialogContent dividers><TextField autoFocus fullWidth margin="normal" label={creating && tagCategoryId === 'new' ? '主分类名称' : '名称'} placeholder={creating && tagCategoryId === 'new' ? '输入新的主分类名称' : undefined} value={editName} onChange={(event) => setEditName(event.target.value)} slotProps={{ htmlInput: { maxLength: 100 } }}/>{customTagMode && creating && <TextField select fullWidth margin="normal" label="所属分类" value={tagCategoryId} onChange={(event) => setTagCategoryId(event.target.value === 'new' ? 'new' : Number(event.target.value))}>{tagCategories.filter(category => !category.isSystem).map(category => <MenuItem key={category.id} value={category.id}>{category.name}</MenuItem>)}<MenuItem value="new">＋ 新建主分类</MenuItem></TextField>}{actorMode && <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 160px' }, gap: 1.5 }}><TextField label="别名" value={actorAlias} onChange={(event) => setActorAlias(event.target.value)}/><TextField select label="性别" value={actorGender} onChange={(event) => setActorGender(event.target.value)}><MenuItem value="">未设置</MenuItem><MenuItem value="0">未知</MenuItem><MenuItem value="1">男</MenuItem><MenuItem value="2">女</MenuItem></TextField><TextField label="生日" type="date" value={actorBirthDate.slice(0, 10)} onChange={(event) => setActorBirthDate(event.target.value)} slotProps={{ inputLabel: { shrink: true } }}/><TextField label="简介" multiline minRows={3} value={actorDescription} onChange={(event) => setActorDescription(event.target.value)} sx={{ gridColumn: { sm: '1 / -1' } }}/></Box>}</DialogContent><DialogActions><Button onClick={() => { setEditItem(null); setCreating(false); setTagCategoryId('') }}>取消</Button><Button variant="contained" disabled={!editName.trim() || (customTagMode && creating && tagCategoryId === '')} onClick={saveEdit}>保存</Button></DialogActions></Dialog>
    <Dialog open={Boolean(deletePreview || deleteFeedback)} onClose={() => { if (deletePending) return; setDeletePreview(null); setDeleteFeedback(null) }} fullWidth maxWidth="xs"><DialogTitle>{deleteFeedback?.title ?? (deletePreview && deletePreview.count > 0 ? '无法删除标签' : '确认删除标签')}</DialogTitle><DialogContent dividers><DialogContentText>{deletePending ? '正在处理，请稍候…' : deleteFeedback?.message ?? (deletePreview && deletePreview.count > 0 ? `标签“${deletePreview.item.name}”当前关联 ${deletePreview.count} 部影片，不能直接删除。请先处理这些影片的标签关联。` : `确定删除标签“${deletePreview?.item.name ?? ''}”吗？该标签目前没有关联影片。`)}</DialogContentText></DialogContent><DialogActions>{deleteFeedback ? <><Button disabled={deletePending} onClick={() => { setDeletePreview(null); setDeleteFeedback(null) }}>关闭</Button>{deleteFeedback.canRefreshPreview && <Button variant="contained" disabled={deletePending || !deletePreview} onClick={refreshDeletePreview}>{deletePending ? '正在获取…' : '重新获取删除预览'}</Button>}</> : <><Button disabled={deletePending} onClick={() => setDeletePreview(null)}>取消</Button>{deletePreview && deletePreview.count > 0 ? <Button variant="contained" disabled={deletePending} onClick={viewRelatedMovies}>查看关联影片</Button> : <Button color="error" variant="contained" disabled={deletePending} onClick={confirmDelete}>{deletePending ? '删除中…' : '确认删除'}</Button>}</>}</DialogActions></Dialog>
    <Dialog open={Boolean(actorRepair)} onClose={() => setActorRepair(undefined)} fullWidth maxWidth="sm"><DialogTitle>修复演员关系？</DialogTitle><DialogContent dividers><Alert severity="warning" sx={{ mb: 1.5 }}>将修复 {actorRepair?.affectedRelations ?? 0} 条 ActorID=0 关系。</Alert>{actorRepair?.warnings.map((warning) => <Typography key={warning} variant="body2">{warning}</Typography>)}</DialogContent><DialogActions><Button onClick={() => setActorRepair(undefined)}>取消</Button><Button color="warning" variant="contained" onClick={confirmActorRepair}>确认修复</Button></DialogActions></Dialog>
    {actorMode && <Dialog open={emptyCleanOpen} onClose={() => { if (!emptyCleanBusy) setEmptyCleanOpen(false) }} fullWidth maxWidth="sm">
      <DialogTitle>清理 0 部影片的空演员</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.25}>
          <Alert severity="info">仅清理全库真实关联影片数为 0 的演员（离线或停用媒体库中的影片仍计入关联，绝不误删）；关联的本地头像文件不会直接硬删，而是转入「孤立资源」受控回收。</Alert>
          {emptyCleanError && <Alert severity="error">{emptyCleanError}</Alert>}
          {emptyCleanLoading && !emptyCleanPreview ? (
            <Box sx={{ py: 3, display: 'grid', placeItems: 'center' }}><CircularProgress size={28}/></Box>
          ) : emptyCleanPreview && (
            <>
              <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
                <Chip size="small" color={emptyCleanPreview.eligibleCount > 0 ? 'warning' : 'success'} label={`本次可清理 ${Math.max(0, emptyCleanPreview.eligibleCount - emptyCleanExcludedIds.length)} 位`}/>
                <Chip size="small" variant="outlined" label={`系统/同步 ${emptyCleanPreview.systemCount} 位`}/>
                <Chip size="small" variant="outlined" label={`已保护自定义 ${emptyCleanPreview.customCount} 位`}/>
                <Chip size="small" variant="outlined" label={`已保护手工编辑资料 ${emptyCleanPreview.userEditedCount} 位`}/>
                <Chip size="small" variant="outlined" color="warning" label={`已保护收藏 ${emptyCleanPreview.favoriteCount ?? 0} 位`}/>
                {emptyCleanPreview.avatarFileCount > 0 && <Chip size="small" variant="outlined" color="info" label={`头像转孤立资源 ${emptyCleanPreview.avatarFileCount} 个`}/>}
              </Stack>
              <Stack direction="column" spacing={0.25}>
                <FormControlLabel
                  control={<Checkbox size="small" checked={emptyCleanIncludeCustom} disabled={emptyCleanLoading || emptyCleanBusy} onChange={(e) => { const next = e.target.checked; setEmptyCleanIncludeCustom(next); loadEmptyActorsPreview(next, emptyCleanIncludeUserEdited, emptyCleanIncludeFavorites) }}/>}
                  label={`同时包含 0 影片的自定义演员 (${emptyCleanPreview.customCount})`}
                />
                <FormControlLabel
                  control={<Checkbox size="small" checked={emptyCleanIncludeUserEdited} disabled={emptyCleanLoading || emptyCleanBusy} onChange={(e) => { const next = e.target.checked; setEmptyCleanIncludeUserEdited(next); loadEmptyActorsPreview(emptyCleanIncludeCustom, next, emptyCleanIncludeFavorites) }}/>}
                  label={`同时包含已手工编辑资料的演员 (${emptyCleanPreview.userEditedCount})`}
                />
                <FormControlLabel
                  control={<Checkbox size="small" checked={emptyCleanIncludeFavorites} disabled={emptyCleanLoading || emptyCleanBusy} onChange={(e) => { const next = e.target.checked; setEmptyCleanIncludeFavorites(next); loadEmptyActorsPreview(emptyCleanIncludeCustom, emptyCleanIncludeUserEdited, next) }}/>}
                  label={`同时包含已收藏的演员 (${emptyCleanPreview.favoriteCount ?? 0})`}
                />
              </Stack>
              {emptyCleanPreview.eligibleCount === 0 ? (
                <Typography variant="body2" color="text.secondary" sx={{ py: 1 }}>当前没有符合条件的 0 部影片空演员。</Typography>
              ) : (
                <>
                  <TextField
                    size="small"
                    placeholder="按演员姓名或别名筛选预览列表"
                    value={emptyCleanFilter}
                    onChange={(e) => setEmptyCleanFilter(e.target.value)}
                  />
                  {emptyCleanPreview.truncated && (
                    <Typography variant="caption" color="text.secondary">共 {emptyCleanPreview.eligibleCount} 位，下方展示前 500 位（确认后将清理全部未取消勾选的匹配项）。</Typography>
                  )}
                  <Box sx={{ maxHeight: 280, overflowY: 'auto', border: 1, borderColor: 'divider', borderRadius: 1, p: .75 }}>
                    <Stack spacing={.25}>
                      {emptyCleanPreview.items
                        .filter(item => {
                          const q = emptyCleanFilter.trim().toLocaleLowerCase()
                          if (!q) return true
                          return item.name.toLocaleLowerCase().includes(q) || (item.alias ?? '').toLocaleLowerCase().includes(q)
                        })
                        .map(item => {
                          const checked = !emptyCleanExcludedIds.includes(item.id)
                          return <Box key={item.id} sx={{ display: 'flex', alignItems: 'center', gap: .75, px: .5, py: .25, borderRadius: 1, '&:hover': { bgcolor: 'action.hover' } }}>
                            <Checkbox
                              size="small"
                              checked={checked}
                              disabled={emptyCleanBusy}
                              onChange={(_, nextChecked) => {
                                setEmptyCleanExcludedIds(prev => nextChecked ? prev.filter(id => id !== item.id) : prev.includes(item.id) ? prev : [...prev, item.id])
                              }}
                            />
                            <Typography variant="body2" sx={{ fontWeight: 700, minWidth: 0, flex: '1 1 auto' }} noWrap>{readable(item.name)}</Typography>
                            {item.alias && <Typography variant="caption" color="text.secondary" noWrap sx={{ maxWidth: 160 }}>{item.alias}</Typography>}
                            {item.isCustom && <Chip size="small" variant="outlined" label="自定义"/>}
                            {item.hasUserEditedProfile && <Chip size="small" variant="outlined" color="info" label="已编辑"/>}
                            {item.isFavorite && <Chip size="small" variant="outlined" color="warning" label="已收藏"/>}
                            {item.hasAvatar && <Chip size="small" variant="outlined" label="含头像"/>}
                          </Box>
                        })}
                    </Stack>
                  </Box>
                </>
              )}
            </>
          )}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setEmptyCleanOpen(false)} disabled={emptyCleanBusy}>取消</Button>
        <Button
          color="error"
          variant="contained"
          disabled={emptyCleanLoading || emptyCleanBusy || !emptyCleanPreview || Math.max(0, emptyCleanPreview.eligibleCount - emptyCleanExcludedIds.length) === 0}
          onClick={confirmEmptyActorsClean}
        >
          {emptyCleanBusy ? '清理中…' : `确认清理 (${emptyCleanPreview ? Math.max(0, emptyCleanPreview.eligibleCount - emptyCleanExcludedIds.length) : 0})`}
        </Button>
      </DialogActions>
    </Dialog>}
    {customTagMode && <AutoTagBackfillDialog open={autoTagPromptOpen} running={suffixBackfilling} onClose={() => setAutoTagPromptOpen(false)} onConfirm={backfillSuffixTags}/>}
    <Menu
      open={Boolean(entityCtxMenu)}
      onClose={() => setEntityCtxMenu(null)}
      anchorReference="anchorPosition"
      anchorPosition={entityCtxMenu ? { top: entityCtxMenu.mouseY, left: entityCtxMenu.mouseX } : undefined}
    >
      {entityCtxMenu && (
        <MenuItem onClick={() => { const target = entityCtxMenu.item; setEntityCtxMenu(null); toggleEntityFavorite(target) }}>
          <ListItemIcon sx={{ minWidth: 32, color: entityCtxMenu.item.isFavorite ? 'warning.main' : 'inherit' }}>
            {entityCtxMenu.item.isFavorite ? <StarRoundedIcon fontSize="small"/> : <StarBorderRoundedIcon fontSize="small"/>}
          </ListItemIcon>
          <ListItemText primary={entityCtxMenu.item.isFavorite ? `取消收藏「${readable(entityCtxMenu.item.name)}」` : `收藏${meta.noun}「${readable(entityCtxMenu.item.name)}」`}/>
        </MenuItem>
      )}
    </Menu>
  </>

  if (isMobile && !customTagMode) {
    return <Box sx={{ minWidth: 0 }}>
      <Paper variant="outlined" data-list-toolbar sx={{ px: 1.25, py: 0.75, borderRadius: 2, mb: 1, width: '100%', boxSizing: 'border-box' }}>
        <Stack spacing={0.75}>
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.75, minHeight: 36 }}>
            <Typography variant="subtitle1" noWrap sx={{ fontWeight: 900, minWidth: 0 }}>{meta.title}</Typography>
            <Typography variant="caption" color="text.secondary" sx={{ flexShrink: 0 }}>{description}</Typography>
            <Stack direction="row" spacing={0.5} sx={{ ml: 'auto', alignItems: 'center', flexShrink: 0 }}>
              <IconButton size="small" aria-label="页内搜索" color={mobileSearchOpen || query ? 'primary' : 'default'} onClick={() => setMobileSearchOpen(value => !value)}>
                <SearchRoundedIcon fontSize="small"/>
              </IconButton>
              {activeFilterCount > 0 && <Button size="small" onClick={clearFilters} sx={{ minWidth: 0, px: 0.75 }}>清空</Button>}
              <IconButton size="small" aria-label="更多页面操作" onClick={(event) => setMobileMoreAnchor(event.currentTarget)}>
                <MoreVertRoundedIcon fontSize="small"/>
              </IconButton>
            </Stack>
          </Box>
          {(mobileSearchOpen || Boolean(query)) && (
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.5 }}>
              <Box sx={{ flex: 1, minWidth: 0 }}>{headerSearch}</Box>
              {!query && <IconButton size="small" aria-label="收起搜索" onClick={() => setMobileSearchOpen(false)}><CloseRoundedIcon fontSize="small"/></IconButton>}
            </Box>
          )}
          {filters}
        </Stack>
      </Paper>
      <Menu anchorEl={mobileMoreAnchor} open={Boolean(mobileMoreAnchor)} onClose={() => setMobileMoreAnchor(null)}>
        {allActions.map((action) => (
          <MenuItem key={action.key} disabled={action.disabled} onClick={() => { setMobileMoreAnchor(null); action.onClick() }}>
            {action.icon && <ListItemIcon sx={{ minWidth: 32 }}>{action.icon}</ListItemIcon>}
            <ListItemText primary={action.label}/>
          </MenuItem>
        ))}
      </Menu>
      {error && <Alert severity="error" sx={{ mb: 1.5 }}>{error}</Alert>}
      {loading && items.length === 0 ? <Box sx={{ minHeight: 280, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box> : entityGridAndDialogs}
    </Box>
  }

  return <WorkspacePage listToolbar={!customTagMode} title={meta.title} description={description} stats={stats} headerSearch={headerSearch}
    filters={filters} activeFilterCount={activeFilterCount} onClearFilters={clearFilters} loading={loading && items.length === 0} error={error}
    primaryActions={primaryActions}
    secondaryActions={[refreshAction(load)]}>
    {entityGridAndDialogs}
  </WorkspacePage>
}
