import AddRoundedIcon from '@mui/icons-material/AddRounded'
import AutoFixHighRoundedIcon from '@mui/icons-material/AutoFixHighRounded'
import BusinessRoundedIcon from '@mui/icons-material/BusinessRounded'
import CategoryRoundedIcon from '@mui/icons-material/CategoryRounded'
import CheckBoxOutlineBlankRoundedIcon from '@mui/icons-material/CheckBoxOutlineBlankRounded'
import CheckBoxRoundedIcon from '@mui/icons-material/CheckBoxRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import MergeTypeRoundedIcon from '@mui/icons-material/MergeTypeRounded'
import MoreVertRoundedIcon from '@mui/icons-material/MoreVertRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import StarBorderRoundedIcon from '@mui/icons-material/StarBorderRounded'
import StarRoundedIcon from '@mui/icons-material/StarRounded'
import UnfoldLessRoundedIcon from '@mui/icons-material/UnfoldLessRounded'
import UnfoldMoreRoundedIcon from '@mui/icons-material/UnfoldMoreRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, IconButton, ListItemIcon, ListItemText, Menu, MenuItem, Paper, Stack, TextField, ToggleButton, ToggleButtonGroup, Tooltip, Typography } from '@mui/material'
import { alpha } from '@mui/material/styles'
import { ReactNode, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { TagDuplicatesDialog } from '@/components/TagDuplicatesDialog'
import { getTagBadgeVisual } from '@/utils/tagVisuals'
import { UnifiedSearchField } from '@/components/UnifiedSearchField'
import { FloatingPagination } from '@/components/workspace/FloatingPagination'
import { WorkspacePage, refreshAction, type WorkspaceAction } from '@/components/workspace/Workspace'
import { MOVIE_WALL_DISPLAY_UPDATED_EVENT, movieWallBrowseMode, readCachedMovieWallDisplay, type MovieWallDisplaySettings } from '@/components/workspace/movieWallDisplay'
import { useAdaptiveGridPageSize } from '@/components/workspace/useAdaptiveGridPageSize'
import { ScrollTopFab } from '@/components/BackToTopFab'
import { useMobileLayout } from '@/hooks/useMobileLayout'
import { bridge, invalidateBridgeCache } from '@/services/bridge'
import { showToast } from '@/services/toast'
import { CustomTagsBoard, type CustomTagsBoardHandle } from '@/pages/EntityPage'
import { getMainScrollContainer, getMainScrollTop, scrollMainTo } from '@/utils/mainScroll'
import type { EntityCard, FavoriteEntityType, MediaLibrary, TagCategory } from '@/types/media'

type CrossMergeSelection = { kind: 'genre' | 'tag'; id: number; name: string; movieCount: number }

const defaultPageSize = 48
const stateKey = 'lmm.tags.categoryPage'

type CategoryKey = 'all' | 'directors' | 'genres' | 'series' | 'studios' | 'tags'
type SortKey = 'custom' | 'count' | 'count-asc' | 'name' | 'name-desc' | 'favorite'
type EntityType = 'directors' | 'genres' | 'series' | 'studios' | 'tags'
type DisplayEntityCard = EntityCard & { categoryKey?: CategoryKey }

const favTypeForCategory = (key?: CategoryKey): FavoriteEntityType | null =>
  key === 'genres' ? 'genre'
    : key === 'studios' ? 'studio'
      : key === 'directors' ? 'director'
        : key === 'series' ? 'series'
          : null

interface CategoryMeta {
  label: string
  apiType: EntityType
  mediaParam: string
  mediaNameParam: string
  noun: string
  icon: ReactNode
}

interface SavedState {
  category?: CategoryKey
  sort?: SortKey
  libraryId?: number
  favoriteOnly?: boolean
  query?: string
  input?: string
  page?: number
  loadedCount?: number
  scrollY?: number
  restoreScroll?: boolean
}

const categories: Record<CategoryKey, CategoryMeta> = {
  all: { label: '全部', apiType: 'genres', mediaParam: 'genreId', mediaNameParam: 'genreName', noun: '标签', icon: <CategoryRoundedIcon/> },
  directors: { label: '导演', apiType: 'directors', mediaParam: 'directorId', mediaNameParam: 'directorName', noun: '导演', icon: <GroupsRoundedIcon/> },
  genres: { label: '标签', apiType: 'genres', mediaParam: 'genreId', mediaNameParam: 'genreName', noun: '标签', icon: <CategoryRoundedIcon/> },
  series: { label: '系列', apiType: 'series', mediaParam: 'seriesId', mediaNameParam: 'seriesName', noun: '系列', icon: <MovieRoundedIcon/> },
  studios: { label: '厂商', apiType: 'studios', mediaParam: 'studioId', mediaNameParam: 'studioName', noun: '厂商', icon: <BusinessRoundedIcon/> },
  tags: { label: '自定义', apiType: 'tags', mediaParam: 'customTagId', mediaNameParam: 'customTagName', noun: '自定义标签', icon: <LocalOfferRoundedIcon/> },
}

const readable = (value: string) => value && !value.includes('\uFFFD') ? value : '名称待修复'

export default function TagCategoriesPage() {
  const saved = useMemo(readSavedState, [])
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()
  const urlCategory = searchParams.get('category') as CategoryKey | null
  const initialCategory: CategoryKey = urlCategory && urlCategory in categories ? urlCategory : (saved.category ?? 'all')

  const [items, setItems] = useState<DisplayEntityCard[]>([])
  const [total, setTotal] = useState(0)
  const [libraries, setLibraries] = useState<MediaLibrary[]>([])
  const [category, setCategory] = useState<CategoryKey>(initialCategory)
  useEffect(() => {
    if (!urlCategory || !(urlCategory in categories)) return
    setCategory(urlCategory)
    setPage(1)
    const next = new URLSearchParams(searchParams)
    next.delete('category')
    setSearchParams(next, { replace: true })
  }, [searchParams, setSearchParams, urlCategory])
  const [sort, setSort] = useState<SortKey>(
    initialCategory === 'tags'
      ? (saved.sort === 'favorite' || !saved.sort || saved.sort === 'count' ? 'custom' : saved.sort)
      : (saved.sort === 'custom' || !saved.sort ? 'count' : saved.sort),
  )
  const [libraryId, setLibraryId] = useState(saved.libraryId ?? 0)
  const [favoriteOnly, setFavoriteOnly] = useState(Boolean(saved.favoriteOnly && initialCategory !== 'tags'))
  const [input, setInput] = useState(saved.input ?? '')
  const [query, setQuery] = useState(saved.query ?? '')
  const [page, setPage] = useState(saved.page ?? 1)
  const { pageSize, gridRef } = useAdaptiveGridPageSize({ defaultPageSize, minCardWidth: 260, estimatedCardHeight: 76 })
  const { isMobile } = useMobileLayout()
  const [mobileSearchOpen, setMobileSearchOpen] = useState(false)
  const [mobileMoreAnchor, setMobileMoreAnchor] = useState<HTMLElement | null>(null)
  const [tagCtxMenu, setTagCtxMenu] = useState<{ mouseX: number; mouseY: number; item: DisplayEntityCard; favType: FavoriteEntityType } | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const restoreScroll = useRef(saved.restoreScroll === true)
  const pendingScrollY = useRef(saved.scrollY ?? 0)
  const restoreLoadedCountRef = useRef<number>(saved.restoreScroll && (saved.loadedCount ?? 0) > 0 ? (saved.loadedCount ?? 0) : 0)
  const [waterfall, setWaterfall] = useState<boolean>(() => movieWallBrowseMode(readCachedMovieWallDisplay()) === 'waterfall')
  const [loadingMore, setLoadingMore] = useState(false)
  const [showBackToTop, setShowBackToTop] = useState(false)
  const loadingMoreRef = useRef(false)
  const waterfallSentinelRef = useRef<HTMLDivElement | null>(null)
  const loadSeq = useRef(0)
  const customTagsRef = useRef<CustomTagsBoardHandle>(null)
  const [customTagTotal, setCustomTagTotal] = useState(0)
  const [customTagBusy, setCustomTagBusy] = useState<{ suffixBackfilling: boolean; mergeMode: boolean; selectedCount: number; allCollapsed?: boolean }>({ suffixBackfilling: false, mergeMode: false, selectedCount: 0, allCollapsed: false })

  const customTabActive = category === 'tags'
  const meta = categories[category]
  const supportsFavorites = !customTabActive && (category === 'all' || favTypeForCategory(category) !== null)

  useEffect(() => {
    const cached = readCachedMovieWallDisplay()
    if (cached) {
      setWaterfall(movieWallBrowseMode(cached) === 'waterfall')
    } else {
      bridge.allSettings()
        .then((s) => setWaterfall(movieWallBrowseMode(s.movieWallDisplay) === 'waterfall'))
        .catch(() => undefined)
    }
    const onDisplayUpdated = (event: Event) => {
      const detail = (event as CustomEvent<MovieWallDisplaySettings>).detail
      setWaterfall(movieWallBrowseMode(detail ?? readCachedMovieWallDisplay()) === 'waterfall')
    }
    window.addEventListener(MOVIE_WALL_DISPLAY_UPDATED_EVENT, onDisplayUpdated)
    return () => window.removeEventListener(MOVIE_WALL_DISPLAY_UPDATED_EVENT, onDisplayUpdated)
  }, [])

  useEffect(() => {
    if (!waterfall || customTabActive) {
      setShowBackToTop(false)
      return
    }
    const update = () => setShowBackToTop(getMainScrollTop() > 600)
    update()
    const main = getMainScrollContainer()
    main?.addEventListener('scroll', update, { passive: true })
    window.addEventListener('scroll', update, { passive: true })
    return () => {
      main?.removeEventListener('scroll', update)
      window.removeEventListener('scroll', update)
    }
  }, [customTabActive, waterfall])

  const load = useCallback(() => {
    if (customTabActive) {
      customTagsRef.current?.refresh()
      setLoading(false)
      return
    }
    const seq = ++loadSeq.current
    loadingMoreRef.current = false
    setLoadingMore(false)
    setError('')
    setLoading(true)
    const requestLimit = waterfall
      ? Math.min(Math.max(pageSize, restoreLoadedCountRef.current), 480)
      : pageSize
    const requestOffset = waterfall ? 0 : (page - 1) * pageSize
    if (waterfall) restoreLoadedCountRef.current = 0
    if (category === 'all') {
      const types = favoriteOnly ? 'directors,genres,series,studios' : 'directors,genres,series,studios,custom-tags'
      bridge.entitiesAll(query, sort, requestLimit, requestOffset, libraryId || undefined, types, favoriteOnly)
        .then((result) => {
          if (seq !== loadSeq.current) return
          const mapped: DisplayEntityCard[] = result.items.map(item => ({
            ...item,
            categoryKey: (item.entityType === 'custom-tags' ? 'tags' : item.entityType) as CategoryKey,
          }))
          setItems(mapped)
          setTotal(result.total)
        })
        .catch((reason: Error) => { if (seq === loadSeq.current) setError(reason.message) })
        .finally(() => { if (seq === loadSeq.current) setLoading(false) })
      return
    }
    bridge.entities(meta.apiType, query, sort, requestLimit, requestOffset, libraryId || undefined, undefined, Boolean(supportsFavorites && favoriteOnly))
      .then((result) => { if (seq === loadSeq.current) { setItems(result.items); setTotal(result.total) } })
      .catch((reason: Error) => { if (seq === loadSeq.current) setError(reason.message) })
      .finally(() => { if (seq === loadSeq.current) setLoading(false) })
  }, [category, customTabActive, favoriteOnly, libraryId, meta.apiType, page, pageSize, query, sort, supportsFavorites, waterfall])

  const hasMoreWaterfall = waterfall && !customTabActive && items.length < total
  const loadMoreWaterfall = useCallback(() => {
    if (!hasMoreWaterfall || loading || loadingMoreRef.current) return
    loadingMoreRef.current = true
    setLoadingMore(true)
    const seq = loadSeq.current
    const offset = items.length
    const finish = () => {
      if (seq === loadSeq.current) {
        loadingMoreRef.current = false
        setLoadingMore(false)
      }
    }
    if (category === 'all') {
      const types = favoriteOnly ? 'directors,genres,series,studios' : 'directors,genres,series,studios,custom-tags'
      bridge.entitiesAll(query, sort, pageSize, offset, libraryId || undefined, types, favoriteOnly)
        .then((result) => {
          if (seq !== loadSeq.current) return
          const mapped: DisplayEntityCard[] = result.items.map(item => ({
            ...item,
            categoryKey: (item.entityType === 'custom-tags' ? 'tags' : item.entityType) as CategoryKey,
          }))
          setItems((prev) => {
            const seen = new Set(prev.map(x => `${x.categoryKey ?? category}-${x.id}`))
            const appended = mapped.filter(x => !seen.has(`${x.categoryKey ?? category}-${x.id}`))
            return appended.length > 0 ? [...prev, ...appended] : prev
          })
          setTotal(result.total)
        })
        .catch((reason: Error) => { if (seq === loadSeq.current) setError(reason.message) })
        .finally(finish)
      return
    }
    bridge.entities(meta.apiType, query, sort, pageSize, offset, libraryId || undefined, undefined, Boolean(supportsFavorites && favoriteOnly))
      .then((result) => {
        if (seq !== loadSeq.current) return
        setItems((prev) => {
          const seen = new Set(prev.map(x => x.id))
          const appended = result.items.filter(x => !seen.has(x.id))
          return appended.length > 0 ? [...prev, ...appended] : prev
        })
        setTotal(result.total)
      })
      .catch((reason: Error) => { if (seq === loadSeq.current) setError(reason.message) })
      .finally(finish)
  }, [category, favoriteOnly, hasMoreWaterfall, items.length, libraryId, loading, meta.apiType, pageSize, query, sort, supportsFavorites])

  useEffect(() => {
    if (!hasMoreWaterfall || loading) return
    const node = waterfallSentinelRef.current
    if (!node || typeof IntersectionObserver === 'undefined') return
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some(e => e.isIntersecting)) loadMoreWaterfall()
      },
      { rootMargin: '320px 0px' },
    )
    observer.observe(node)
    return () => observer.disconnect()
  }, [hasMoreWaterfall, loadMoreWaterfall, loading])

  useEffect(() => {
    if (!customTabActive) load()
    else setLoading(false)
  }, [customTabActive, load])
  useEffect(() => { bridge.libraries().then(setLibraries).catch(() => undefined) }, [])
  const totalPages = Math.max(1, Math.ceil(total / pageSize))
  useEffect(() => { if (!customTabActive && !loading && total > 0 && page > totalPages) setPage(totalPages) }, [customTabActive, loading, page, total, totalPages])
  useEffect(() => {
    window.sessionStorage.setItem(stateKey, JSON.stringify({
      category, sort, libraryId, favoriteOnly, input, query, page,
      loadedCount: waterfall ? items.length : undefined,
      ...(restoreScroll.current ? { scrollY: pendingScrollY.current, restoreScroll: true } : {}),
    }))
  }, [category, favoriteOnly, input, items.length, libraryId, page, query, sort, waterfall])
  useLayoutEffect(() => {
    if (customTabActive || !restoreScroll.current || loading || error || items.length === 0) return
    restoreScroll.current = false
    scrollMainTo(pendingScrollY.current, 'auto')
    window.sessionStorage.setItem(stateKey, JSON.stringify({ category, sort, libraryId, favoriteOnly, input, query, page, loadedCount: waterfall ? items.length : undefined }))
  }, [category, customTabActive, error, favoriteOnly, input, items.length, libraryId, loading, page, query, sort, waterfall])

  const selectCategory = (next: CategoryKey) => {
    setCategory(next)
    setPage(1)
    if (next === 'tags') {
      if (favoriteOnly) setFavoriteOnly(false)
      if (sort === 'favorite' || sort === 'count') setSort('custom')
    } else if (sort === 'custom') {
      setSort('count')
    }
  }
  const clearSearch = () => { setInput(''); setQuery(''); setPage(1) }
  const clearFilters = () => { setLibraryId(0); setCategory('all'); setSort('count'); setFavoriteOnly(false); clearSearch() }
  const toggleCardFavorite = (item: DisplayEntityCard, favType: FavoriteEntityType) => {
    const nextFavorite = !item.isFavorite
    const prevItems = items
    const prevTotal = total
    const itemCat = item.categoryKey ?? category
    setItems((current) => {
      if (!nextFavorite && favoriteOnly)
        return current.filter(entry => !(entry.id === item.id && (entry.categoryKey ?? category) === itemCat))
      return current.map(entry =>
        entry.id === item.id && (entry.categoryKey ?? category) === itemCat
          ? { ...entry, isFavorite: nextFavorite }
          : entry)
    })
    if (!nextFavorite && favoriteOnly) setTotal(value => Math.max(0, value - 1))
    bridge.setEntityFavorite(favType, item.id, nextFavorite)
      .then((res) => showToast({ message: res.message, severity: 'success' }))
      .catch((reason: Error) => {
        setItems(prevItems)
        setTotal(prevTotal)
        showToast({ message: reason.message, severity: 'error' })
      })
  }
  const open = (item: DisplayEntityCard) => {
    const itemMeta = categories[item.categoryKey ?? category]
    const target = new URLSearchParams({ [itemMeta.mediaParam]: String(item.id), [itemMeta.mediaNameParam]: readable(item.name) })
    const library = libraries.find((value) => value.id === libraryId)
    if (library) {
      target.set('libraryId', String(library.id))
      target.set('libraryName', library.name)
    }
    window.sessionStorage.setItem(stateKey, JSON.stringify({ category, sort, libraryId, favoriteOnly, input, query, page, loadedCount: waterfall ? items.length : undefined, scrollY: getMainScrollTop(), restoreScroll: true }))
    navigate(`/media?${target.toString()}`)
  }
  const dirty = libraryId !== 0 || category !== 'all' || sort !== 'count' || favoriteOnly || Boolean(query)
  const displayCount = customTabActive ? customTagTotal : total
  const selectedLibrary = useMemo(() => libraries.find(value => value.id === libraryId), [libraries, libraryId])

  const [crossMergeMode, setCrossMergeMode] = useState(false)
  const [crossSelected, setCrossSelected] = useState<CrossMergeSelection[]>([])
  const [crossMergeOpen, setCrossMergeOpen] = useState(false)
  const [crossMergeName, setCrossMergeName] = useState('')
  const [crossMergeTarget, setCrossMergeTarget] = useState('genre')
  const [crossMergeSubmitting, setCrossMergeSubmitting] = useState(false)
  const [tagCategoryGroups, setTagCategoryGroups] = useState<TagCategory[]>([])
  const [deleteGenreTarget, setDeleteGenreTarget] = useState<DisplayEntityCard | null>(null)
  const [deletingGenre, setDeletingGenre] = useState(false)
  const [duplicatesOpen, setDuplicatesOpen] = useState(false)

  const canCrossMergeTab = category === 'all' || category === 'genres'
  useEffect(() => {
    if (!canCrossMergeTab && crossMergeMode) {
      setCrossMergeMode(false)
      setCrossSelected([])
    }
  }, [canCrossMergeTab, crossMergeMode])

  const mergeKindForCard = (item: DisplayEntityCard): 'genre' | 'tag' | null => {
    const key = item.categoryKey ?? category
    if (key === 'genres') return 'genre'
    if (key === 'tags') return 'tag'
    return null
  }
  const toggleCrossSelect = (item: DisplayEntityCard) => {
    const kind = mergeKindForCard(item)
    if (!kind) {
      showToast({ message: '仅支持合并「标签」与「自定义标签」类型的条目。', severity: 'info' })
      return
    }
    setCrossSelected((prev) => {
      const exists = prev.some(entry => entry.kind === kind && entry.id === item.id)
      if (exists) return prev.filter(entry => !(entry.kind === kind && entry.id === item.id))
      return [...prev, { kind, id: item.id, name: readable(item.name), movieCount: item.movieCount }]
    })
  }
  const openCrossMergeDialog = () => {
    if (crossSelected.length < 2) {
      showToast({ message: '请先选择至少 2 个标签（可自由混选主标签与自定义标签）。', severity: 'info' })
      return
    }
    setCrossMergeName(crossSelected[0].name)
    setCrossMergeTarget(crossSelected[0].kind === 'genre' ? 'genre' : 'tag:0')
    setCrossMergeOpen(true)
    void bridge.tagGroups().then(groups => setTagCategoryGroups(groups.filter(g => !g.isSystem))).catch(() => undefined)
  }
  const submitCrossMerge = async () => {
    if (crossSelected.length < 2 || !crossMergeName.trim() || crossMergeSubmitting) return
    setCrossMergeSubmitting(true)
    try {
      const isGenreTarget = crossMergeTarget === 'genre'
      const categoryId = isGenreTarget ? null : Number(crossMergeTarget.replace('tag:', ''))
      const result = await bridge.crossMergeTags({
        sources: crossSelected.map(s => ({ kind: s.kind, id: s.id })),
        targetKind: isGenreTarget ? 'genre' : 'tag',
        targetName: crossMergeName.trim(),
        targetCategoryId: isGenreTarget ? null : (Number.isFinite(categoryId) ? categoryId : 0),
      })
      invalidateBridgeCache('/api/entities')
      invalidateBridgeCache('/api/tags/groups')
      showToast({ message: result.message, severity: 'success' })
      setCrossMergeOpen(false)
      setCrossMergeMode(false)
      setCrossSelected([])
      load()
    } catch (reason) {
      showToast({ message: reason instanceof Error ? reason.message : '合并标签失败', severity: 'error' })
    } finally {
      setCrossMergeSubmitting(false)
    }
  }
  const confirmDeleteGenre = async () => {
    if (!deleteGenreTarget || deletingGenre) return
    setDeletingGenre(true)
    try {
      const result = await bridge.deleteGenre(deleteGenreTarget.id)
      invalidateBridgeCache('/api/entities')
      showToast({ message: result.message, severity: 'success' })
      setItems(prev => prev.filter(entry => !((entry.categoryKey ?? category) === 'genres' && entry.id === deleteGenreTarget.id)))
      setTotal(prev => Math.max(0, prev - 1))
      setCrossSelected(prev => prev.filter(entry => !(entry.kind === 'genre' && entry.id === deleteGenreTarget.id)))
      setDeleteGenreTarget(null)
    } catch (reason) {
      showToast({ message: reason instanceof Error ? reason.message : '删除标签失败', severity: 'error' })
    } finally {
      setDeletingGenre(false)
    }
  }

  const customTagActions: WorkspaceAction[] = customTabActive ? [
    { key: 'create-tag', label: '新建标签', icon: <AddRoundedIcon/>, variant: 'contained', guideTarget: 'tags-custom-create', onClick: () => customTagsRef.current?.openCreate() },
    {
      key: 'toggle-collapse-all',
      label: customTagBusy.allCollapsed ? '全部展开' : '全部折叠',
      icon: customTagBusy.allCollapsed ? <UnfoldMoreRoundedIcon/> : <UnfoldLessRoundedIcon/>,
      variant: 'outlined',
      onClick: () => customTagsRef.current?.toggleCollapseAll(),
    },
    { key: 'duplicate-tags', label: '整理重复标签', icon: <AutoFixHighRoundedIcon/>, variant: 'outlined', guideTarget: 'tags-duplicates', onClick: () => setDuplicatesOpen(true) },
    { key: 'suffix-backfill', label: customTagBusy.suffixBackfilling ? '识别补全中…' : '后缀补全标签', icon: <LocalOfferRoundedIcon/>, variant: 'outlined', guideTarget: 'tags-custom-suffix', disabled: customTagBusy.suffixBackfilling, onClick: () => customTagsRef.current?.openSuffixBackfill() },
    {
      key: 'merge-tags',
      label: customTagBusy.mergeMode
        ? (customTagBusy.selectedCount >= 2 ? `合并所选 (${customTagBusy.selectedCount})` : '退出合并')
        : '合并标签',
      icon: <MergeTypeRoundedIcon/>,
      variant: customTagBusy.mergeMode && customTagBusy.selectedCount >= 2 ? 'contained' : 'outlined',
      onClick: () => customTagsRef.current?.toggleMergeMode(),
    },
  ] : canCrossMergeTab ? [
    { key: 'duplicate-tags', label: '整理重复标签', icon: <AutoFixHighRoundedIcon/>, variant: 'outlined', guideTarget: 'tags-duplicates', onClick: () => setDuplicatesOpen(true) },
    {
      key: 'cross-merge-tags',
      label: crossMergeMode
        ? (crossSelected.length >= 2 ? `合并所选 (${crossSelected.length})` : '退出合并')
        : '跨类型合并',
      icon: <MergeTypeRoundedIcon/>,
      variant: crossMergeMode && crossSelected.length >= 2 ? 'contained' : 'outlined',
      onClick: () => {
        if (!crossMergeMode) {
          setCrossMergeMode(true)
          setCrossSelected([])
        } else if (crossSelected.length >= 2) {
          openCrossMergeDialog()
        } else {
          setCrossMergeMode(false)
          setCrossSelected([])
        }
      },
    },
  ] : []

  const headerSearch = <UnifiedSearchField value={input} onChange={setInput} onSubmit={() => { setPage(1); setQuery(input.trim()) }} onClear={clearSearch} placeholder={`搜索${meta.noun}`} sx={{ width: '100%', minWidth: 0, maxWidth: '100%' }}/>
  const filters = <Stack direction="row" spacing={0.75} useFlexGap sx={{ alignItems: 'center', flexWrap: 'nowrap', minWidth: 0, overflowX: 'visible' }}>
    <TextField select size="small" label="媒体库" value={libraryId} onChange={(event) => { setPage(1); setLibraryId(Number(event.target.value)) }} sx={{ width: 148, flex: '0 0 auto', '& .MuiInputBase-root': { height: 40 } }}>
      <MenuItem value={0}>全部媒体库</MenuItem>
      {libraries.map((library) => <MenuItem key={library.id} value={library.id}>{library.name}</MenuItem>)}
    </TextField>
    <TextField select size="small" label="排序" value={sort} onChange={(event) => { setPage(1); setSort(event.target.value as SortKey) }} sx={{ width: 140, flex: '0 0 auto', '& .MuiInputBase-root': { height: 40 } }}>
      {customTabActive && <MenuItem value="custom">自定义顺序</MenuItem>}
      {supportsFavorites && <MenuItem value="favorite">收藏优先</MenuItem>}
      <MenuItem value="count">影片数倒序</MenuItem>
      <MenuItem value="count-asc">影片数正序</MenuItem>
      <MenuItem value="name">名称升序</MenuItem>
      <MenuItem value="name-desc">名称降序</MenuItem>
    </TextField>
    {supportsFavorites && (
      <TextField
        select
        size="small"
        label="收藏"
        value={favoriteOnly ? 'favorite' : 'all'}
        onChange={(event) => { setPage(1); setFavoriteOnly(event.target.value === 'favorite') }}
        sx={{ width: 112, flex: '0 0 auto', '& .MuiInputBase-root': { height: 40 } }}
      >
        <MenuItem value="all">全部</MenuItem>
        <MenuItem value="favorite">已收藏</MenuItem>
      </TextField>
    )}
    <ToggleButtonGroup exclusive size="small" value={category} onChange={(_, next) => next && selectCategory(next as CategoryKey)} sx={{ flexWrap: 'nowrap', flex: '0 0 auto', gap: 0.75, '& .MuiToggleButtonGroup-grouped': { mx: 0, border: 1, borderColor: 'divider', borderRadius: 1.5, whiteSpace: 'nowrap', px: 1, height: 36 } }}>
      {(Object.keys(categories) as CategoryKey[]).map((key) => <ToggleButton key={key} value={key}>{categories[key].label}</ToggleButton>)}
    </ToggleButtonGroup>
  </Stack>

  const customTagsContent = (
    <CustomTagsBoard
      ref={customTagsRef}
      query={query}
      sort={sort}
      libraryId={libraryId}
      libraryName={selectedLibrary?.name ?? ''}
      onSortCustom={() => setSort('custom')}
      onTotalChange={setCustomTagTotal}
      onBusyChange={setCustomTagBusy}
    />
  )

  if (isMobile) {
    return <Box sx={{ minWidth: 0 }}>
      <Paper variant="outlined" data-list-toolbar sx={{ px: 1, py: 0.65, borderRadius: 2, mb: 0.85, width: '100%', boxSizing: 'border-box' }}>
        <Stack spacing={0.65}>
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.65, minHeight: 32 }}>
            <Typography variant="subtitle1" noWrap sx={{ fontWeight: 800, minWidth: 0 }}>标签</Typography>
            <Typography variant="caption" color="text.secondary" sx={{ flexShrink: 0 }}>{!customTabActive && loading && items.length === 0 ? '加载中…' : `共 ${displayCount} 个${category === 'all' ? '分类项' : meta.noun}`}</Typography>
            <Stack direction="row" spacing={0.35} sx={{ ml: 'auto', alignItems: 'center', flexShrink: 0 }}>
              <IconButton size="small" aria-label="页内搜索" color={mobileSearchOpen || query ? 'primary' : 'default'} onClick={() => setMobileSearchOpen(value => !value)}>
                <SearchRoundedIcon fontSize="small"/>
              </IconButton>
              {dirty && <Button size="small" onClick={clearFilters} sx={{ minWidth: 0, px: 0.75 }}>清空</Button>}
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
          <ToggleButtonGroup
            exclusive
            size="small"
            value={category}
            onChange={(_, next) => next && selectCategory(next as CategoryKey)}
            sx={{
              display: 'flex', flexWrap: 'nowrap', overflowX: 'auto', gap: 0.5, scrollbarWidth: 'none', '&::-webkit-scrollbar': { display: 'none' },
              '& .MuiToggleButtonGroup-grouped': { mx: 0, border: 1, borderColor: 'divider', borderRadius: 1.5, whiteSpace: 'nowrap', px: 1, height: 28, fontSize: '0.74rem', flexShrink: 0 },
            }}
          >
            {(Object.keys(categories) as CategoryKey[]).map((key) => <ToggleButton key={key} value={key}>{categories[key].label}</ToggleButton>)}
          </ToggleButtonGroup>
          <Box sx={{ display: 'grid', gridTemplateColumns: supportsFavorites ? 'repeat(3, minmax(0, 1fr))' : 'repeat(2, minmax(0, 1fr))', gap: 0.75, pt: 0.45 }}>
            <TextField select size="small" label="媒体库" value={libraryId} onChange={(event) => { setPage(1); setLibraryId(Number(event.target.value)) }} sx={{ minWidth: 0, '& .MuiInputBase-root': { height: 32 } }}>
              <MenuItem value={0}>全部媒体库</MenuItem>
              {libraries.map((library) => <MenuItem key={library.id} value={library.id}>{library.name}</MenuItem>)}
            </TextField>
            <TextField select size="small" label="排序" value={sort} onChange={(event) => { setPage(1); setSort(event.target.value as SortKey) }} sx={{ minWidth: 0, '& .MuiInputBase-root': { height: 32 } }}>
              {customTabActive && <MenuItem value="custom">自定义顺序</MenuItem>}
              {supportsFavorites && <MenuItem value="favorite">收藏优先</MenuItem>}
              <MenuItem value="count">影片数倒序</MenuItem>
              <MenuItem value="count-asc">影片数正序</MenuItem>
              <MenuItem value="name">名称升序</MenuItem>
              <MenuItem value="name-desc">名称降序</MenuItem>
            </TextField>
            {supportsFavorites && (
              <TextField
                select
                size="small"
                label="收藏"
                value={favoriteOnly ? 'favorite' : 'all'}
                onChange={(event) => { setPage(1); setFavoriteOnly(event.target.value === 'favorite') }}
                sx={{ minWidth: 0, '& .MuiInputBase-root': { height: 32 } }}
              >
                <MenuItem value="all">全部</MenuItem>
                <MenuItem value="favorite">已收藏</MenuItem>
              </TextField>
            )}
          </Box>
        </Stack>
      </Paper>
      <Menu anchorEl={mobileMoreAnchor} open={Boolean(mobileMoreAnchor)} onClose={() => setMobileMoreAnchor(null)}>
        {customTagActions.map((action) => (
          <MenuItem key={action.key} disabled={action.disabled} onClick={() => { setMobileMoreAnchor(null); action.onClick() }}>
            {action.icon && <ListItemIcon sx={{ minWidth: 32 }}>{action.icon}</ListItemIcon>}
            <ListItemText primary={action.label}/>
          </MenuItem>
        ))}
        <MenuItem onClick={() => { setMobileMoreAnchor(null); invalidateBridgeCache('/api/entities'); load() }}>
          <ListItemIcon sx={{ minWidth: 32 }}><RefreshRoundedIcon fontSize="small"/></ListItemIcon>
          <ListItemText primary="刷新"/>
        </MenuItem>
      </Menu>
      {error && <Alert severity="error" sx={{ mb: 1 }}>{error}</Alert>}
      {customTabActive ? customTagsContent : (
        loading && items.length === 0 ? <Box sx={{ minHeight: 240, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box> : (
          items.length ? <Box ref={gridRef} sx={{ display: 'grid', gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: 0.65 }}>
            {items.map((item) => {
              const itemCategory = item.categoryKey ?? category
              const cardFavType = favTypeForCategory(itemCategory)
              const visual = getTagBadgeVisual(item.name, itemCategory)
              return <Card key={`${itemCategory}-${item.id}`} variant="outlined" sx={{
                position: 'relative',
                minWidth: 0,
                contentVisibility: 'auto',
                containIntrinsicSize: 'auto 64px',
                borderColor: cardFavType && item.isFavorite ? 'warning.main' : undefined,
              }}>
                <CardActionArea
                  onClick={() => open(item)}
                  onContextMenu={cardFavType ? (event) => { event.preventDefault(); event.stopPropagation(); setTagCtxMenu({ mouseX: event.clientX, mouseY: event.clientY, item, favType: cardFavType }) } : undefined}
                >
                  <CardContent sx={{ display: 'flex', alignItems: 'center', gap: 0.75, p: 0.8, pr: cardFavType ? 3.5 : 0.8, '&:last-child': { pb: 0.8 } }}>
                    <Box sx={{ width: 28, height: 28, flex: '0 0 auto', borderRadius: 1.25, bgcolor: (theme) => alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.10), color: 'primary.main', display: 'grid', placeItems: 'center', '& .MuiSvgIcon-root': { fontSize: 16 } }}>{visual.icon}</Box>
                    <Box sx={{ minWidth: 0, flex: 1 }}>
                      <Typography noWrap sx={{ fontWeight: 700, fontSize: '0.8rem' }}>{readable(item.name)}</Typography>
                      <Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block', fontSize: '0.68rem' }}>{category === 'all' ? `${categories[item.categoryKey ?? category].noun} · ` : ''}{item.movieCount} 部</Typography>
                    </Box>
                  </CardContent>
                </CardActionArea>
                {cardFavType && (
                  <IconButton
                    size="small"
                    aria-label={item.isFavorite ? `取消收藏${readable(item.name)}` : `收藏${readable(item.name)}`}
                    onClick={(event) => { event.stopPropagation(); toggleCardFavorite(item, cardFavType) }}
                    sx={{ position: 'absolute', top: 4, right: 4, width: 24, height: 24, p: 0, color: item.isFavorite ? 'warning.main' : 'text.secondary', opacity: item.isFavorite ? 1 : 0.72 }}
                  >
                    {item.isFavorite ? <StarRoundedIcon sx={{ fontSize: 16 }}/> : <StarBorderRoundedIcon sx={{ fontSize: 16 }}/>}
                  </IconButton>
                )}
              </Card>
            })}
          </Box> : <EmptyState title={favoriteOnly ? '暂无收藏内容' : '没有匹配内容'} description={favoriteOnly ? '可在影片详情页或本页点亮星标收藏标签、厂商、导演或系列。' : '当前范围下没有可展示的分类项。'}/>
        )
      )}
      {!customTabActive && !waterfall && total > pageSize && <FloatingPagination inline page={page} totalPages={totalPages} loading={loading} onPageChange={(value) => { setPage(value); scrollMainTo(0, 'smooth') }}/>}
      {!customTabActive && waterfall && items.length > 0 && (
        <Box ref={waterfallSentinelRef} sx={{ py: 2, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
          {loadingMore ? (
            <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
              <CircularProgress size={16}/>
              <Typography variant="caption" color="text.secondary">正在加载更多…</Typography>
            </Stack>
          ) : hasMoreWaterfall ? (
            <Button size="small" variant="text" onClick={loadMoreWaterfall}>加载更多（已显示 {items.length} / {total}）</Button>
          ) : (
            <Typography variant="caption" color="text.secondary">已全部加载（共 {total} 项）</Typography>
          )}
        </Box>
      )}
      <ScrollTopFab visible={waterfall && !customTabActive && showBackToTop} isMobile/>
      <Menu
        open={Boolean(tagCtxMenu)}
        onClose={() => setTagCtxMenu(null)}
        anchorReference="anchorPosition"
        anchorPosition={tagCtxMenu ? { top: tagCtxMenu.mouseY, left: tagCtxMenu.mouseX } : undefined}
      >
        {tagCtxMenu && (
          <MenuItem onClick={() => { const target = tagCtxMenu; setTagCtxMenu(null); toggleCardFavorite(target.item, target.favType) }}>
            <ListItemIcon sx={{ minWidth: 32, color: tagCtxMenu.item.isFavorite ? 'warning.main' : 'inherit' }}>
              {tagCtxMenu.item.isFavorite ? <StarRoundedIcon fontSize="small"/> : <StarBorderRoundedIcon fontSize="small"/>}
            </ListItemIcon>
            <ListItemText primary={tagCtxMenu.item.isFavorite ? `取消收藏「${readable(tagCtxMenu.item.name)}」` : `收藏「${readable(tagCtxMenu.item.name)}」`}/>
          </MenuItem>
        )}
        {tagCtxMenu && (tagCtxMenu.item.categoryKey ?? category) === 'genres' && (
          <MenuItem onClick={() => { const target = tagCtxMenu.item; setTagCtxMenu(null); setDeleteGenreTarget(target) }}>
            <ListItemIcon sx={{ minWidth: 32, color: 'error.main' }}>
              <DeleteOutlineRoundedIcon fontSize="small"/>
            </ListItemIcon>
            <ListItemText primary={`删除标签「${readable(tagCtxMenu.item.name)}」`}/>
          </MenuItem>
        )}
      </Menu>
      <Dialog open={crossMergeOpen} onClose={crossMergeSubmitting ? undefined : () => setCrossMergeOpen(false)} fullWidth maxWidth="sm">
        <DialogTitle>跨类型合并标签</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5}>
            <Alert severity="info">
              将合并所选的 {crossSelected.length} 个标签，影片关联会自动去重聚合，并记录归并规则防止后续同步或 NFO 导入再次复活重复标签。
            </Alert>
            <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
              {crossSelected.map(s => (
                <Chip
                  key={`${s.kind}-${s.id}`}
                  size="small"
                  label={`${s.kind === 'genre' ? '主标签' : '自定义标签'} · ${s.name} (${s.movieCount})`}
                  onDelete={crossMergeSubmitting ? undefined : () => setCrossSelected(prev => prev.filter(item => !(item.kind === s.kind && item.id === s.id)))}
                />
              ))}
            </Stack>
            <TextField size="small" fullWidth label="合并后名称" value={crossMergeName} onChange={(event) => setCrossMergeName(event.target.value)} disabled={crossMergeSubmitting}/>
            <TextField select size="small" fullWidth label="目标归属分类" value={crossMergeTarget} onChange={(event) => setCrossMergeTarget(event.target.value)} disabled={crossMergeSubmitting}>
              <MenuItem value="genre">一级分类 · 主标签（同步标签）</MenuItem>
              {tagCategoryGroups.filter(g => g.id > 0).map(group => (
                <MenuItem key={group.id} value={`tag:${group.id}`}>自定义标签 · {group.name}</MenuItem>
              ))}
              <MenuItem value="tag:0">自定义标签 · 未分类（NFO 导入）</MenuItem>
            </TextField>
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setCrossMergeOpen(false)} disabled={crossMergeSubmitting}>取消</Button>
          <Button variant="contained" disabled={crossMergeSubmitting || crossSelected.length < 2 || !crossMergeName.trim()} onClick={() => void submitCrossMerge()}>
            {crossMergeSubmitting ? '合并中…' : '确认合并'}
          </Button>
        </DialogActions>
      </Dialog>
      <Dialog open={Boolean(deleteGenreTarget)} onClose={deletingGenre ? undefined : () => setDeleteGenreTarget(null)} fullWidth maxWidth="xs">
        <DialogTitle>删除标签</DialogTitle>
        <DialogContent dividers>
          <DialogContentText>
            确定删除标签「{deleteGenreTarget ? readable(deleteGenreTarget.name) : ''}」（当前关联 {deleteGenreTarget?.movieCount ?? 0} 部影片）吗？删除后将解除所有影片的该标签关联，并阻止后续同步与 NFO 导入再次自动复活；影片本身不受影响。
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteGenreTarget(null)} disabled={deletingGenre}>取消</Button>
          <Button color="error" variant="contained" disabled={deletingGenre} onClick={() => void confirmDeleteGenre()}>
            {deletingGenre ? '删除中…' : '确认删除'}
          </Button>
        </DialogActions>
      </Dialog>
      <TagDuplicatesDialog
        open={duplicatesOpen}
        onClose={() => setDuplicatesOpen(false)}
        onMerged={() => {
          invalidateBridgeCache('/api/entities')
          invalidateBridgeCache('/api/tags/groups')
          load()
        }}
      />
    </Box>
  }

  return <WorkspacePage listToolbar title="标签" description={!customTabActive && loading && items.length === 0 ? '加载中…' : `共 ${displayCount} 个${category === 'all' ? '分类项' : meta.noun}`} headerSearch={headerSearch}
    filters={filters} activeFilterCount={dirty ? 1 : 0} onClearFilters={clearFilters} loading={!customTabActive && loading && items.length === 0} error={error}
    primaryActions={[
      ...customTagActions,
      refreshAction(() => { invalidateBridgeCache('/api/entities'); load() }),
    ]}>
    {customTabActive ? customTagsContent : (
      items.length ? <Box ref={gridRef} sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill,minmax(260px,1fr))', gap: 1 }}>
        {items.map((item) => {
          const itemCategory = item.categoryKey ?? category
          const cardFavType = favTypeForCategory(itemCategory)
          const mergeKind = mergeKindForCard(item)
          const selectedForMerge = Boolean(mergeKind && crossSelected.some(s => s.kind === mergeKind && s.id === item.id))
          const isGenreCard = itemCategory === 'genres'
          const visual = getTagBadgeVisual(item.name, itemCategory)
          return <Card key={`${itemCategory}-${item.id}`} variant="outlined" sx={{
            position: 'relative',
            minWidth: 0,
            contentVisibility: 'auto',
            containIntrinsicSize: 'auto 82px',
            borderColor: selectedForMerge ? 'primary.main' : (cardFavType && item.isFavorite ? 'warning.main' : undefined),
            boxShadow: selectedForMerge ? (theme) => `0 0 0 1px ${theme.palette.primary.main}` : undefined,
            transition: 'transform .22s cubic-bezier(.2,.8,.2,1), border-color .2s ease, box-shadow .22s ease',
            '@media (hover: hover) and (pointer: fine)': {
              '&:hover': {
                transform: 'translateY(-2px)',
                borderColor: selectedForMerge ? 'primary.main' : (cardFavType && item.isFavorite ? 'warning.main' : 'primary.main'),
                boxShadow: (theme) => theme.palette.mode === 'dark' ? '0 10px 24px rgba(0,0,0,.38)' : '0 10px 22px rgba(15,23,42,.08)',
              },
              '&:hover .tag-visual-badge': {
                transform: 'scale(1.08)',
              },
            },
            '@media (prefers-reduced-motion: reduce)': { transition: 'none', '&:hover': { transform: 'none' }, '& .tag-visual-badge': { transition: 'none' } },
            '&:hover .card-fav-btn, &:focus-within .card-fav-btn, &:hover .card-del-btn, &:focus-within .card-del-btn': { opacity: 1, pointerEvents: 'auto' },
          }}>
            <CardActionArea
              onClick={() => crossMergeMode ? toggleCrossSelect(item) : open(item)}
              onContextMenu={cardFavType ? (event) => { event.preventDefault(); event.stopPropagation(); setTagCtxMenu({ mouseX: event.clientX, mouseY: event.clientY, item, favType: cardFavType }) } : undefined}
            >
              <CardContent sx={{ display: 'flex', alignItems: 'center', gap: 1.25, pr: isGenreCard ? 8.5 : (cardFavType ? 5 : 2) }}>
                <Box
                  className="tag-visual-badge"
                  sx={{
                    width: 38,
                    height: 38,
                    flex: '0 0 auto',
                    borderRadius: 1.5,
                    bgcolor: selectedForMerge ? 'primary.main' : (theme) => alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.10),
                    color: selectedForMerge ? 'primary.contrastText' : 'primary.main',
                    display: 'grid',
                    placeItems: 'center',
                    transition: 'transform .22s cubic-bezier(.2,.8,.2,1)',
                  }}
                >
                  {crossMergeMode && mergeKind
                    ? (selectedForMerge ? <CheckBoxRoundedIcon/> : <CheckBoxOutlineBlankRoundedIcon/>)
                    : visual.icon}
                </Box>
                <Box sx={{ minWidth: 0, flex: 1 }}>
                  <Typography sx={{ fontWeight: 850, overflowWrap: 'anywhere' }}>{readable(item.name)}</Typography>
                  <Typography variant="body2" color="text.secondary">{category === 'all' ? `${categories[itemCategory].noun} · ` : ''}{item.movieCount} 部影片</Typography>
                </Box>
              </CardContent>
            </CardActionArea>
            {isGenreCard && !crossMergeMode && (
              <Tooltip title="删除该源站标签并防止后续复活">
                <IconButton
                  className="card-del-btn"
                  size="small"
                  aria-label={`删除标签${readable(item.name)}`}
                  onClick={(event) => { event.stopPropagation(); setDeleteGenreTarget(item) }}
                  sx={theme => ({
                    position: 'absolute',
                    top: 8,
                    right: cardFavType ? 40 : 8,
                    zIndex: 2,
                    width: 28,
                    height: 28,
                    p: 0,
                    bgcolor: 'background.paper',
                    border: 1,
                    borderColor: 'divider',
                    color: 'text.secondary',
                    opacity: 0,
                    pointerEvents: 'none',
                    transition: theme.transitions.create(['opacity', 'border-color', 'color'], { duration: theme.transitions.duration.shortest }),
                    '&:hover': { opacity: 1, pointerEvents: 'auto', color: 'error.main', borderColor: 'error.main', bgcolor: 'background.paper' },
                  })}
                >
                  <DeleteOutlineRoundedIcon sx={{ fontSize: 16 }}/>
                </IconButton>
              </Tooltip>
            )}
            {cardFavType && !crossMergeMode && (
              <Tooltip title={item.isFavorite ? '取消收藏' : '加入收藏'}>
                <IconButton
                  className="card-fav-btn"
                  size="small"
                  aria-label={item.isFavorite ? `取消收藏${readable(item.name)}` : `收藏${readable(item.name)}`}
                  onClick={(event) => { event.stopPropagation(); toggleCardFavorite(item, cardFavType) }}
                  sx={theme => ({
                    position: 'absolute',
                    top: 8,
                    right: 8,
                    zIndex: 2,
                    width: 28,
                    height: 28,
                    p: 0,
                    bgcolor: 'background.paper',
                    border: 1,
                    borderColor: item.isFavorite ? 'warning.main' : 'divider',
                    color: item.isFavorite ? 'warning.main' : 'text.secondary',
                    opacity: item.isFavorite ? 1 : 0,
                    pointerEvents: item.isFavorite ? 'auto' : 'none',
                    transition: theme.transitions.create(['opacity', 'border-color', 'color'], { duration: theme.transitions.duration.shortest }),
                    '&:hover': { opacity: 1, pointerEvents: 'auto', color: 'warning.main', borderColor: 'warning.main', bgcolor: 'background.paper' },
                  })}
                >
                  {item.isFavorite ? <StarRoundedIcon sx={{ fontSize: 17 }}/> : <StarBorderRoundedIcon sx={{ fontSize: 17 }}/>}
                </IconButton>
              </Tooltip>
            )}
          </Card>
        })}
      </Box> : <EmptyState title={favoriteOnly ? '暂无收藏内容' : '没有匹配内容'} description={favoriteOnly ? '可在影片详情页或本页点亮星标收藏标签、厂商或导演。' : '当前范围下没有可展示的分类项。'}/>
    )}
    {!customTabActive && !waterfall && total > pageSize && <FloatingPagination page={page} totalPages={totalPages} loading={loading} onPageChange={(value) => { setPage(value); scrollMainTo(0, 'smooth') }}/>}
    {!customTabActive && waterfall && items.length > 0 && (
      <Box ref={waterfallSentinelRef} sx={{ py: 2.5, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
        {loadingMore ? (
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
            <CircularProgress size={16}/>
            <Typography variant="caption" color="text.secondary">正在加载更多…</Typography>
          </Stack>
        ) : hasMoreWaterfall ? (
          <Button size="small" variant="text" onClick={loadMoreWaterfall}>加载更多（已显示 {items.length} / {total}）</Button>
        ) : (
          <Typography variant="caption" color="text.secondary">已全部加载（共 {total} 项）</Typography>
        )}
      </Box>
    )}
    <ScrollTopFab visible={waterfall && !customTabActive && showBackToTop}/>
    <Menu
      open={Boolean(tagCtxMenu)}
      onClose={() => setTagCtxMenu(null)}
      anchorReference="anchorPosition"
      anchorPosition={tagCtxMenu ? { top: tagCtxMenu.mouseY, left: tagCtxMenu.mouseX } : undefined}
    >
      {tagCtxMenu && (
        <MenuItem onClick={() => { const target = tagCtxMenu; setTagCtxMenu(null); toggleCardFavorite(target.item, target.favType) }}>
          <ListItemIcon sx={{ minWidth: 32, color: tagCtxMenu.item.isFavorite ? 'warning.main' : 'inherit' }}>
            {tagCtxMenu.item.isFavorite ? <StarRoundedIcon fontSize="small"/> : <StarBorderRoundedIcon fontSize="small"/>}
          </ListItemIcon>
          <ListItemText primary={tagCtxMenu.item.isFavorite ? `取消收藏「${readable(tagCtxMenu.item.name)}」` : `收藏「${readable(tagCtxMenu.item.name)}」`}/>
        </MenuItem>
      )}
      {tagCtxMenu && (tagCtxMenu.item.categoryKey ?? category) === 'genres' && (
        <MenuItem onClick={() => { const target = tagCtxMenu.item; setTagCtxMenu(null); setDeleteGenreTarget(target) }}>
          <ListItemIcon sx={{ minWidth: 32, color: 'error.main' }}>
            <DeleteOutlineRoundedIcon fontSize="small"/>
          </ListItemIcon>
          <ListItemText primary={`删除标签「${readable(tagCtxMenu.item.name)}」`}/>
        </MenuItem>
      )}
    </Menu>
    <Dialog open={crossMergeOpen} onClose={crossMergeSubmitting ? undefined : () => setCrossMergeOpen(false)} fullWidth maxWidth="sm">
      <DialogTitle>跨类型合并标签</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          <Alert severity="info">
            将合并所选的 {crossSelected.length} 个标签，影片关联会自动去重聚合，并记录归并规则防止后续同步或 NFO 导入再次复活重复标签。
          </Alert>
          <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
            {crossSelected.map(s => (
              <Chip
                key={`${s.kind}-${s.id}`}
                size="small"
                label={`${s.kind === 'genre' ? '主标签' : '自定义标签'} · ${s.name} (${s.movieCount})`}
                onDelete={crossMergeSubmitting ? undefined : () => setCrossSelected(prev => prev.filter(item => !(item.kind === s.kind && item.id === s.id)))}
              />
            ))}
          </Stack>
          <TextField
            size="small"
            fullWidth
            label="合并后名称"
            value={crossMergeName}
            onChange={(event) => setCrossMergeName(event.target.value)}
            disabled={crossMergeSubmitting}
          />
          <TextField
            select
            size="small"
            fullWidth
            label="目标归属分类"
            value={crossMergeTarget}
            onChange={(event) => setCrossMergeTarget(event.target.value)}
            disabled={crossMergeSubmitting}
          >
            <MenuItem value="genre">一级分类 · 主标签（同步标签）</MenuItem>
            {tagCategoryGroups.filter(g => g.id > 0).map(group => (
              <MenuItem key={group.id} value={`tag:${group.id}`}>自定义标签 · {group.name}</MenuItem>
            ))}
            <MenuItem value="tag:0">自定义标签 · 未分类（NFO 导入）</MenuItem>
          </TextField>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setCrossMergeOpen(false)} disabled={crossMergeSubmitting}>取消</Button>
        <Button variant="contained" disabled={crossMergeSubmitting || crossSelected.length < 2 || !crossMergeName.trim()} onClick={() => void submitCrossMerge()}>
          {crossMergeSubmitting ? '合并中…' : '确认合并'}
        </Button>
      </DialogActions>
    </Dialog>
    <Dialog open={Boolean(deleteGenreTarget)} onClose={deletingGenre ? undefined : () => setDeleteGenreTarget(null)} fullWidth maxWidth="xs">
      <DialogTitle>删除标签</DialogTitle>
      <DialogContent dividers>
        <DialogContentText>
          确定删除标签「{deleteGenreTarget ? readable(deleteGenreTarget.name) : ''}」（当前关联 {deleteGenreTarget?.movieCount ?? 0} 部影片）吗？删除后将解除所有影片的该标签关联，并阻止后续同步与 NFO 导入再次自动复活；影片本身不受影响。
        </DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setDeleteGenreTarget(null)} disabled={deletingGenre}>取消</Button>
        <Button color="error" variant="contained" disabled={deletingGenre} onClick={() => void confirmDeleteGenre()}>
          {deletingGenre ? '删除中…' : '确认删除'}
        </Button>
      </DialogActions>
    </Dialog>
    <TagDuplicatesDialog
      open={duplicatesOpen}
      onClose={() => setDuplicatesOpen(false)}
      onMerged={() => {
        invalidateBridgeCache('/api/entities')
        invalidateBridgeCache('/api/tags/groups')
        load()
      }}
    />
  </WorkspacePage>
}

function readSavedState(): SavedState {
  try {
    return JSON.parse(window.sessionStorage.getItem(stateKey) || '{}') as SavedState
  } catch {
    return {}
  }
}
