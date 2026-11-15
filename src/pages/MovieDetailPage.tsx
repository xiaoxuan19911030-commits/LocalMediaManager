import { useTaskResult } from '@/services/useTaskResult'
import AddRoundedIcon from '@mui/icons-material/AddRounded'
import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import CameraAltRoundedIcon from '@mui/icons-material/CameraAltRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import InfoOutlinedIcon from '@mui/icons-material/InfoOutlined'
import NavigateBeforeRoundedIcon from '@mui/icons-material/NavigateBeforeRounded'
import NavigateNextRoundedIcon from '@mui/icons-material/NavigateNextRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import SellRoundedIcon from '@mui/icons-material/SellRounded'
import SyncRoundedIcon from '@mui/icons-material/SyncRounded'
import ZoomInRoundedIcon from '@mui/icons-material/ZoomInRounded'
import ZoomOutRoundedIcon from '@mui/icons-material/ZoomOutRounded'
import {
  Alert,
  Autocomplete,
  Avatar,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Divider,
  Menu,
  MenuItem,
  Paper,
  Rating,
  Snackbar,
  Stack,
  TextField,
  ToggleButton,
  ToggleButtonGroup,
  Tooltip,
  Typography,
} from '@mui/material'
import type { ReactNode, WheelEvent, MouseEvent as ReactMouseEvent } from 'react'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useLocation, useNavigate, useParams } from 'react-router'
import { SafeDeleteDialog } from '@/components/SafeDeleteDialog'
import { SmartImage, clearImageMemoryCache } from '@/components/SmartImage'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { bridge, serverOrigin } from '@/services/bridge'
import { desktopPlatform } from '@/services/desktopPlatform'
import { playMovie, playMovieFile } from '@/services/desktopPlayback'
import { useResolvedImageResource } from '@/services/imageResources'
import { chooseAndReplaceMovieImage } from '@/services/imageReplacement'
import { clientCapabilities } from '@/services/clientPlatform'
import { selectFolder } from '@/services/pathPicker'
import type { AdvancedSearchFilters, ImageAsset, ImageCenterStatus, MovieDetail, NamedItem, NfoPreview, OrganizerPreview, SafeDeletePreviewCommand, TagCategory, TagSuggestion } from '@/types/media'

const date = (value?: string) => value?.slice(0, 10) || '未知'
const formatSize = (bytes: number) => bytes ? `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB` : '未知'
const formatDuration = (seconds: number) => {
  if (!seconds) return '未知'
  const hours = Math.floor(seconds / 3600)
  const minutes = Math.round((seconds % 3600) / 60)
  return hours ? `${hours} 小时 ${minutes} 分钟` : `${minutes} 分钟`
}

type PlaybackFile = {
  id: number
  fileName: string
  extension?: string
  fileSize: number
  primary: boolean
  existsState: string
  partIndex?: number
  edition?: string
}

const playbackPartNumber = (file: PlaybackFile) => {
  if (Number.isFinite(file.partIndex) && (file.partIndex ?? 0) > 0) return file.partIndex as number
  const value = /(?:part|cd|disc|分集)[ _-]*(\d+)/i.exec(file.fileName)?.[1]
  return value ? Number(value) : 0
}

function playbackFileLabel(file: PlaybackFile) {
  const part = playbackPartNumber(file)
  const edition = file.edition?.trim() || (file.primary ? '原版' : '其他版本')
  return `${edition}${part > 0 ? ` · 第 ${part} 段` : ''}`
}

function playbackFileName(file: PlaybackFile) {
  return file.fileName || file.extension || '未命名文件'
}

function horizontalWheel(event: WheelEvent<HTMLElement>) {
  event.stopPropagation()
  if (Math.abs(event.deltaY) <= Math.abs(event.deltaX)) return
  event.currentTarget.scrollLeft += event.deltaY
  event.preventDefault()
}

const horizontalScrollSx = {
  scrollbarWidth: 'none',
  msOverflowStyle: 'none',
  overscrollBehaviorX: 'contain',
  overscrollBehaviorY: 'none',
  '&::-webkit-scrollbar': { display: 'none' },
}

function DetailActorRail({ actors, onOpen }: { actors: NamedItem[]; onOpen: (actorId: number) => void }) {
  return <Box onWheel={horizontalWheel} sx={{ display: 'flex', gap: 2, overflowX: 'auto', pb: .25, scrollBehavior: 'smooth', ...horizontalScrollSx }}>
    {actors.length ? actors.map(actor => <Box key={actor.id} onClick={() => onOpen(actor.id)} sx={{ flex: '0 0 84px', textAlign: 'center', cursor: 'pointer', color: 'primary.main', '&:hover': { color: 'primary.light' } }}>
      <ResourceAvatar src={`${serverOrigin()}/api/actors/${actor.id}/image`} alt={actor.name} sx={{ width: 64, height: 64, mx: 'auto', mb: .75, bgcolor: 'action.hover', color: 'text.secondary', border: 1, borderColor: 'divider' }}>{actor.name.slice(0, 1)}</ResourceAvatar>
      <Typography variant="body2" noWrap sx={{ fontWeight: 750 }}>{actor.name}</Typography>
    </Box>) : <Typography variant="body2" color="text.secondary">暂无演员信息</Typography>}
  </Box>
}

function DetailImageRail({ imageTab, displayedImages, heroImageUrl, heroOverrideUrl, onImageTabChange, onSelect, onScreenshotContextMenu }: {
  imageTab: 'stills' | 'screenshots'
  displayedImages: ImageAsset[]
  heroImageUrl?: string
  heroOverrideUrl?: string
  onImageTabChange: (_: unknown, value: 'stills' | 'screenshots' | null) => void
  onSelect: (asset: ImageAsset) => void
  onScreenshotContextMenu?: (event: ReactMouseEvent<HTMLElement>, asset: ImageAsset) => void
}) {
  return <Box>
    <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'flex-start', mb: .5 }}>
      <ToggleButtonGroup exclusive size="small" value={imageTab} onChange={onImageTabChange} sx={{ alignSelf: 'flex-start', '& .MuiToggleButton-root': { minHeight: 31, px: 1.25, py: 0.25 } }}>
        <ToggleButton value="stills">剧照</ToggleButton>
        <ToggleButton value="screenshots">截图</ToggleButton>
      </ToggleButtonGroup>
    </Stack>
    <Box onWheel={horizontalWheel} sx={{ display: 'flex', gap: 1.25, overflowX: 'auto', pb: .5, minHeight: 185, scrollBehavior: 'smooth', ...horizontalScrollSx }}>
      {displayedImages.length ? displayedImages.map(asset => <Box key={`${asset.type}-${asset.id}`} onClick={() => onSelect(asset)} onContextMenu={(event) => { if (asset.type === 'Screenshot') onScreenshotContextMenu?.(event, asset) }} sx={{ flex: '0 0 189px', height: 180, bgcolor: 'background.default', border: 1, borderColor: heroOverrideUrl === asset.url ? 'primary.main' : 'divider', borderRadius: 1, overflow: 'hidden', cursor: 'pointer' }}>
        <SmartImage src={asset.url} alt={asset.type}/>
      </Box>) : <Box sx={{ width: '100%', minHeight: 128, display: 'grid', placeItems: 'center', border: 1, borderColor: 'divider', borderRadius: 1, bgcolor: 'action.hover' }}>
        <Typography color="text.secondary">{imageTab === 'stills' ? '暂无剧照' : '暂无截图'}</Typography>
      </Box>}
    </Box>
  </Box>
}

function SectionTitle({ icon, title }: { icon: ReactNode; title: string }) {
  return <Stack direction="row" spacing={.75} sx={{ alignItems: 'center', mb: .75 }}>
    <Box sx={{ color: 'primary.main', display: 'flex' }}>{icon}</Box>
    <Typography variant="subtitle1" sx={{ fontWeight: 850, lineHeight: 1.2 }}>{title}</Typography>
  </Stack>
}

function LinkText({ children, onClick }: { children: ReactNode; onClick: () => void }) {
  return <Typography component="button" type="button" onClick={onClick} sx={{
    appearance: 'none',
    border: 1,
    borderColor: 'divider',
    borderRadius: 1,
    bgcolor: 'action.hover',
    color: 'primary.main',
    cursor: 'pointer',
    font: 'inherit',
    fontWeight: 750,
    lineHeight: 1.35,
    maxWidth: '100%',
    px: 1,
    py: .35,
    textAlign: 'left',
    overflowWrap: 'anywhere',
    transition: theme => theme.transitions.create(['background-color', 'border-color', 'color'], { duration: theme.transitions.duration.shortest }),
    '&:hover': {
      bgcolor: 'action.selected',
      borderColor: 'primary.main',
      color: 'primary.light',
    },
  }}>{children}</Typography>
}

function DetailField({ label, children }: { label: string; children: ReactNode }) {
  return <Box sx={{
    display: 'grid',
    gridTemplateColumns: { xs: '82px minmax(0,1fr)', sm: '96px minmax(0,1fr)' },
    columnGap: 1.5,
    alignItems: 'start',
    py: .5,
    borderBottom: 1,
    borderColor: 'divider',
  }}>
    <Typography variant="body2" color="text.secondary" sx={{ fontWeight: 800, lineHeight: 1.7 }}>{label}</Typography>
    <Box sx={{ minHeight: 24, minWidth: 0 }}>{children}</Box>
  </Box>
}

function SourceLink({ value, onOpen }: { value?: string; onOpen: (value: string) => void }) {
  if (!value) return <Typography variant="body2" color="text.disabled">暂无</Typography>
  return <Typography
    component="button"
    type="button"
    onClick={() => onOpen(value)}
    variant="body2"
    color="primary"
    sx={{
      appearance: 'none',
      border: 0,
      bgcolor: 'transparent',
      cursor: 'pointer',
      display: 'inline-block',
      lineHeight: 1.7,
      maxWidth: '100%',
      overflowWrap: 'anywhere',
      p: 0,
      textAlign: 'left',
      textDecoration: 'none',
      '&:hover': { textDecoration: 'underline' },
    }}
  >
    {value}
  </Typography>
}

function InlineEntityList({ items, empty = '暂无', onOpen }: { items: NamedItem[]; empty?: string; onOpen: (item: NamedItem) => void }) {
  const seen = new Set<number>()
  const readable = (items ?? []).filter((item) => {
    if (!item.name || item.name.includes('\uFFFD') || seen.has(item.id)) return false
    seen.add(item.id)
    return true
  })
  if (!readable.length) return <Typography variant="body2" color="text.disabled">{empty}</Typography>
  return <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
    {readable.map((item) => <LinkText key={item.id} onClick={() => onOpen(item)}>{item.name}</LinkText>)}
  </Stack>
}

export default function MovieDetailPage() {
  const capabilities = clientCapabilities()
  const { id } = useParams()
  const navigate = useNavigate()
  const location = useLocation()
  const context = (location.state as { context?: { source?: string; filters?: AdvancedSearchFilters; search?: string; sort?: string } } | null)?.context

  const [movie, setMovie] = useState<MovieDetail>()
  const [imageAssets, setImageAssets] = useState<ImageAsset[]>([])
  const [imageStatus, setImageStatus] = useState<ImageCenterStatus>()
  const [neighbors, setNeighbors] = useState<{ previousId?: number; nextId?: number }>({})
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [posterFailed, setPosterFailed] = useState(false)
  const [descriptionExpanded, setDescriptionExpanded] = useState(false)
  const [imageTab, setImageTab] = useState<'stills' | 'screenshots'>('stills')
  const [heroOverrideUrl, setHeroOverrideUrl] = useState<string>()
  const [screenshotContext, setScreenshotContext] = useState<{ asset: ImageAsset; x: number; y: number }>()
  const [mediaFileContext, setMediaFileContext] = useState<{ file: PlaybackFile; x: number; y: number }>()
  const [displayConfirmation, setDisplayConfirmation] = useState<ImageAsset>()
  const [numberDialog, setNumberDialog] = useState(false)
  const [manualNumber, setManualNumber] = useState('')
  const ratingSaveChain = useRef<Promise<unknown>>(Promise.resolve())
  const ratingSaveSequence = useRef(0)

  const [tagDialog, setTagDialog] = useState(false)
  const [tagDialogLayout, setTagDialogLayout] = useState<{ top: number; left: number; width: number; height: number }>()
  const detailInfoRef = useRef<HTMLDivElement | null>(null)
  const [tagGroups, setTagGroups] = useState<TagCategory[]>([])
  const [tagSuggestions, setTagSuggestions] = useState<TagSuggestion[]>([])
  const [selectedTags, setSelectedTags] = useState<NamedItem[]>([])
  const [actorDialog, setActorDialog] = useState(false)
  const [actorOptions, setActorOptions] = useState<NamedItem[]>([])
  const [selectedActors, setSelectedActors] = useState<NamedItem[]>([])
  const [actorSearch, setActorSearch] = useState('')

  const [deleteCommand, setDeleteCommand] = useState<SafeDeletePreviewCommand>()
  const [nfoPreview, setNfoPreview] = useState<NfoPreview>()
  const [nfoMode, setNfoMode] = useState<'import' | 'export'>('export')
  const [organizerOpen, setOrganizerOpen] = useState(false)
  const [organizerPreview, setOrganizerPreview] = useState<OrganizerPreview>()
  const [organizerTemplate, setOrganizerTemplate] = useState('{Code}')
  const [organizerDestination, setOrganizerDestination] = useState('')

  const chooseOrganizerDestination = async () => {
    try {
      const selected = await selectFolder({ purpose: 'media-library', title: '选择整理目标文件夹' })
      if (selected) { setOrganizerDestination(selected.path); setOrganizerPreview(undefined) }
    } catch (reason) { setNotice((reason as Error).message) }
  }

  const [viewerItems, setViewerItems] = useState<ImageAsset[]>([])
  const [viewerIndex, setViewerIndex] = useState(0)
  const [zoom, setZoom] = useState(1)
  const viewerImageRef = useRef<HTMLImageElement | null>(null)
  const heroGridRef = useRef<HTMLDivElement | null>(null)
  const [preservedHeroHeight, setPreservedHeroHeight] = useState<number>()
  const currentViewer = viewerItems[viewerIndex]
  const currentViewerImage = useResolvedImageResource(currentViewer?.url)

  const loadMovie = (movieId: number) => Promise.all([
    bridge.movie(movieId).then(setMovie),
    bridge.movieImages(movieId).then(setImageAssets),
    bridge.movieImageStatus(movieId).then(setImageStatus),
  ])

  useEffect(() => {
    const movieId = Number(id)
    if (!Number.isFinite(movieId)) {
      setError('无效影片编号')
      return
    }
    setMovie(undefined)
    setImageAssets([])
    setPosterFailed(false)
    setHeroOverrideUrl(undefined)
    setDescriptionExpanded(false)
    setError('')
    loadMovie(movieId).catch((reason: Error) => setError(reason.message))
    const filters = context?.filters ?? { query: context?.search ?? '', sort: context?.sort ?? 'newest' }
    bridge.neighbors(movieId, filters).then(setNeighbors).catch(() => setNeighbors({}))
  }, [id])

  useEffect(() => {
    if (!actorDialog) return
    const timer = window.setTimeout(() => {
      bridge.entities('actors', actorSearch, 'name', 48, 0)
        .then((result) => setActorOptions([...selectedActors, ...result.items.filter((item) => !selectedActors.some((selected) => selected.id === item.id))]))
        .catch((reason: Error) => setNotice(reason.message))
    }, 200)
    return () => window.clearTimeout(timer)
  }, [actorDialog, actorSearch, selectedActors])

  useEffect(() => {
    if (!currentViewer) return
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        if (document.fullscreenElement) void document.exitFullscreen()
        else setViewerItems([])
      } else if (event.key === 'ArrowLeft') {
        setViewerIndex((value) => Math.max(0, value - 1))
      } else if (event.key === 'ArrowRight') {
        setViewerIndex((value) => Math.min(viewerItems.length - 1, value + 1))
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [currentViewer, viewerItems.length])

  const stills = useMemo(() => imageAssets.filter(asset => asset.type === 'Preview' && asset.url), [imageAssets])
  const screenshots = useMemo(() => imageAssets.filter(asset => asset.type === 'Screenshot' && asset.url), [imageAssets])

  useEffect(() => {
    setImageTab(stills.length ? 'stills' : screenshots.length ? 'screenshots' : 'stills')
  }, [screenshots.length, stills.length])

  const heroImageUrl = imageAssets.find(asset => asset.type === 'Preview' && asset.provider === 'ManualDisplay' && asset.url)?.url
    ?? imageAssets.find(asset => asset.type === 'Fanart' && asset.primary && asset.url)?.url
    ?? imageAssets.find(asset => asset.type === 'Fanart' && asset.url)?.url
    ?? imageAssets.find(asset => ['Landscape', 'Banner'].includes(asset.type) && asset.url)?.url
    ?? imageAssets.find(asset => asset.type === 'Preview' && asset.url)?.url
    ?? imageAssets.find(asset => asset.type === 'Poster' && asset.primary && asset.url)?.url
    ?? imageAssets.find(asset => asset.type === 'Poster' && asset.url)?.url
    ?? movie?.coverUrl
  const displayedHeroImageUrl = heroOverrideUrl ?? heroImageUrl
  useEffect(() => { setPosterFailed(false) }, [displayedHeroImageUrl])

  const defaultHeroAsset = useMemo<ImageAsset | undefined>(() => {
    if (!heroImageUrl) return undefined
    return imageAssets.find((asset) => asset.url === heroImageUrl) ?? {
      id: 0,
      type: 'DefaultHero',
      url: heroImageUrl,
      ownership: 'System',
      locked: false,
      derived: false,
      primary: true,
      validationStatus: 'Valid',
      width: 0,
      height: 0,
      fileSize: 0,
    }
  }, [heroImageUrl, imageAssets])
  const displayedImages = imageTab === 'stills'
    ? [
      ...(defaultHeroAsset ? [defaultHeroAsset] : []),
      ...stills.filter((asset) => asset.url !== heroImageUrl),
    ]
    : screenshots
  useEffect(() => {
    if (heroOverrideUrl && !displayedImages.some((asset) => asset.url === heroOverrideUrl)) setHeroOverrideUrl(undefined)
  }, [displayedImages, heroOverrideUrl])
  const primaryFile = movie?.mediaFiles.find(file => file.primary) ?? movie?.mediaFiles[0]
  const playableFiles = useMemo(() => (movie?.mediaFiles ?? [])
    .filter(file => file.extension && file.existsState !== 'Missing' && /\.(mp4|m4v|mkv|webm|mov|avi|ts)$/i.test(file.fileName || file.extension || ''))
    .slice()
    .sort((left, right) => {
      const editionLeft = left.edition?.trim() || (left.primary ? '原版' : '其他版本')
      const editionRight = right.edition?.trim() || (right.primary ? '原版' : '其他版本')
      return Number(right.primary) - Number(left.primary)
        || editionLeft.localeCompare(editionRight, 'zh-Hans')
        || playbackPartNumber(left) - playbackPartNumber(right)
        || left.fileName.localeCompare(right.fileName, 'zh-Hans')
        || left.id - right.id
    }), [movie?.mediaFiles])
  const metadataChecks = movie?.metadataStatus?.checks ?? []
  const metadataComplete = (matcher: (value: string) => boolean) => metadataChecks.some(item => matcher(`${item.key} ${item.label}`.toLowerCase()) && item.complete)
  const hasImageType = (type: string) => imageAssets.some(asset => asset.type === type && asset.url)
  const statusRows = movie ? [
    { label: '元数据', complete: movie.scraped || movie.metadataStatus?.state === 'complete' },
    { label: 'Poster', complete: hasImageType('Poster') || Boolean(movie.coverUrl) },
    { label: 'Fanart', complete: hasImageType('Fanart') },
    { label: '演员', complete: movie.actors.length > 0 || metadataComplete(value => value.includes('actor') || value.includes('演员')) },
    { label: '剧照', complete: stills.length > 0 },
    { label: '截图', complete: screenshots.length > 0 },
    { label: 'NFO', complete: Boolean(movie.nfoPath) || metadataComplete(value => value.includes('nfo')) },
  ] : []

  const openFilteredWall = (param: string, nameParam: string, item: NamedItem) => {
    navigate(`/media?${new URLSearchParams({ [param]: String(item.id), [nameParam]: item.name })}`)
  }
  const go = (movieId?: number) => movieId && navigate(`/movies/${movieId}`, { state: { context }, replace: true })
  const playSelectedFile = (mediaFileId?: number) => {
    if (!movie) return
    const filters = context?.filters ?? { query: context?.search ?? '', sort: context?.sort ?? 'newest' }
    const action = mediaFileId ? playMovieFile(movie.id, mediaFileId, filters) : playMovie(movie.id, filters)
    action.then(() => setNotice(`正在打开：${movie.code || movie.title}`)).catch((reason: Error) => setNotice(reason.message))
  }
  const play = () => {
    if (!movie) return
    playSelectedFile(playableFiles[0]?.id)
  }
  const mutate = (action: Promise<unknown>) => {
    if (!movie) return
    setBusy(true)
    action.then(() => loadMovie(movie.id)).then(() => setNotice('已保存')).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(false))
  }
  const saveRating = (value: number | null) => {
    if (!movie) return
    const sequence = ++ratingSaveSequence.current
    setMovie(current => current ? { ...current, userRating: value ?? 0, userRatingSet: value !== null } : current)
    ratingSaveChain.current = ratingSaveChain.current.catch(() => undefined).then(() => bridge.setUserState(movie.id, value === null ? { clearRating: true } : { rating: value }))
    void ratingSaveChain.current.then(() => {
      if (ratingSaveSequence.current === sequence) {
        window.dispatchEvent(new CustomEvent('lmm:user-state-updated', { detail: { movieId: movie.id, rating: value ?? 0 } }))
        setNotice(value === null ? '已清除评分' : '已保存评分')
      }
    }).catch((reason: Error) => {
      if (ratingSaveSequence.current !== sequence) return
      setNotice(reason.message)
      void loadMovie(movie.id)
    })
  }
  const observeSync = useTaskResult(() => { if (movie) void loadMovie(movie.id); setNotice('同步任务已完成，资料状态已刷新。') }, setNotice)
  const syncMetadata = () => movie && bridge.syncMovie(movie.id).then(result => { observeSync(result.taskId); setNotice(`${result.message} 可在任务中心查看进度。`) }).catch((reason: Error) => setNotice(reason.message))
  const reidentifyNumber = () => movie && mutate(bridge.reidentifyMovieNumber(movie.id))
  const saveManualNumber = () => {
    if (!movie || !manualNumber.trim()) return
    setBusy(true)
    bridge.updateMovieNumber(movie.id, manualNumber.trim())
      .then(result => loadMovie(movie.id).then(() => setNotice(result.message)))
      .then(() => setNumberDialog(false))
      .catch((reason: Error) => setNotice(reason.message))
      .finally(() => setBusy(false))
  }
  const refreshStatus = () => movie && loadMovie(movie.id).then(() => setNotice('状态已刷新')).catch((reason: Error) => setNotice(reason.message))
  const refreshImages = () => {
    clearImageMemoryCache()
    if (movie) loadMovie(movie.id).then(() => setNotice('图片状态已刷新')).catch((reason: Error) => setNotice(reason.message))
  }
  const rebuildCache = () => bridge.rebuildImageCache().then(result => setNotice(`${result.message}，${result.totalItems} 部影片`)).catch((reason: Error) => setNotice(reason.message))
  const setScreenshotAsDisplay = async (asset: ImageAsset, confirmed = false) => {
    if (!movie) return
    setScreenshotContext(undefined)
    setBusy(true)
    try {
      const result = await bridge.setScreenshotAsDisplay(movie.id, asset.id, confirmed)
      if (result.requiresConfirmation) {
        setDisplayConfirmation(asset)
        return
      }
      clearImageMemoryCache()
      setHeroOverrideUrl(undefined)
      await loadMovie(movie.id)
      window.dispatchEvent(new CustomEvent('lmm:cover-display-updated', { detail: movie.id }))
      setNotice(result.message)
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setBusy(false)
    }
  }
  const replacePoster = () => {
    if (!movie) return
    setBusy(true)
    chooseAndReplaceMovieImage(movie.id, 'Poster').then(result => result && loadMovie(movie.id).then(() => setNotice(result.message))).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(false))
  }
  const openMovieFolder = () => {
    if (!capabilities.canRevealLocalFile) {
      setNotice('远程媒体无法直接打开文件位置。')
      return
    }
    const path = primaryFile?.path
    if (!path) {
      setNotice('没有可打开的文件目录')
      return
    }
    desktopPlatform.revealFile(path).then((message) => setNotice(message)).catch((reason: Error) => setNotice(reason.message))
  }
  const openImageFolder = () => {
    if (!capabilities.canOpenLocalFolder) {
      setNotice('远程媒体无法直接打开文件位置。')
      return
    }
    const directory = imageAssets.find(asset => asset.directory)?.directory
    if (!directory) {
      openMovieFolder()
      return
    }
    desktopPlatform.openDirectory(directory).then((message) => setNotice(message)).catch((reason: Error) => setNotice(reason.message))
  }
  const openTags = () => {
    if (!movie) return
    setSelectedTags(movie.tags ?? [])
    setTagDialog(true)
    bridge.tagGroups().then((groups) => {
      setTagGroups(groups)
    }).catch((reason: Error) => setNotice(reason.message))
    bridge.tagSuggestions(movie.id).then(setTagSuggestions).catch(() => setTagSuggestions([]))
  }
  const saveTags = () => {
    if (!movie) return
    const current = new Set((movie.tags ?? []).map((item) => item.id))
    const selected = new Set(selectedTags.map((item) => item.id))
    mutate(bridge.updateMovieTags(movie.id, [...selected].filter((tag) => !current.has(tag)), [...current].filter((tag) => !selected.has(tag))))
    setTagDialog(false)
  }
  const toggleSelectedTag = (tag: NamedItem) => {
    setSelectedTags((value) => {
      if (value.some((item) => item.id === tag.id)) return value.filter((item) => item.id !== tag.id)
      const ratingIds = new Set(tagGroups.flatMap(group => group.tags.filter(item => item.isRating).map(item => item.id)))
      return ratingIds.has(tag.id) ? [...value.filter(item => !ratingIds.has(item.id)), tag] : [...value, tag]
    })
  }
  const openActors = () => {
    if (!movie) return
    setSelectedActors(movie.actors ?? [])
    setActorOptions(movie.actors ?? [])
    setActorDialog(true)
  }
  const saveActors = () => {
    if (!movie) return
    mutate(bridge.setMovieActors(movie.id, selectedActors.map((item) => item.id)))
    setActorDialog(false)
  }
  const previewDelete = () => {
    if (!movie) return
    const command = { movieIds: [movie.id], mode: 'permanent', deleteDatabaseInfo: true } satisfies SafeDeletePreviewCommand
    setDeleteCommand(command)
  }
  const previewDeleteMediaFile = (file: PlaybackFile) => {
    if (!movie) return
    setMediaFileContext(undefined)
    setDeleteCommand({ movieIds: [movie.id], mode: 'media', deleteDatabaseInfo: true, preserveMovies: true, mediaFileIds: [file.id] })
  }
  const closeDeleteDialog = () => {
    setDeleteCommand(undefined)
  }
  const handleDeleteLaunched = (result: { message: string }) => {
    closeDeleteDialog()
    navigate('/media', { replace: true })
    window.setTimeout(() => setNotice(`${result.message} 可在任务中心查看结果。`), 0)
  }
  const previewNfo = (mode: 'import' | 'export') => {
    if (!movie) return
    setBusy(true)
    setNfoMode(mode)
    ;(mode === 'import' ? bridge.previewNfoImport(movie.id) : bridge.previewNfoExport(movie.id))
      .then(setNfoPreview)
      .catch((reason: Error) => setNotice(reason.message))
      .finally(() => setBusy(false))
  }
  const confirmNfo = (separateWhenLocked = false) => {
    if (!movie || !nfoPreview) return
    setBusy(true)
    const action = nfoMode === 'import'
      ? bridge.importNfo(movie.id, nfoPreview.confirmationToken)
      : bridge.exportNfo(movie.id, nfoPreview.confirmationToken, separateWhenLocked)
    action.then(result => {
      setNfoPreview(undefined)
      setNotice(result.message)
      return loadMovie(movie.id)
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(false))
  }
  const dryRunOrganizer = () => {
    if (!movie) return
    setBusy(true)
    bridge.organizerDryRun([movie.id], organizerTemplate, organizerDestination).then(setOrganizerPreview).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(false))
  }
  const executeOrganizer = () => {
    if (!organizerPreview) return
    setBusy(true)
    bridge.executeOrganizer(organizerPreview.taskId, organizerPreview.confirmationToken).then(result => {
      setOrganizerOpen(false)
      setOrganizerPreview(undefined)
      setNotice(`${result.message} 可在任务中心查看进度。`)
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(false))
  }
  const openViewer = (items: ImageAsset[], index: number) => {
    setViewerItems(items)
    setViewerIndex(index)
    setZoom(1)
  }
  const enterFullscreen = () => {
    if (viewerImageRef.current && !document.fullscreenElement) void viewerImageRef.current.requestFullscreen()
  }
  const onImageTabChange = (_: unknown, value: 'stills' | 'screenshots' | null) => {
    if (!value) return
    setImageTab(value)
    if (value === 'stills' && stills.length === 0) setNotice('暂无剧照')
    if (value === 'screenshots' && screenshots.length === 0) setNotice('暂无截图')
  }
  const selectedTagIds = useMemo(() => new Set(selectedTags.map((tag) => tag.id)), [selectedTags])
  useEffect(() => {
    if (!tagDialog) return
    const place = () => {
      const rect = detailInfoRef.current?.getBoundingClientRect()
      if (!rect) return
      const width = Math.min(window.innerWidth - 16, Math.max(280, rect.width - 8))
      const left = Math.max(8, Math.min(rect.left + 4, window.innerWidth - width - 8))
      // Keep the tag picker above the detail action bar so it does not cover
      // the return/play/sync/navigation controls at the bottom of the panel.
      const top = Math.max(8, Math.min(rect.top + 12, window.innerHeight - 360))
      const height = Math.max(280, Math.min(rect.height - 132, window.innerHeight - top - 8))
      setTagDialogLayout({ top, left, width, height })
    }
    place()
    window.addEventListener('resize', place)
    window.addEventListener('scroll', place, true)
    return () => { window.removeEventListener('resize', place); window.removeEventListener('scroll', place, true) }
  }, [tagDialog])
  useEffect(() => {
    const element = heroGridRef.current
    if (!element) return
    const updateHeight = () => setPreservedHeroHeight(Math.round(Math.max(360, (element.clientWidth - 332) * 9 / 16)))
    updateHeight()
    const observer = new ResizeObserver(updateHeight)
    observer.observe(element)
    return () => observer.disconnect()
  }, [movie?.id])
  const heroColumns = { xs: '1fr', xl: 'minmax(0, 1fr) 640px' }

  return <Box sx={{ '@keyframes detailIn': { from: { opacity: 0, transform: 'translateY(10px)' }, to: { opacity: 1, transform: 'translateY(0)' } } }}>
    {error && <Alert severity="error">{error}</Alert>}
    {!movie && !error ? <Box sx={{ minHeight: 420, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box> : movie && <Stack spacing={1.75} sx={{ minWidth: 0, animation: 'detailIn .32s ease both', '@media (prefers-reduced-motion: reduce)': { animation: 'none' } }}>
      <Box ref={heroGridRef} sx={{ display: 'grid', gridTemplateColumns: heroColumns, gap: 1.5, minWidth: 0, alignItems: 'start' }}>
        <Stack spacing={1.75} sx={{ minWidth: 0 }}>
          <Box sx={{ aspectRatio: { xs: '16 / 9', xl: 'auto' }, height: { xl: preservedHeroHeight ? `${preservedHeroHeight}px` : undefined }, minHeight: { xs: 250, md: 360 }, bgcolor: 'background.default', display: 'grid', placeItems: 'center', overflow: 'hidden', border: 1, borderColor: 'divider', borderRadius: 1 }}>
          {displayedHeroImageUrl && !posterFailed ? <SmartImage src={displayedHeroImageUrl} alt={movie.code || movie.title || ''} fit="contain" eager bgcolor="background.default" onError={() => setPosterFailed(true)}/> : <Typography color="text.disabled">{posterFailed ? '图片损坏或不可用' : '暂无图片'}</Typography>}
          </Box>
          <DetailImageRail imageTab={imageTab} displayedImages={displayedImages} heroImageUrl={heroImageUrl} heroOverrideUrl={heroOverrideUrl} onImageTabChange={onImageTabChange} onSelect={(asset) => { setHeroOverrideUrl(asset.id === 0 || asset.url === heroImageUrl ? undefined : asset.url); setPosterFailed(false) }} onScreenshotContextMenu={(event, asset) => { event.preventDefault(); event.stopPropagation(); setScreenshotContext({ asset, x: event.clientX, y: event.clientY }) }}/>
        </Stack>
        <Stack ref={detailInfoRef} spacing={.75} sx={{ minWidth: 0, p: { xs: 2, md: 2.5 }, border: 1, borderColor: 'divider', borderRadius: 1 }}>
          <Box sx={{ minWidth: 0 }}>
            <Typography variant="h5" sx={{ fontWeight: 850 }}>{movie.code || '番号未知'}</Typography>
            <Typography variant="body2" color="text.secondary" sx={{ mt: .75, lineHeight: 1.7, overflowWrap: 'anywhere' }}>{movie.title || movie.originalTitle || movie.code || `影片 ${movie.id}`}</Typography>
          </Box>
          <DetailField label="演员"><DetailActorRail actors={movie.actors} onOpen={(actorId) => navigate(`/actors/${actorId}`)}/></DetailField>
          <DetailField label="发行日期"><Typography variant="body2">{date(movie.releaseDate)}</Typography></DetailField>
          <DetailField label="简介">
            <Typography
              component={movie.description ? 'button' : 'p'}
              type={movie.description ? 'button' : undefined}
              onClick={() => movie.description && setDescriptionExpanded(value => !value)}
              color="text.secondary"
              sx={{
                appearance: 'none',
                border: 0,
                bgcolor: 'transparent',
                color: 'text.secondary',
                cursor: movie.description ? 'pointer' : 'default',
                font: 'inherit',
                lineHeight: 1.7,
                p: 0,
                textAlign: 'left',
                whiteSpace: descriptionExpanded ? 'pre-wrap' : 'nowrap',
                overflow: 'hidden',
                textOverflow: descriptionExpanded ? 'clip' : 'ellipsis',
                width: '100%',
              }}
            >{movie.description || '暂无简介'}</Typography>
          </DetailField>
          <DetailField label="时长"><Typography variant="body2">{formatDuration(movie.durationSeconds)}</Typography></DetailField>
          <DetailField label="文件大小"><Typography variant="body2">{formatSize(primaryFile?.fileSize ?? 0)}</Typography></DetailField>
          {movie.numberRecognition && <>
            <DetailField label="原始文件名"><Typography variant="body2" sx={{ overflowWrap: 'anywhere' }}>{movie.numberRecognition.originalFileName}</Typography></DetailField>
            <DetailField label="识别番号"><Typography variant="body2">{movie.numberRecognition.detectedNumber || '未识别'}</Typography></DetailField>
            <DetailField label="标准番号"><Typography variant="body2">{movie.numberRecognition.normalizedNumber || '未识别'}</Typography></DetailField>
            <DetailField label="识别规则"><Typography variant="body2">{movie.numberRecognition.matchedRule || '无匹配规则'}</Typography></DetailField>
            <DetailField label="识别置信度"><Typography variant="body2">{Math.round(movie.numberRecognition.confidence * 100)}%</Typography></DetailField>
          </>}
          <DetailField label="厂商"><InlineEntityList items={movie.studios} onOpen={(item) => openFilteredWall('studioId', 'studioName', item)}/></DetailField>
          <DetailField label="导演"><InlineEntityList items={movie.directors} onOpen={(item) => openFilteredWall('directorId', 'directorName', item)}/></DetailField>
          <DetailField label="系列"><InlineEntityList items={movie.series} onOpen={(item) => openFilteredWall('seriesId', 'seriesName', item)}/></DetailField>
          <DetailField label="标签"><InlineEntityList items={movie.genres} onOpen={(item) => openFilteredWall('genreId', 'genreName', item)}/></DetailField>
          <DetailField label="来源页"><SourceLink value={movie.sourceUrl} onOpen={(url) => capabilities.isWeb ? window.open(url, '_blank', 'noopener,noreferrer') : desktopPlatform.openUrl(url).catch((reason: Error) => setNotice(reason.message))}/></DetailField>
          <DetailField label="评分">
            <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
              <Rating value={movie.userRatingSet ? movie.userRating : 0} precision={1} size="large" onChange={(_, value) => saveRating(value)} sx={{ '& .MuiRating-icon': { p: .25 } }}/>
              <Button size="small" disabled={!movie.userRatingSet} onClick={() => saveRating(null)}>清除评分</Button>
            </Stack>
          </DetailField>
          <DetailField label="我的标签">
            <Stack spacing={.75}>
              <InlineEntityList items={movie.tags} onOpen={(item) => openFilteredWall('customTagId', 'customTagName', item)}/>
              <Button size="small" variant="text" startIcon={<AddRoundedIcon/>} onClick={openTags} sx={{ alignSelf: 'flex-start', px: 0 }}>添加标签</Button>
            </Stack>
          </DetailField>
          <Box sx={{ position: 'sticky', bottom: 0, zIndex: 1, mt: 'auto', pt: 1, pb: .5, bgcolor: 'background.paper', borderTop: 1, borderColor: 'divider' }}>
            <Stack direction="row" spacing={1.25} useFlexGap sx={{ flexWrap: 'wrap' }}>
              <Button variant="outlined" startIcon={<ArrowBackRoundedIcon/>} onClick={() => navigate(-1)}>返回</Button>
              <Button variant="contained" startIcon={<PlayArrowRoundedIcon/>} onClick={play}>播放影片</Button>
              <Button variant="outlined" startIcon={<SyncRoundedIcon/>} onClick={syncMetadata}>重新同步</Button>
              <Button variant="outlined" startIcon={<NavigateBeforeRoundedIcon/>} disabled={!neighbors.previousId} onClick={() => go(neighbors.previousId)}>上一步</Button>
              <Button variant="outlined" endIcon={<NavigateNextRoundedIcon/>} disabled={!neighbors.nextId} onClick={() => go(neighbors.nextId)}>下一步</Button>
            </Stack>
          </Box>
          {playableFiles.length > 1 && <Box sx={{ minWidth: 0, p: 1.25, border: 1, borderColor: 'divider', borderRadius: 1 }}>
            <SectionTitle icon={<FolderRoundedIcon/>} title="关联文件"/>
            <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(min(100%, 76px), 1fr))', maxWidth: 568, gap: .75, minWidth: 0 }}>
              {playableFiles.map((file) => <Tooltip key={file.id} title={playbackFileName(file)} placement="top" arrow>
                <Button
                  variant={file.primary ? 'contained' : 'outlined'}
                  onClick={() => playSelectedFile(file.id)}
                  onContextMenu={(event) => { event.preventDefault(); event.stopPropagation(); setMediaFileContext({ file, x: event.clientX, y: event.clientY }) }}
                  sx={{ minWidth: 0, minHeight: 58, px: .5, py: .5, display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', textTransform: 'none', overflow: 'hidden', lineHeight: 1.2 }}
                >
                  <Typography component="span" variant="caption" sx={{ fontWeight: 800, lineHeight: 1.25, whiteSpace: 'nowrap', maxWidth: '100%', overflow: 'hidden', textOverflow: 'ellipsis' }}>{playbackFileLabel(file)}</Typography>
                  <Typography component="span" variant="caption" sx={{ opacity: .78, maxWidth: '100%', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{playbackFileName(file)}</Typography>
                </Button>
              </Tooltip>)}
            </Box>
          </Box>}
        </Stack>
      </Box>

      <Divider/>

      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'minmax(0,1fr) minmax(0,1fr)' }, gap: 2, alignItems: 'start' }}>
      <Box sx={{ minWidth: 0 }}>
        <SectionTitle icon={<FolderRoundedIcon/>} title="文件信息"/>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: '160px minmax(0,1fr)' }, gap: 1 }}>
          <Typography color="text.secondary">文件名：</Typography><Typography sx={{ overflowWrap: 'anywhere' }}>{primaryFile?.fileName || '暂无'}</Typography>
          <Typography color="text.secondary">分辨率：</Typography><Typography>未读取</Typography>
          <Typography color="text.secondary">视频编码：</Typography><Typography>未读取</Typography>
          <Typography color="text.secondary">音频编码：</Typography><Typography>未读取</Typography>
          <Typography color="text.secondary">大小：</Typography><Typography>{formatSize(primaryFile?.fileSize ?? 0)}</Typography>
          <Typography color="text.secondary">时长：</Typography><Typography>{formatDuration(movie.durationSeconds)}</Typography>
          <Typography color="text.secondary">路径：</Typography><Typography sx={{ overflowWrap: 'anywhere' }}>{primaryFile?.path || '暂无'}</Typography>
        </Box>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', mt: 2 }}>
          {capabilities.canRevealLocalFile && <Button variant="outlined" startIcon={<FolderRoundedIcon/>} onClick={openMovieFolder}>打开目录</Button>}
          <Button variant="outlined" disabled={busy} onClick={() => previewNfo('import')}>导入 NFO</Button>
          <Button variant="outlined" disabled={busy} onClick={() => previewNfo('export')}>导出 NFO</Button>
          <Button variant="outlined" disabled={busy} onClick={() => { setOrganizerOpen(true); setOrganizerPreview(undefined) }}>整理文件</Button>
          <Button variant="outlined" startIcon={<SellRoundedIcon/>} onClick={openTags}>编辑我的标签</Button>
          <Button variant="outlined" onClick={openActors}>编辑演员</Button>
          <Button variant="text" color="error" startIcon={<DeleteOutlineRoundedIcon/>} onClick={previewDelete}>永久删除原始影片</Button>
        </Stack>
      </Box>

      <Box sx={{ minWidth: 0 }}>
        <SectionTitle icon={<InfoOutlinedIcon/>} title="元数据状态"/>
        <Stack spacing={1} sx={{ maxWidth: 360 }}>
          {statusRows.map(item => <Box key={item.label} sx={{ display: 'flex', justifyContent: 'space-between', gap: 2 }}>
            <Typography>{item.label}：</Typography>
            <Typography color={item.complete ? 'success.main' : 'warning.main'} sx={{ fontWeight: 850 }}>{item.complete ? '✓' : '缺失'}</Typography>
          </Box>)}
        </Stack>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', mt: 2 }}>
          <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} onClick={refreshStatus}>刷新状态</Button>
          <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} onClick={refreshImages}>刷新图片</Button>
          <Button variant="outlined" disabled={busy} onClick={replacePoster}>替换 Poster</Button>
          <Button variant="outlined" onClick={rebuildCache}>重新生成缓存</Button>
          {capabilities.canOpenLocalFolder && <Button variant="outlined" startIcon={<CameraAltRoundedIcon/>} onClick={openImageFolder}>打开图片目录</Button>}
          {movie.numberRecognition && <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={busy} onClick={reidentifyNumber}>重新识别</Button>}
          {movie.numberRecognition && <Button variant="outlined" disabled={busy} onClick={() => { setManualNumber(movie.code || ''); setNumberDialog(true) }}>手动修改番号</Button>}
        </Stack>
      </Box>
      </Box>
    </Stack>}

    <Dialog open={numberDialog} onClose={() => !busy && setNumberDialog(false)} fullWidth maxWidth="xs">
      <DialogTitle>手动修改番号</DialogTitle>
      <DialogContent><TextField autoFocus fullWidth margin="normal" label="番号" value={manualNumber} onChange={event => setManualNumber(event.target.value)} helperText="只更新数据库标准番号，不修改原始文件名或路径。"/></DialogContent>
      <DialogActions><Button onClick={() => setNumberDialog(false)}>取消</Button><Button variant="contained" disabled={busy || !manualNumber.trim()} onClick={saveManualNumber}>保存番号</Button></DialogActions>
    </Dialog>

    <Dialog open={tagDialog} onClose={() => setTagDialog(false)} maxWidth={false} sx={{ '& .MuiDialog-container': { alignItems: 'flex-start', justifyContent: 'flex-start' } }} slotProps={{ paper: { sx: { m: 0, position: 'fixed', top: tagDialogLayout?.top ?? 8, left: tagDialogLayout?.left ?? 8, width: tagDialogLayout?.width ?? 'calc(100vw - 16px)', height: tagDialogLayout?.height ?? 'calc(100vh - 16px)', maxHeight: 'calc(100vh - 16px)', display: 'flex', flexDirection: 'column' } } }}>
      <DialogTitle>选择我的标签</DialogTitle>
      <DialogContent sx={{ minHeight: 0, overflowY: 'auto' }}>
        <Box sx={{ mt: 1.5 }}>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', fontWeight: 800, mb: .75 }}>已选择 {selectedTags.length} 个</Typography>
          {selectedTags.length ? <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1 }}>
            {selectedTags.map((tag) => <Button key={tag.id} size="small" variant="contained" onClick={() => toggleSelectedTag(tag)} sx={{ borderRadius: 999, minWidth: 0, px: 1.25, py: .35, textTransform: 'none' }}>
              {tag.name}
              <Box component="span" aria-label={`取消选择 ${tag.name}`} onClick={(event) => { event.stopPropagation(); toggleSelectedTag(tag) }} sx={{ ml: .75, fontWeight: 900, lineHeight: 1 }}>×</Box>
            </Button>)}
          </Box> : <Typography variant="body2" color="text.disabled">还没有选择标签</Typography>}
        </Box>
        <Paper variant="outlined" sx={{ mt: 1.5, p: 1.25, borderRadius: 2 }}>
          <Stack spacing={1.5}>
            {tagGroups.map((group) => <Box key={group.id}>
              <Typography variant="subtitle2" sx={{ fontWeight: 800, mb: .75 }}>{group.name}</Typography>
              <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1 }}>
                {group.tags.map((tag) => {
                  const item = { id: tag.id, name: tag.name }
                  const selected = selectedTagIds.has(tag.id)
                  const suggestion = !selected && tagSuggestions.find(item => item.id === tag.id)
                  return <Tooltip key={tag.id} title={suggestion ? `智能提示：${suggestion.reason}` : ''}>
                    <Button size="small" variant={selected ? 'contained' : 'outlined'} color={selected ? 'primary' : 'inherit'} onClick={() => toggleSelectedTag(item)} sx={{ borderRadius: 999, minWidth: 0, px: 1.25, py: .45, textTransform: 'none', ...(suggestion ? { borderColor: 'warning.main', color: 'warning.light', backgroundColor: 'rgba(255,183,77,.10)' } : {}) }}>
                      {selected ? `✓ ${tag.name}` : tag.name}
                    </Button>
                  </Tooltip>
                })}
              </Box>
            </Box>)}
            {!tagGroups.length && <Typography variant="body2" color="text.disabled">暂无自定义标签</Typography>}
          </Stack>
        </Paper>
      </DialogContent>
      <DialogActions><Button sx={{ mr: 'auto' }} onClick={() => { setTagDialog(false); navigate('/tags/custom') }}>标签管理</Button><Button onClick={() => setTagDialog(false)}>取消</Button><Button variant="contained" onClick={saveTags}>保存</Button></DialogActions>
    </Dialog>

    <Dialog open={actorDialog} onClose={() => setActorDialog(false)} fullWidth maxWidth="sm">
      <DialogTitle>编辑演员关系</DialogTitle>
      <DialogContent>
        <Autocomplete multiple filterOptions={(options) => options} options={actorOptions} value={selectedActors} isOptionEqualToValue={(a, b) => a.id === b.id} getOptionLabel={(option) => option.name} onInputChange={(_, value) => setActorSearch(value)} onChange={(_, value) => setSelectedActors(value)} renderInput={(params) => <TextField {...params} autoFocus label="搜索并选择演员" margin="normal"/>}/>
      </DialogContent>
      <DialogActions><Button onClick={() => setActorDialog(false)}>取消</Button><Button variant="contained" onClick={saveActors}>保存</Button></DialogActions>
    </Dialog>

    <SafeDeleteDialog command={deleteCommand} onClose={closeDeleteDialog} onLaunched={handleDeleteLaunched}/>

    <Menu
      open={Boolean(screenshotContext)}
      onClose={() => setScreenshotContext(undefined)}
      anchorReference="anchorPosition"
      anchorPosition={screenshotContext ? { top: screenshotContext.y, left: screenshotContext.x } : undefined}
    >
      <MenuItem onClick={() => screenshotContext && void setScreenshotAsDisplay(screenshotContext.asset)}>设为影片墙和详情页展示图</MenuItem>
    </Menu>

    <Menu
      open={Boolean(mediaFileContext)}
      onClose={() => setMediaFileContext(undefined)}
      anchorReference="anchorPosition"
      anchorPosition={mediaFileContext ? { top: mediaFileContext.y, left: mediaFileContext.x } : undefined}
    >
      <MenuItem onClick={() => mediaFileContext && previewDeleteMediaFile(mediaFileContext.file)}>删除此文件</MenuItem>
    </Menu>

    <Dialog open={Boolean(displayConfirmation)} onClose={() => !busy && setDisplayConfirmation(undefined)} maxWidth="sm" fullWidth>
      <DialogTitle>确认替换展示图</DialogTitle>
      <DialogContent>
        <DialogContentText>该影片已有番号和同步图片。确认后，所选截图会覆盖影片墙和详情页大图的展示选择，原始截图和同步图片文件仍会保留。</DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setDisplayConfirmation(undefined)} disabled={busy}>取消</Button>
        <Button variant="contained" color="warning" disabled={busy || !displayConfirmation} onClick={() => { const asset = displayConfirmation; setDisplayConfirmation(undefined); if (asset) void setScreenshotAsDisplay(asset, true) }}>确认设置</Button>
      </DialogActions>
    </Dialog>

    <Dialog open={Boolean(nfoPreview)} onClose={() => setNfoPreview(undefined)} maxWidth="sm" fullWidth>
      <DialogTitle>{nfoMode === 'import' ? '导入 NFO 预览' : '导出 NFO 预览'}</DialogTitle>
      <DialogContent>
        <DialogContentText sx={{ overflowWrap: 'anywhere' }}>{nfoPreview?.path}</DialogContentText>
        {nfoPreview?.changes.length ? <Alert severity="info" sx={{ mt: 2 }}>将处理：{nfoPreview.changes.join('、')}</Alert> : null}
        {nfoPreview?.conflicts.length ? <Alert severity="warning" sx={{ mt: 1 }}>冲突字段保持原值：{nfoPreview.conflicts.join('、')}</Alert> : null}
        {nfoPreview?.warnings.map((warning) => <Alert key={warning} severity="warning" sx={{ mt: 1 }}>{warning}</Alert>)}
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setNfoPreview(undefined)}>取消</Button>
        {nfoMode === 'export' && nfoPreview && !nfoPreview.canApply && <Button variant="outlined" onClick={() => confirmNfo(true)}>另存为 .lmm.nfo</Button>}
        <Button variant="contained" disabled={busy || Boolean(nfoPreview && !nfoPreview.canApply)} onClick={() => confirmNfo()}>{nfoMode === 'import' ? '确认导入' : '确认导出'}</Button>
      </DialogActions>
    </Dialog>

    <Dialog open={organizerOpen} onClose={() => !busy && setOrganizerOpen(false)} maxWidth="md" fullWidth>
      <DialogTitle>整理文件</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ mt: 1 }}>
          <TextField label="文件名模板" value={organizerTemplate} onChange={event => { setOrganizerTemplate(event.target.value); setOrganizerPreview(undefined) }} helperText="支持 {Code}、{Title}、{Year}、{Actors}"/>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
            <TextField fullWidth label="目标文件夹" value={organizerDestination ? organizerDestination.split(/[\\/]/).filter(Boolean).at(-1) : '原文件夹（仅重命名）'} slotProps={{ input: { readOnly: true } }} helperText="不会覆盖任何已有目标。"/>
            <Button variant="outlined" startIcon={<FolderRoundedIcon/>} onClick={() => void chooseOrganizerDestination()}>选择文件夹</Button>
            {organizerDestination && <Button variant="text" onClick={() => { setOrganizerDestination(''); setOrganizerPreview(undefined) }}>使用原文件夹</Button>}
          </Stack>
          {organizerPreview && <>
            <Alert severity={organizerPreview.conflictItems ? 'error' : 'success'}>Dry Run：{organizerPreview.validItems} 项可执行，{organizerPreview.conflictItems} 项冲突。尚未修改文件。</Alert>
            {organizerPreview.items.map(item => <Paper key={item.mediaFileId} variant="outlined" sx={{ p: 1.5 }}>
              <Typography variant="caption" color="text.secondary">原路径</Typography>
              <Typography variant="body2" sx={{ overflowWrap: 'anywhere' }}>{item.sourcePath}</Typography>
              <Typography variant="caption" color="text.secondary">目标路径</Typography>
              <Typography variant="body2" sx={{ overflowWrap: 'anywhere' }}>{item.destinationPath}</Typography>
              {item.conflict && <Alert severity="error" sx={{ mt: 1 }}>{item.conflict}</Alert>}
            </Paper>)}
          </>}
        </Stack>
      </DialogContent>
      <DialogActions><Button onClick={() => setOrganizerOpen(false)}>取消</Button><Button variant="outlined" disabled={busy} onClick={dryRunOrganizer}>Dry Run</Button><Button variant="contained" disabled={busy || !organizerPreview || organizerPreview.conflictItems > 0} onClick={executeOrganizer}>确认并进入任务</Button></DialogActions>
    </Dialog>

    <Dialog open={Boolean(currentViewer)} onClose={() => setViewerItems([])} maxWidth="lg" fullWidth>
      <DialogTitle>{imageTab === 'stills' ? '剧照' : '截图'} {viewerItems.length ? `${viewerIndex + 1} / ${viewerItems.length}` : ''}</DialogTitle>
      <DialogContent onWheel={event => { event.preventDefault(); setZoom(value => Math.max(.4, Math.min(4, value + (event.deltaY < 0 ? .15 : -.15)))) }} sx={{ height: '72vh', display: 'grid', placeItems: 'center', overflow: 'auto', bgcolor: 'background.default' }}>
        {currentViewerImage.url && (
          <Box component="img" ref={viewerImageRef} src={currentViewerImage.url} alt={currentViewer?.type} onError={() => { void currentViewerImage.retryOnce() }} onDoubleClick={enterFullscreen} sx={{ maxWidth: zoom === 1 ? '100%' : 'none', maxHeight: zoom === 1 ? '100%' : 'none', transform: `scale(${zoom})`, transformOrigin: 'center', transition: 'transform .12s ease' }}/>
        )}
      </DialogContent>
      <DialogActions>
        <Button startIcon={<NavigateBeforeRoundedIcon/>} disabled={viewerIndex <= 0} onClick={() => setViewerIndex(value => Math.max(0, value - 1))}>上一张</Button>
        <Button endIcon={<NavigateNextRoundedIcon/>} disabled={viewerIndex >= viewerItems.length - 1} onClick={() => setViewerIndex(value => Math.min(viewerItems.length - 1, value + 1))}>下一张</Button>
        <Button startIcon={<ZoomOutRoundedIcon/>} onClick={() => setZoom(value => Math.max(.4, value - .25))}>缩小</Button>
        <Button startIcon={<ZoomInRoundedIcon/>} onClick={() => setZoom(value => Math.min(4, value + .25))}>放大</Button>
        <Button onClick={() => setZoom(1)}>适应窗口</Button>
        <Button onClick={enterFullscreen}>全屏</Button>
        <Button onClick={() => setViewerItems([])}>关闭</Button>
      </DialogActions>
    </Dialog>

    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </Box>
}
