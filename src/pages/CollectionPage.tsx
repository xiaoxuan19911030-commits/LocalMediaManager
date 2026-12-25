import BusinessRoundedIcon from '@mui/icons-material/BusinessRounded'
import CategoryRoundedIcon from '@mui/icons-material/CategoryRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import StarRoundedIcon from '@mui/icons-material/StarRounded'
import { Alert, Box, Card, CardActionArea, CardContent, Chip, CircularProgress, IconButton, Stack, ToggleButton, ToggleButtonGroup, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { appConfirm } from '@/components/AppConfirmDialog'
import { EmptyState } from '@/components/ProductComponents'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { FloatingPagination } from '@/components/workspace/FloatingPagination'
import { MovieWall, type MovieWallRenderContext } from '@/components/workspace/MovieWall'
import { MovieWallContextOverlay, useMovieWallBatchControls } from '@/components/workspace/MovieWallBatchControls'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge, invalidateBridgeCache } from '@/services/bridge'
import { showToast } from '@/services/toast'
import { actorAvatarUrl, prefetchActorImageTickets } from '@/services/imageResources'
import type { EntityCard, FavoriteEntityType, TypedEntityCard } from '@/types/media'

const FAVORITES_DEFAULTS = { favorite: true, fileStatus: 'include-missing' } as const
const HISTORY_DEFAULTS = { watched: true, playedWithinDays: 30, fileStatus: 'include-missing' } as const

type FavoriteCollectionTab = 'movies' | 'actors' | 'tags'
type FavoriteTagFilter = 'all' | 'genres' | 'studios' | 'directors' | 'series'

const TAG_TYPE_META: Record<'genres' | 'studios' | 'directors' | 'series', {
  favType: FavoriteEntityType
  noun: string
  mediaParam: string
  mediaNameParam: string
  icon: typeof CategoryRoundedIcon
}> = {
  genres: { favType: 'genre', noun: '标签', mediaParam: 'genreId', mediaNameParam: 'genreName', icon: CategoryRoundedIcon },
  studios: { favType: 'studio', noun: '厂商', mediaParam: 'studioId', mediaNameParam: 'studioName', icon: BusinessRoundedIcon },
  directors: { favType: 'director', noun: '导演', mediaParam: 'directorId', mediaNameParam: 'directorName', icon: GroupsRoundedIcon },
  series: { favType: 'series', noun: '系列', mediaParam: 'seriesId', mediaNameParam: 'seriesName', icon: MovieRoundedIcon },
}

export default function CollectionPage({ kind }: { kind: 'favorites' | 'history' }) {
  const favorite = kind === 'favorites'
  const navigate = useNavigate()
  const setNotice = useCallback((msg: string) => { if (msg) showToast({ message: msg, severity: 'info' }) }, [])
  const [reloadSignal, setReloadSignal] = useState(0)
  const [clearingHistory, setClearingHistory] = useState(false)
  const [favoriteTab, setFavoriteTab] = useState<FavoriteCollectionTab>('movies')
  const [actorPage, setActorPage] = useState(1)
  const [actorTotal, setActorTotal] = useState(0)
  const [favoriteActors, setFavoriteActors] = useState<EntityCard[]>([])
  const [actorsLoading, setActorsLoading] = useState(false)
  const [actorsError, setActorsError] = useState('')

  const [tagFilter, setTagFilter] = useState<FavoriteTagFilter>('all')
  const [tagPage, setTagPage] = useState(1)
  const [tagTotal, setTagTotal] = useState(0)
  const [favoriteTags, setFavoriteTags] = useState<TypedEntityCard[]>([])
  const [tagsLoading, setTagsLoading] = useState(false)
  const [tagsError, setTagsError] = useState('')

  const controls = useMovieWallBatchControls({
    resetKey: kind,
    onNotice: setNotice,
    enableEditEscape: true,
    onBatchUpdated: () => setReloadSignal((current) => current + 1),
  })

  const loadFavoriteActors = useCallback((page = actorPage) => {
    setActorsLoading(true)
    setActorsError('')
    bridge.entities('actors', '', 'count', 48, (page - 1) * 48, undefined, undefined, true)
      .then((res) => {
        void prefetchActorImageTickets(res.items.map(item => item.id))
        setFavoriteActors(res.items)
        setActorTotal(res.total)
      })
      .catch((reason: Error) => setActorsError(reason.message))
      .finally(() => setActorsLoading(false))
  }, [actorPage])

  const loadFavoriteTags = useCallback((page = tagPage, filter = tagFilter) => {
    setTagsLoading(true)
    setTagsError('')
    const types = filter === 'all' ? 'genres,studios,directors,series' : filter
    bridge.entitiesAll('', 'count', 48, (page - 1) * 48, undefined, types, true)
      .then((res) => {
        setFavoriteTags(res.items)
        setTagTotal(res.total)
      })
      .catch((reason: Error) => setTagsError(reason.message))
      .finally(() => setTagsLoading(false))
  }, [tagFilter, tagPage])

  useEffect(() => {
    if (!favorite) return
    if (favoriteTab === 'actors') loadFavoriteActors(actorPage)
    else if (favoriteTab === 'tags') loadFavoriteTags(tagPage, tagFilter)
  }, [actorPage, favorite, favoriteTab, loadFavoriteActors, loadFavoriteTags, tagFilter, tagPage])

  const clearHistory = async () => {
    if (clearingHistory) return
    const confirmed = await appConfirm({
      title: '清空播放记录',
      message: '将清空最近播放列表与底层播放历史；你的收藏、评分、标签及本地媒体文件均会完整保留。',
      confirmText: '确认清空',
    })
    if (!confirmed) return
    setClearingHistory(true)
    try {
      const result = await bridge.clearPlaybackHistory()
      setNotice(result.message)
      setReloadSignal((current) => current + 1)
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setClearingHistory(false)
    }
  }

  const unstarActor = (actor: EntityCard) => {
    bridge.setEntityFavorite('actor', actor.id, false)
      .then((res) => {
        setFavoriteActors(current => current.filter(item => item.id !== actor.id))
        setActorTotal(total => Math.max(0, total - 1))
        setNotice(res.message)
      })
      .catch((reason: Error) => setNotice(reason.message))
  }

  const unstarTypedEntity = (item: TypedEntityCard) => {
    const meta = TAG_TYPE_META[item.entityType as keyof typeof TAG_TYPE_META]
    if (!meta) return
    bridge.setEntityFavorite(meta.favType, item.id, false)
      .then((res) => {
        setFavoriteTags(current => current.filter(entry => !(entry.entityType === item.entityType && entry.id === item.id)))
        setTagTotal(total => Math.max(0, total - 1))
        setNotice(res.message)
      })
      .catch((reason: Error) => setNotice(reason.message))
  }

  const openTypedEntity = (item: TypedEntityCard) => {
    const meta = TAG_TYPE_META[item.entityType as keyof typeof TAG_TYPE_META]
    if (!meta) return
    const target = new URLSearchParams({ [meta.mediaParam]: String(item.id), [meta.mediaNameParam]: item.name })
    navigate(`/media?${target.toString()}`)
  }

  const buildActions = (context: MovieWallRenderContext) => {
    if (!favorite) {
      return [
        {
          key: 'clear-history',
          label: clearingHistory ? '清理中…' : '清空播放记录',
          icon: <DeleteSweepRoundedIcon/>,
          variant: 'outlined' as const,
          color: 'error' as const,
          disabled: clearingHistory || context.total === 0,
          onClick: () => void clearHistory(),
        },
      ]
    }
    return controls.buildPrimaryActions(context)
  }

  const tabSwitcher = favorite ? (
    <Box sx={{ mb: 1.5, display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 1 }}>
      <ToggleButtonGroup
        data-guide-target="favorites-tabs"
        exclusive
        size="small"
        value={favoriteTab}
        onChange={(_, next) => { if (next) setFavoriteTab(next as FavoriteCollectionTab) }}
        sx={{
          gap: 0.75,
          '& .MuiToggleButtonGroup-grouped': {
            mx: 0,
            border: 1,
            borderColor: 'divider',
            borderRadius: 1.5,
            px: 1.5,
            height: 34,
            fontWeight: 700,
          },
        }}
      >
        <ToggleButton value="movies">影片</ToggleButton>
        <ToggleButton value="actors">演员</ToggleButton>
        <ToggleButton value="tags">标签</ToggleButton>
      </ToggleButtonGroup>
      {favoriteTab === 'tags' && (
        <ToggleButtonGroup
          exclusive
          size="small"
          value={tagFilter}
          onChange={(_, next) => { if (next) { setTagPage(1); setTagFilter(next as FavoriteTagFilter) } }}
          sx={{
            gap: 0.5,
            '& .MuiToggleButtonGroup-grouped': {
              mx: 0,
              border: 1,
              borderColor: 'divider',
              borderRadius: 1.5,
              px: 1,
              height: 30,
              fontSize: '0.78rem',
            },
          }}
        >
          <ToggleButton value="all">全部</ToggleButton>
          <ToggleButton value="genres">标签</ToggleButton>
          <ToggleButton value="studios">厂商</ToggleButton>
          <ToggleButton value="directors">导演</ToggleButton>
          <ToggleButton value="series">系列</ToggleButton>
        </ToggleButtonGroup>
      )}
    </Box>
  ) : null

  return <>
    {tabSwitcher}
    {(!favorite || favoriteTab === 'movies') ? (
      <>
        <MovieWall key={kind} collapsibleToolbar title={favorite ? '我的收藏' : '最近播放'}
          description={(total) => favorite ? `共 ${total} 部已收藏影片（评分即收藏）。` : `共 ${total} 部最近 30 天播放过的影片（超出 30 天自动隐藏）。`}
          stateKey={`lmm.movieWall.${kind}`}
          defaults={favorite ? FAVORITES_DEFAULTS : HISTORY_DEFAULTS}
          pageSize={48}
          reloadSignal={reloadSignal}
          showRandom={favorite}
          selectable={favorite && controls.editMode} selectedIds={controls.selected}
          onSelect={controls.handleSelectMovie}
          onOpenItem={controls.handleOpenMovie}
          primaryActions={buildActions}
          batchBar={favorite ? controls.renderBatchBar : undefined}
          onContextMenu={controls.openContextMenu}
          emptyTitle={favorite ? '暂无收藏' : '暂无播放历史'}
          emptyDescription={favorite ? '给任意影片评 1–5 星（收藏评分）后，会自动显示在这里。' : '最近 30 天有播放记录的影片会显示在这里。'}/>
        <MovieWallContextOverlay controls={controls}/>
      </>
    ) : favoriteTab === 'actors' ? (
      <WorkspacePage
        title="我的收藏"
        description={`共收藏 ${actorTotal} 位演员（已收藏的 0 影片演员不会在删片时被自动清理）。`}
        loading={actorsLoading && favoriteActors.length === 0}
        error={actorsError}
        secondaryActions={[refreshAction(() => { invalidateBridgeCache('/api/entities'); loadFavoriteActors(actorPage) })]}
      >
        {actorsError && <Alert severity="error" sx={{ mb: 1.5 }}>{actorsError}</Alert>}
        {actorsLoading && favoriteActors.length === 0 ? (
          <Box sx={{ minHeight: 240, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box>
        ) : favoriteActors.length ? (
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(3,minmax(0,1fr))', sm: 'repeat(4,minmax(0,1fr))', md: 'repeat(auto-fill,minmax(min(100%,150px),1fr))' }, gap: 1.25, pb: actorTotal > 48 ? 9 : 0 }}>
            {favoriteActors.map((actor) => (
              <Card key={actor.id} variant="outlined" sx={{ position: 'relative', borderColor: 'warning.main', minWidth: 0 }}>
                <CardActionArea onClick={() => navigate(`/actors/${actor.id}`)}>
                  <CardContent sx={{ p: 1.5, display: 'flex', flexDirection: 'column', alignItems: 'center', textAlign: 'center', gap: 0.75 }}>
                    <ResourceAvatar src={actorAvatarUrl(actor.id)} alt={actor.name} sx={{ width: 68, height: 68, bgcolor: 'action.selected' }}>
                      {actor.name.slice(0, 1)}
                    </ResourceAvatar>
                    <Typography noWrap sx={{ fontWeight: 750, width: '100%' }}>{actor.name}</Typography>
                    <Typography variant="caption" color="text.secondary">{actor.movieCount} 部影片</Typography>
                  </CardContent>
                </CardActionArea>
                <Tooltip title="取消收藏演员">
                  <IconButton
                    size="small"
                    aria-label={`取消收藏${actor.name}`}
                    onClick={(event) => { event.stopPropagation(); unstarActor(actor) }}
                    sx={{ position: 'absolute', top: 6, right: 6, width: 26, height: 26, bgcolor: 'background.paper', border: 1, borderColor: 'warning.main', color: 'warning.main' }}
                  >
                    <StarRoundedIcon sx={{ fontSize: 16 }}/>
                  </IconButton>
                </Tooltip>
              </Card>
            ))}
          </Box>
        ) : (
          <EmptyState title="暂无收藏演员" description="在影片详情页悬浮演员头像或演员页点击星标即可加入收藏。"/>
        )}
        {actorTotal > 48 && (
          <FloatingPagination page={actorPage} totalPages={Math.max(1, Math.ceil(actorTotal / 48))} loading={actorsLoading} onPageChange={setActorPage}/>
        )}
      </WorkspacePage>
    ) : (
      <WorkspacePage
        title="我的收藏"
        description={`共收藏 ${tagTotal} 个标签 / 厂商 / 导演 / 系列。`}
        loading={tagsLoading && favoriteTags.length === 0}
        error={tagsError}
        secondaryActions={[refreshAction(() => { invalidateBridgeCache('/api/entities'); loadFavoriteTags(tagPage, tagFilter) })]}
      >
        {tagsError && <Alert severity="error" sx={{ mb: 1.5 }}>{tagsError}</Alert>}
        {tagsLoading && favoriteTags.length === 0 ? (
          <Box sx={{ minHeight: 240, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box>
        ) : favoriteTags.length ? (
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(1,minmax(0,1fr))', sm: 'repeat(auto-fill,minmax(240px,1fr))' }, gap: 1, pb: tagTotal > 48 ? 9 : 0 }}>
            {favoriteTags.map((item) => {
              const meta = TAG_TYPE_META[item.entityType as keyof typeof TAG_TYPE_META] ?? TAG_TYPE_META.genres
              const Icon = meta.icon
              return (
                <Card key={`${item.entityType}-${item.id}`} variant="outlined" sx={{ position: 'relative', borderColor: 'warning.main', minWidth: 0 }}>
                  <CardActionArea onClick={() => openTypedEntity(item)}>
                    <CardContent sx={{ display: 'flex', alignItems: 'center', gap: 1.25, pr: 5 }}>
                      <Box sx={{ width: 36, height: 36, flex: '0 0 auto', borderRadius: 1.5, bgcolor: 'action.hover', color: 'primary.main', display: 'grid', placeItems: 'center' }}>
                        <Icon fontSize="small"/>
                      </Box>
                      <Box sx={{ minWidth: 0, flex: 1 }}>
                        <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center' }}>
                          <Typography noWrap sx={{ fontWeight: 800, minWidth: 0 }}>{item.name}</Typography>
                          <Chip size="small" variant="outlined" label={meta.noun} sx={{ height: 20, fontSize: '0.7rem' }}/>
                        </Stack>
                        <Typography variant="caption" color="text.secondary">{item.movieCount} 部影片</Typography>
                      </Box>
                    </CardContent>
                  </CardActionArea>
                  <Tooltip title={`取消收藏${meta.noun}`}>
                    <IconButton
                      size="small"
                      aria-label={`取消收藏${item.name}`}
                      onClick={(event) => { event.stopPropagation(); unstarTypedEntity(item) }}
                      sx={{ position: 'absolute', top: 10, right: 8, width: 28, height: 28, bgcolor: 'background.paper', border: 1, borderColor: 'warning.main', color: 'warning.main' }}
                    >
                      <StarRoundedIcon sx={{ fontSize: 16 }}/>
                    </IconButton>
                  </Tooltip>
                </Card>
              )
            })}
          </Box>
        ) : (
          <EmptyState title="暂无收藏标签 / 厂商 / 导演 / 系列" description="在影片详情页悬浮标签、厂商、导演或系列点击星标（或右键菜单）即可加入收藏。"/>
        )}
        {tagTotal > 48 && (
          <FloatingPagination page={tagPage} totalPages={Math.max(1, Math.ceil(tagTotal / 48))} loading={tagsLoading} onPageChange={setTagPage}/>
        )}
      </WorkspacePage>
    )}
  </>
}

