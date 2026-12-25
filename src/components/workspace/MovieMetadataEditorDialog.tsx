import AddRoundedIcon from '@mui/icons-material/AddRounded'
import AutoFixHighRoundedIcon from '@mui/icons-material/AutoFixHighRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import DescriptionOutlinedIcon from '@mui/icons-material/DescriptionOutlined'
import LockOpenRoundedIcon from '@mui/icons-material/LockOpenRounded'
import LockRoundedIcon from '@mui/icons-material/LockRounded'
import NavigateNextRoundedIcon from '@mui/icons-material/NavigateNextRounded'
import TimerOutlinedIcon from '@mui/icons-material/TimerOutlined'
import UploadRoundedIcon from '@mui/icons-material/UploadRounded'
import { copyTextToClipboard } from '@/utils/clipboard'
import {
  Alert,
  Autocomplete,
  Box,
  Button,
  Checkbox,
  Chip,
  CircularProgress,
  Dialog,
  DialogContent,
  DialogTitle,
  FormControlLabel,
  IconButton,
  Radio,
  RadioGroup,
  Rating,
  Slider,
  Stack,
  Tab,
  Tabs,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { alpha, useTheme } from '@mui/material/styles'
import { useCallback, useEffect, useMemo, useRef, useState, type DragEvent, type ReactNode } from 'react'
import { appConfirm } from '@/components/AppConfirmDialog'
import { SmartImage, clearImageMemoryCacheForMovie } from '@/components/SmartImage'
import { bridge } from '@/services/bridge'
import { invalidateCoverCrop } from '@/services/coverCropBatch'
import { invalidateMovieImages, prefetchAssetImageTickets } from '@/services/imageResources'
import type {
  ImageAsset,
  MovieMetadataEditorSaveCommand,
  MovieMetadataEditorState,
} from '@/types/media'

const QUICK_FEATURE_PILLS = ['字幕', '无码', 'AI-破解', '有码', '4K', 'VR'] as const

const LIBRARY_LABELS: Record<string, string> = {
  Standard: '标准库',
  Local: '本地库',
  Folder: '文件夹库',
}

const isEmptyLockValue = (value: unknown): boolean => {
  if (value === null || value === undefined) return true
  if (typeof value === 'string') return value.trim().length === 0
  if (Array.isArray(value)) return value.length === 0
  if (typeof value === 'number') return value <= 0
  return false
}

interface EditorDraft {
  code: string
  title: string
  originalTitle: string
  releaseDate: string
  runtimeMinutes: number
  providerRating: number
  userRating: number
  clearUserRating: boolean
  studio: string
  director: string
  series: string
  publisher: string
  description: string
  actors: string[]
  genres: string[]
  tags: string[]
}

interface EntitySuggestions {
  actors: string[]
  studios: string[]
  directors: string[]
  series: string[]
  genres: string[]
  tags: string[]
}

const EMPTY_SUGGESTIONS: EntitySuggestions = {
  actors: [],
  studios: [],
  directors: [],
  series: [],
  genres: [],
  tags: [],
}

export interface MovieMetadataEditorDialogProps {
  open: boolean
  movieId?: number
  nextMovieId?: number
  onClose: () => void
  onSaved: (movieId: number, message: string, goNext?: boolean) => void | Promise<void>
  onImagesChanged?: (movieId: number, message: string) => void | Promise<void>
}

function draftFromState(state: MovieMetadataEditorState): EditorDraft {
  return {
    code: state.code || '',
    title: state.title || '',
    originalTitle: state.originalTitle || '',
    releaseDate: state.releaseDate || '',
    runtimeMinutes: state.runtimeMinutes || 0,
    providerRating: state.providerRating || 0,
    userRating: state.userRatingSet ? state.userRating : 0,
    clearUserRating: false,
    studio: state.studio || '',
    director: state.director || '',
    series: state.series || '',
    publisher: state.publisher || '',
    description: state.description || '',
    actors: state.actors ?? [],
    genres: state.genres ?? [],
    tags: state.tags ?? [],
  }
}

function buildSaveCommand(draft: EditorDraft, locks: Set<string>, writeNfo: boolean, nfoPolicy: string): MovieMetadataEditorSaveCommand {
  return {
    code: draft.code,
    title: draft.title,
    originalTitle: draft.originalTitle,
    releaseDate: draft.releaseDate,
    runtimeMinutes: draft.runtimeMinutes,
    providerRating: draft.providerRating > 0 ? draft.providerRating : 0,
    userRating: draft.userRating > 0 ? draft.userRating : undefined,
    clearUserRating: draft.clearUserRating && draft.userRating === 0,
    studio: draft.studio,
    director: draft.director,
    series: draft.series,
    publisher: draft.publisher,
    description: draft.description,
    actors: draft.actors,
    genres: draft.genres,
    tags: draft.tags,
    lockedFields: Array.from(locks),
    writeNfo,
    nfoPolicy,
  }
}

function mergeUniqueStrings(current: string[], additions: string[]): string[] {
  const seen = new Set(current.map((v) => v.trim().toLowerCase()))
  const next = [...current]
  for (const item of additions) {
    const clean = item.trim()
    if (clean && !seen.has(clean.toLowerCase())) {
      seen.add(clean.toLowerCase())
      next.push(clean)
    }
  }
  return next
}

function normalizeUniqueStrings(values: string[]): string[] {
  return mergeUniqueStrings([], values)
}

function appendPendingItem(current: string[], pending: string): string[] {
  const clean = pending.trim()
  if (!clean) return current
  if (current.some((item) => item.trim().toLowerCase() === clean.toLowerCase())) return current
  return [...current, clean]
}

export function MovieMetadataEditorDialog({
  open,
  movieId,
  nextMovieId,
  onClose,
  onSaved,
  onImagesChanged,
}: MovieMetadataEditorDialogProps) {
  const theme = useTheme()
  const subtleSurface = alpha(theme.palette.text.primary, theme.palette.mode === 'dark' ? 0.035 : 0.025)
  const [loading, setLoading] = useState(false)
  const [saving, setSaving] = useState(false)
  const [busyAction, setBusyAction] = useState<string | null>(null)
  const [error, setError] = useState('')
  const [statusMessage, setStatusMessage] = useState('')
  const [tab, setTab] = useState<'form' | 'xml'>('form')
  const [galleryTab, setGalleryTab] = useState<'stills' | 'screenshots' | 'gifs'>('stills')

  const [state, setState] = useState<MovieMetadataEditorState>()
  const [draft, setDraft] = useState<EditorDraft>()
  const [baseline, setBaseline] = useState<EditorDraft>()
  const [locks, setLocks] = useState<Set<string>>(new Set())
  const [origTitleOpen, setOrigTitleOpen] = useState(false)
  const [writeNfo, setWriteNfo] = useState(true)
  const [nfoPolicy, setNfoPolicy] = useState<'separate' | 'overwrite' | 'none'>('separate')

  const [suggestions, setSuggestions] = useState<EntitySuggestions>(EMPTY_SUGGESTIONS)
  const [actorsInput, setActorsInput] = useState('')
  const [genresInput, setGenresInput] = useState('')
  const [tagsInput, setTagsInput] = useState('')
  const [imageAssets, setImageAssets] = useState<ImageAsset[]>([])
  const [xmlPreview, setXmlPreview] = useState<{ xml: string; baseXml: string; targetPath?: string }>({ xml: '', baseXml: '' })
  const [xmlLoading, setXmlLoading] = useState(false)
  const [lightbox, setLightbox] = useState<{ url: string; caption: string } | null>(null)
  const [dragTarget, setDragTarget] = useState<'Poster' | 'Fanart' | 'Preview' | 'Screenshot' | 'GIF' | null>(null)

  const posterInputRef = useRef<HTMLInputElement>(null)
  const fanartInputRef = useRef<HTMLInputElement>(null)
  const stillsInputRef = useRef<HTMLInputElement>(null)
  const screenshotsInputRef = useRef<HTMLInputElement>(null)
  const gifInputRef = useRef<HTMLInputElement>(null)

  const refreshImages = useCallback(async (targetMovieId: number, notifyParent = false, notice = '') => {
    invalidateCoverCrop(targetMovieId)
    invalidateMovieImages(targetMovieId)
    clearImageMemoryCacheForMovie(targetMovieId)
    const freshAssets = await bridge.movieImages(targetMovieId)
    const ids = freshAssets.filter((a) => a.id > 0).map((a) => a.id)
    if (ids.length > 0) void prefetchAssetImageTickets(ids)
    setImageAssets(freshAssets)
    window.dispatchEvent(new CustomEvent('lmm:cover-display-updated', { detail: targetMovieId }))
    if (notifyParent && notice) {
      await onImagesChanged?.(targetMovieId, notice)
    }
  }, [onImagesChanged])

  useEffect(() => {
    if (!open || !movieId) return
    const onImagesUpdated = (event: Event) => {
      const detail = (event as CustomEvent<{ movieId?: number }>).detail
      if (detail?.movieId === movieId) {
        void refreshImages(movieId, false)
      }
    }
    window.addEventListener('lmm:movie-images-updated', onImagesUpdated)
    return () => window.removeEventListener('lmm:movie-images-updated', onImagesUpdated)
  }, [open, movieId, refreshImages])

  useEffect(() => {
    if (!open || !movieId) return
    const controller = new AbortController()
    setLoading(true)
    setError('')
    setStatusMessage('')
    setTab('form')
    setActorsInput('')
    setGenresInput('')
    setTagsInput('')

    Promise.all([
      bridge.movieMetadataEditor(movieId, controller.signal),
      bridge.movieImages(movieId, controller.signal),
    ])
      .then(([editorState, assets]) => {
        if (controller.signal.aborted) return
        const initialDraft = draftFromState(editorState)
        setState(editorState)
        setDraft(initialDraft)
        setBaseline(initialDraft)
        setLocks(new Set(editorState.lockedFields))
        setOrigTitleOpen(Boolean(initialDraft.originalTitle))
        setWriteNfo(editorState.nfo.defaultWriteNfo)
        setNfoPolicy('separate')
        setImageAssets(assets)
        const ids = assets.filter((a) => a.id > 0).map((a) => a.id)
        if (ids.length > 0) void prefetchAssetImageTickets(ids)
        const hasStills = assets.some((a) => a.type === 'Preview')
        const hasShots = assets.some((a) => a.type === 'Screenshot')
        setGalleryTab(!hasStills && hasShots ? 'screenshots' : 'stills')
      })
      .catch((reason: Error) => {
        if (!controller.signal.aborted) setError(reason.message || '加载元数据失败。')
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })

    return () => controller.abort()
  }, [open, movieId])

  useEffect(() => {
    if (!open) return
    let active = true
    Promise.all([
      bridge.entities('actors', '', 'count', 200, 0).catch(() => ({ items: [] })),
      bridge.entities('studios', '', 'count', 120, 0).catch(() => ({ items: [] })),
      bridge.entities('directors', '', 'count', 120, 0).catch(() => ({ items: [] })),
      bridge.entities('series', '', 'count', 120, 0).catch(() => ({ items: [] })),
      bridge.entities('genres', '', 'count', 200, 0).catch(() => ({ items: [] })),
      bridge.entities('tags', '', 'count', 200, 0).catch(() => ({ items: [] })),
    ]).then(([actors, studios, directors, series, genres, tags]) => {
      if (!active) return
      setSuggestions({
        actors: actors.items.map((x) => x.name),
        studios: studios.items.map((x) => x.name),
        directors: directors.items.map((x) => x.name),
        series: series.items.map((x) => x.name),
        genres: genres.items.map((x) => x.name),
        tags: tags.items.map((x) => x.name).filter((n) => !['五星', '四星', '三星', '二星', '一星'].includes(n)),
      })
    })
    return () => { active = false }
  }, [open])

  const changedCount = useMemo(() => {
    if (!draft || !baseline) return 0
    return (Object.keys(draft) as Array<keyof EditorDraft>).filter(
      (k) => k !== 'clearUserRating' && JSON.stringify(draft[k]) !== JSON.stringify(baseline[k]),
    ).length
  }, [baseline, draft])

  const effectivePolicy = useMemo(() => {
    if (!writeNfo) return 'none'
    const isProtectedUser = Boolean(state?.nfo.hasNfo && (state.nfo.ownership !== 'LMM' || state.nfo.locked))
    return isProtectedUser ? nfoPolicy : 'auto'
  }, [nfoPolicy, state?.nfo.hasNfo, state?.nfo.locked, state?.nfo.ownership, writeNfo])

  useEffect(() => {
    if (!open || tab !== 'xml' || !movieId || !draft || !baseline) return
    let active = true
    setXmlLoading(true)
    const cmd = buildSaveCommand(draft, locks, writeNfo, effectivePolicy)
    const baseCmd = buildSaveCommand(baseline, new Set(state?.lockedFields ?? []), writeNfo, effectivePolicy)
    Promise.all([
      bridge.previewMovieMetadataNfo(movieId, cmd),
      bridge.previewMovieMetadataNfo(movieId, baseCmd),
    ])
      .then(([current, prev]) => {
        if (!active) return
        setXmlPreview({ xml: current.xml, baseXml: prev.xml, targetPath: current.targetPath })
      })
      .catch((reason: Error) => {
        if (active) setError(reason.message)
      })
      .finally(() => {
        if (active) setXmlLoading(false)
      })
    return () => { active = false }
  }, [baseline, draft, effectivePolicy, locks, movieId, open, state?.lockedFields, tab, writeNfo])

  const updateField = <K extends keyof EditorDraft>(key: K, value: EditorDraft[K], lockKey?: string) => {
    setDraft((prev) => (prev ? { ...prev, [key]: value } : prev))
    if (!lockKey) return
    setLocks((prev) => {
      const next = new Set(prev)
      if (isEmptyLockValue(value)) {
        if (!next.has(lockKey)) return prev
        next.delete(lockKey)
        return next
      }
      if (baseline && JSON.stringify(value) !== JSON.stringify(baseline[key])) {
        if (next.has(lockKey)) return prev
        next.add(lockKey)
        return next
      }
      return prev
    })
  }

  const toggleLock = (lockKey: string) => {
    setLocks((prev) => {
      const next = new Set(prev)
      if (next.has(lockKey)) next.delete(lockKey)
      else next.add(lockKey)
      return next
    })
  }

  const renderLockButton = (lockKey: string): ReactNode => {
    const locked = locks.has(lockKey)
    return (
      <Tooltip title={locked ? '已受保护（自动同步不覆盖），点此解锁' : '未锁定（点此加锁保护）'}>
        <IconButton
          size="small"
          aria-label={`锁定 ${lockKey}`}
          onClick={() => toggleLock(lockKey)}
          sx={{
            p: 0.35,
            borderRadius: 1,
            color: locked ? 'primary.main' : 'text.disabled',
            bgcolor: locked ? alpha(theme.palette.primary.main, 0.12) : 'transparent',
            '&:hover': { color: locked ? 'primary.main' : 'text.secondary', bgcolor: 'action.hover' },
          }}
        >
          {locked ? <LockRoundedIcon sx={{ fontSize: 14 }} /> : <LockOpenRoundedIcon sx={{ fontSize: 14 }} />}
        </IconButton>
      </Tooltip>
    )
  }

  const handleLoadNfo = async () => {
    if (!movieId || !draft) return
    setBusyAction('nfo')
    setError('')
    try {
      const imported = await bridge.readMovieMetadataFromNfo(movieId)
      const next: EditorDraft = {
        ...draft,
        code: imported.code || draft.code,
        title: imported.title || draft.title,
        originalTitle: imported.originalTitle || draft.originalTitle,
        releaseDate: imported.releaseDate || draft.releaseDate,
        runtimeMinutes: imported.runtimeMinutes > 0 ? imported.runtimeMinutes : draft.runtimeMinutes,
        providerRating: imported.providerRating > 0 ? imported.providerRating : draft.providerRating,
        studio: imported.studio || draft.studio,
        director: imported.director || draft.director,
        series: imported.series || draft.series,
        publisher: imported.publisher || draft.publisher,
        description: imported.description || draft.description,
        actors: imported.actors.length > 0 ? imported.actors : draft.actors,
        genres: imported.genres.length > 0 ? imported.genres : draft.genres,
        tags: imported.tags.length > 0 ? imported.tags : draft.tags,
      }
      setDraft(next)
      if (next.originalTitle) setOrigTitleOpen(true)
      setStatusMessage('已读取本地 NFO 到草稿（未保存）')
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusyAction(null)
    }
  }

  const handleParseFilename = async () => {
    if (!movieId || !draft) return
    setBusyAction('parse')
    setError('')
    try {
      const parsed = await bridge.parseMovieMetadataFromFilename(movieId)
      const nextLocks = new Set(locks)
      if (parsed.code) nextLocks.add('Code')
      if (parsed.releaseDate) nextLocks.add('ReleaseDate')
      if (parsed.genres.length > 0) nextLocks.add('Genres')
      setDraft({
        ...draft,
        code: parsed.code || draft.code,
        releaseDate: parsed.releaseDate || draft.releaseDate,
        title: draft.title.trim() ? draft.title : parsed.title,
        genres: mergeUniqueStrings(draft.genres, parsed.genres),
        tags: mergeUniqueStrings(draft.tags, parsed.tags),
      })
      setLocks(nextLocks)
      setStatusMessage('已从文件名填充番号/日期/标签')
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusyAction(null)
    }
  }

  const handleProbeDuration = async () => {
    if (!movieId || !draft) return
    setBusyAction('probe')
    setError('')
    try {
      const res = await bridge.probeMovieMediaFiles(movieId)
      const maxSeconds = res.files.reduce((acc, f) => Math.max(acc, f.durationSeconds || 0), 0)
      if (maxSeconds > 0) {
        const mins = Math.max(1, Math.round(maxSeconds / 60))
        updateField('runtimeMinutes', mins, 'DurationSeconds')
        setStatusMessage(`探测时长：${mins} 分钟`)
      } else {
        setStatusMessage('未从媒体文件读取到有效时长')
      }
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusyAction(null)
    }
  }

  const handleUploadFiles = async (type: 'Poster' | 'Fanart' | 'Preview' | 'Screenshot' | 'GIF', files: FileList | File[]) => {
    if (!movieId) return
    const imageFiles = Array.from(files).filter((f) => type === 'GIF'
      ? f.type === 'image/gif' || f.type === 'image/webp' || /\.(gif|webp)$/i.test(f.name)
      : f.type.startsWith('image/') || /\.(jpg|jpeg|png|webp|gif)$/i.test(f.name))
    if (imageFiles.length === 0) return
    setBusyAction(`upload-${type}`)
    setError('')
    try {
      const queue = type === 'Poster' || type === 'Fanart' ? imageFiles.slice(0, 1) : imageFiles
      let lastMsg = '图片已上传'
      for (const file of queue) {
        const result = await bridge.uploadMovieImage(movieId, type, file, file.name, true)
        lastMsg = result.message
      }
      await refreshImages(movieId, true, lastMsg)
      setStatusMessage(lastMsg)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusyAction(null)
    }
  }

  const handleDeleteAsset = async (asset: ImageAsset) => {
    if (!movieId || asset.id <= 0) return
    setError('')
    try {
      const preview = await bridge.previewDeleteImage(asset.id)
      const confirmed = await appConfirm({
        title: '确认移除图片',
        message: preview.warnings.join('\n') || `确认删除 ${preview.fileName}？`,
        confirmText: '确认删除',
        tone: 'error',
      })
      if (!confirmed) return
      setBusyAction(`del-${asset.id}`)
      const result = await bridge.deleteImage(asset.id, preview.confirmationToken)
      await refreshImages(movieId, true, result.message)
      setStatusMessage(result.message)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusyAction(null)
    }
  }

  const handleSetScreenshotDisplay = async (asset: ImageAsset, target: 'wall' | 'detail') => {
    if (!movieId) return
    setBusyAction(`display-${asset.id}`)
    setError('')
    try {
      const result = await bridge.setScreenshotAsDisplay(movieId, asset.id, true, target)
      await refreshImages(movieId, true, result.message)
      setStatusMessage(result.message)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusyAction(null)
    }
  }

  const handleSave = async (goNext: boolean) => {
    if (!movieId || !draft) return
    const nextActors = appendPendingItem(draft.actors, actorsInput)
    const nextGenres = appendPendingItem(draft.genres, genresInput)
    const nextTags = appendPendingItem(draft.tags, tagsInput)
    const effectiveDraft: EditorDraft = {
      ...draft,
      actors: nextActors,
      genres: nextGenres,
      tags: nextTags,
    }
    const effectiveLocks = new Set(locks)
    if (nextActors.length === 0) effectiveLocks.delete('Actors')
    else if (baseline && JSON.stringify(nextActors) !== JSON.stringify(baseline.actors)) effectiveLocks.add('Actors')
    if (nextGenres.length === 0) effectiveLocks.delete('Genres')
    else if (baseline && JSON.stringify(nextGenres) !== JSON.stringify(baseline.genres)) effectiveLocks.add('Genres')
    if (!effectiveDraft.title.trim() && !effectiveDraft.code.trim()) {
      setError('请至少填写影片标题或番号。')
      return
    }
    if (actorsInput) setActorsInput('')
    if (genresInput) setGenresInput('')
    if (tagsInput) setTagsInput('')
    if (nextActors !== draft.actors || nextGenres !== draft.genres || nextTags !== draft.tags) {
      setDraft(effectiveDraft)
      setLocks(effectiveLocks)
    }
    setSaving(true)
    setError('')
    try {
      const command = buildSaveCommand(effectiveDraft, effectiveLocks, writeNfo, effectivePolicy)
      const result = await bridge.saveMovieMetadataEditor(movieId, command)
      window.dispatchEvent(new CustomEvent('lmm:user-state-updated', { detail: { movieId, rating: effectiveDraft.userRating } }))
      setBaseline(effectiveDraft)
      setLocks(new Set(result.lockedFields))
      await onSaved(movieId, result.message, goNext)
    } catch (reason) {
      setError((reason as Error).message || '保存失败。')
    } finally {
      setSaving(false)
    }
  }

  const handleCopyXml = async () => {
    if (!xmlPreview.xml) return
    if (await copyTextToClipboard(xmlPreview.xml)) {
      setStatusMessage('已复制 XML')
    } else {
      setError('复制失败，请手动复制。')
    }
  }

  const posterAsset = useMemo(() => (
    imageAssets.find((a) => (a.type === 'GeneratedCard' || a.type === 'Poster') && a.primary)
    ?? imageAssets.find((a) => a.type === 'GeneratedCard' || a.type === 'Poster')
    ?? imageAssets.find((a) => a.type === 'Thumbnail')
  ), [imageAssets])

  const fanartAsset = useMemo(() => (
    imageAssets.find((a) => a.type === 'Fanart' && a.primary)
    ?? imageAssets.find((a) => a.type === 'Fanart' || a.type === 'BigPic')
  ), [imageAssets])

  const stills = useMemo(() => imageAssets.filter((a) => a.type === 'Preview' && a.url), [imageAssets])
  const screenshots = useMemo(() => imageAssets.filter((a) => a.type === 'Screenshot' && a.url), [imageAssets])
  const gifs = useMemo(() => imageAssets.filter((a) => a.type === 'GIF' && a.url), [imageAssets])

  const baseXmlLines = useMemo(() => new Set(xmlPreview.baseXml.split('\n')), [xmlPreview.baseXml])

  const dropHandlers = (type: 'Poster' | 'Fanart' | 'Preview' | 'Screenshot' | 'GIF') => ({
    onDragOver: (e: DragEvent) => { e.preventDefault(); setDragTarget(type) },
    onDragLeave: () => setDragTarget((prev) => (prev === type ? null : prev)),
    onDrop: (e: DragEvent) => {
      e.preventDefault()
      setDragTarget(null)
      if (e.dataTransfer.files?.length) void handleUploadFiles(type, e.dataTransfer.files)
    },
  })

  const renderSingleImageSlot = (
    title: string,
    type: 'Poster' | 'Fanart',
    asset: ImageAsset | undefined,
    width: number,
    inputRef: React.RefObject<HTMLInputElement | null>,
  ) => (
    <Box sx={{ flexShrink: 0 }}>
      <Stack direction="row" sx={{ height: 32, mb: 0.75, alignItems: 'center', justifyContent: 'space-between' }}>
        <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, lineHeight: 1.2 }}>{title}</Typography>
        {asset && asset.id > 0 && (
          <Button size="small" color="inherit" onClick={() => void handleDeleteAsset(asset)} disabled={Boolean(busyAction)} sx={{ minWidth: 0, minHeight: 24, px: 0.5, py: 0, fontSize: '0.72rem', color: 'text.secondary', '&:hover': { color: 'error.main' } }}>
            移除
          </Button>
        )}
      </Stack>
      <Box
        {...dropHandlers(type)}
        onClick={() => {
          if (asset?.url) setLightbox({ url: asset.url, caption: `${title} · ${asset.type}` })
          else inputRef.current?.click()
        }}
        sx={{
          position: 'relative',
          width,
          height: 140,
          borderRadius: 2,
          border: '1px',
          borderStyle: asset ? 'solid' : 'dashed',
          borderColor: dragTarget === type ? 'primary.main' : 'divider',
          bgcolor: 'background.default',
          overflow: 'hidden',
          cursor: 'pointer',
          boxShadow: dragTarget === type ? `0 0 0 3px ${alpha(theme.palette.primary.main, 0.2)}` : 'none',
          '&:hover .slot-overlay': { opacity: 1 },
        }}
      >
        {asset?.url ? (
          <>
            <SmartImage src={asset.thumbnailUrl || asset.url} alt={title} fit="cover" eager />
            <Box
              className="slot-overlay"
              sx={{
                position: 'absolute',
                inset: 0,
                opacity: 0,
                transition: 'opacity .16s ease',
                background: 'linear-gradient(180deg, rgba(8,12,20,.65) 0%, rgba(8,12,20,0) 45%, rgba(8,12,20,.72) 100%)',
                p: 0.75,
                display: 'flex',
                flexDirection: 'column',
                justifyContent: 'space-between',
              }}
            >
              <Box sx={{ display: 'flex', justifyContent: 'flex-end' }}>
                <Button
                  size="small"
                  variant="contained"
                  onClick={(e) => { e.stopPropagation(); inputRef.current?.click() }}
                  sx={{ minWidth: 0, minHeight: 24, px: 1, py: 0.25, fontSize: '0.72rem' }}
                >
                  替换
                </Button>
              </Box>
              {asset.width > 0 && (
                <Typography variant="caption" sx={{ color: '#fff', fontFamily: 'monospace', fontSize: '0.7rem' }}>
                  {asset.width}×{asset.height}
                </Typography>
              )}
            </Box>
          </>
        ) : (
          <Stack sx={{ height: '100%', alignItems: 'center', justifyContent: 'center', gap: 0.5, color: 'text.secondary', px: 1, textAlign: 'center' }}>
            <UploadRoundedIcon fontSize="small" />
            <Typography variant="caption">上传{title}</Typography>
          </Stack>
        )}
      </Box>
    </Box>
  )

  const nfoBadge = state?.nfo.hasNfo
    ? state.nfo.ownership === 'LMM' && !state.nfo.locked
      ? { label: 'LMM NFO', color: 'success' as const }
      : { label: '用户 NFO', color: 'warning' as const }
    : { label: '无 NFO', color: 'default' as const }

  const galleryAssets = galleryTab === 'stills' ? stills : galleryTab === 'screenshots' ? screenshots : gifs
  const galleryAssetType: 'Preview' | 'Screenshot' | 'GIF' = galleryTab === 'stills' ? 'Preview' : galleryTab === 'screenshots' ? 'Screenshot' : 'GIF'
  const galleryUploadRef = galleryTab === 'stills' ? stillsInputRef : galleryTab === 'screenshots' ? screenshotsInputRef : gifInputRef

  return (
    <>
      <Dialog
        open={open}
        onClose={() => !saving && onClose()}
        fullWidth
        maxWidth="md"
        scroll="paper"
      >
        <DialogTitle sx={{ pb: 1.25, borderBottom: 1, borderColor: 'divider' }}>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.25} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
            <Stack spacing={0.25} sx={{ minWidth: 0 }}>
              <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                <Typography variant="h6" sx={{ fontWeight: 850 }}>编辑元数据 / NFO</Typography>
                {state && (
                  <Chip size="small" variant="outlined" label={LIBRARY_LABELS[state.libraryType] ?? state.libraryType} sx={{ height: 22 }} />
                )}
              </Stack>
              {state?.primaryFileName && (
                <Typography variant="caption" color="text.secondary" noWrap sx={{ fontFamily: 'monospace', maxWidth: 460 }}>
                  {state.primaryFileName}
                </Typography>
              )}
            </Stack>

            <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexShrink: 0 }}>
              <Tabs
                value={tab}
                onChange={(_, v) => setTab(v)}
                sx={{
                  minHeight: 34,
                  bgcolor: 'action.hover',
                  borderRadius: 1.5,
                  p: 0.35,
                  '& .MuiTab-root': { minHeight: 28, py: 0.35, px: 1.5, minWidth: 0, fontSize: '0.8rem', borderRadius: 1.25, textTransform: 'none' },
                  '& .MuiTabs-indicator': { display: 'none' },
                  '& .Mui-selected': { bgcolor: 'background.paper', fontWeight: 750, boxShadow: 1 },
                }}
              >
                <Tab value="form" label="表单" />
                <Tab value="xml" label={changedCount > 0 ? `XML (${changedCount})` : 'XML'} />
              </Tabs>
              <IconButton size="small" aria-label="关闭" onClick={onClose} disabled={saving}>
                <CloseRoundedIcon fontSize="small" />
              </IconButton>
            </Stack>
          </Stack>
        </DialogTitle>

        {state && (
          <Box sx={{ px: 3, py: 1, borderBottom: 1, borderColor: 'divider', bgcolor: subtleSurface }}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
              <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap', minWidth: 0 }}>
                <Chip size="small" color={nfoBadge.color} variant={nfoBadge.color === 'default' ? 'outlined' : 'filled'} label={nfoBadge.label} sx={{ height: 22, fontWeight: 700 }} />
                <Tooltip title={state.nfo.path || state.nfo.targetPath || ''}>
                  <Typography variant="caption" color="text.secondary" noWrap sx={{ fontFamily: 'monospace', maxWidth: 260 }}>
                    {state.nfo.path || state.nfo.targetPath || '无磁盘路径'}
                  </Typography>
                </Tooltip>
                <Typography variant="caption" color="text.secondary">| 锁 {locks.size} 项</Typography>
                {locks.size > 0 && (
                  <Button size="small" variant="text" onClick={() => setLocks(new Set())} sx={{ minWidth: 0, minHeight: 22, px: 0.75, py: 0, fontSize: '0.75rem' }}>
                    解锁
                  </Button>
                )}
              </Stack>

              <Stack direction="row" spacing={0.75} sx={{ flexShrink: 0, flexWrap: 'wrap' }}>
                {state.nfo.hasNfo && (
                  <Button size="small" variant="outlined" startIcon={<DescriptionOutlinedIcon />} disabled={Boolean(busyAction)} onClick={() => void handleLoadNfo()} sx={{ minHeight: 28, px: 1.25 }}>
                    读 NFO
                  </Button>
                )}
                {state.primaryFileName && (
                  <Button size="small" variant="outlined" startIcon={<AutoFixHighRoundedIcon />} disabled={Boolean(busyAction)} onClick={() => void handleParseFilename()} sx={{ minHeight: 28, px: 1.25 }}>
                    解析文件名
                  </Button>
                )}
                {state.primaryFileName && (
                  <Button size="small" variant="outlined" startIcon={<TimerOutlinedIcon />} disabled={Boolean(busyAction)} onClick={() => void handleProbeDuration()} sx={{ minHeight: 28, px: 1.25 }}>
                    测时长
                  </Button>
                )}
              </Stack>
            </Stack>
          </Box>
        )}

        <DialogContent sx={{ p: 2.5 }}>
          {error && <Alert severity="error" onClose={() => setError('')} sx={{ mb: 1.5 }}>{error}</Alert>}
          {statusMessage && !error && <Alert severity="info" onClose={() => setStatusMessage('')} sx={{ mb: 1.5 }}>{statusMessage}</Alert>}

          {loading || !draft || !state ? (
            <Box sx={{ minHeight: 280, display: 'grid', placeItems: 'center' }}><CircularProgress /></Box>
          ) : tab === 'form' ? (
            <Stack spacing={1.75}>
              {/* 第 1 行：番号 + 标题 */}
              <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '180px minmax(0,1fr)' }, gap: 1.5 }}>
                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>番号</Typography>
                    {renderLockButton('Code')}
                  </Stack>
                  <TextField
                    size="small"
                    fullWidth
                    placeholder="可选"
                    value={draft.code}
                    onChange={(e) => updateField('code', e.target.value, 'Code')}
                    slotProps={{ htmlInput: { style: { fontFamily: 'monospace', fontWeight: 600 } } }}
                  />
                </Box>
                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
                      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>标题 *</Typography>
                      <Button size="small" variant="text" onClick={() => setOrigTitleOpen((v) => !v)} sx={{ minWidth: 0, minHeight: 20, px: 0.5, py: 0, fontSize: '0.72rem' }}>
                        {origTitleOpen ? '收起原名' : '+ 原名'}
                      </Button>
                    </Stack>
                    {renderLockButton('Title')}
                  </Stack>
                  <TextField
                    size="small"
                    fullWidth
                    placeholder="影片标题"
                    value={draft.title}
                    onChange={(e) => updateField('title', e.target.value, 'Title')}
                  />
                </Box>
              </Box>

              {origTitleOpen && (
                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>原始标题</Typography>
                    {renderLockButton('OriginalTitle')}
                  </Stack>
                  <TextField
                    size="small"
                    fullWidth
                    placeholder="外语原名"
                    value={draft.originalTitle}
                    onChange={(e) => updateField('originalTitle', e.target.value, 'OriginalTitle')}
                  />
                </Box>
              )}

              {/* 第 2 行：发行日期 + 时长 + 来源评分 + 个人评分 */}
              <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 110px 1.25fr 1fr' }, gap: 1.5, alignItems: 'end' }}>
                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>发行日期</Typography>
                    {renderLockButton('ReleaseDate')}
                  </Stack>
                  <TextField
                    size="small"
                    fullWidth
                    type="date"
                    value={draft.releaseDate}
                    onChange={(e) => updateField('releaseDate', e.target.value, 'ReleaseDate')}
                  />
                </Box>

                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>时长</Typography>
                    {renderLockButton('DurationSeconds')}
                  </Stack>
                  <TextField
                    size="small"
                    fullWidth
                    type="number"
                    placeholder="分钟"
                    value={draft.runtimeMinutes || ''}
                    onChange={(e) => updateField('runtimeMinutes', Math.max(0, parseInt(e.target.value || '0', 10) || 0), 'DurationSeconds')}
                  />
                </Box>

                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>来源评分</Typography>
                    {renderLockButton('ProviderRating')}
                  </Stack>
                  <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center', height: 40, px: 1.5, borderRadius: '10px', border: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>
                    <Slider
                      size="small"
                      min={0}
                      max={10}
                      step={0.1}
                      value={draft.providerRating}
                      onChange={(_, val) => updateField('providerRating', typeof val === 'number' ? val : val[0], 'ProviderRating')}
                    />
                    <Typography variant="caption" sx={{ fontFamily: 'monospace', fontWeight: 700, minWidth: 28, textAlign: 'right' }}>
                      {draft.providerRating > 0 ? draft.providerRating.toFixed(1) : '-'}
                    </Typography>
                  </Stack>
                </Box>

                <Box>
                  <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', mb: 0.35 }}>收藏评分</Typography>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', height: 40, px: 1.25, borderRadius: '10px', border: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>
                    <Rating
                      size="small"
                      value={draft.userRating}
                      onChange={(_, value) => {
                        const next = value ?? 0
                        setDraft((prev) => (prev ? { ...prev, userRating: next, clearUserRating: next === 0 } : prev))
                      }}
                    />
                    <Typography variant="caption" color="text.secondary">
                      {draft.userRating > 0 ? `${draft.userRating}星` : '-'}
                    </Typography>
                  </Stack>
                </Box>
              </Box>

              {/* 第 3 行：制作商 + 导演 + 系列 + 发行商 */}
              <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0,1fr))', md: 'repeat(4, minmax(0,1fr))' }, gap: 1.5 }}>
                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>制作商</Typography>
                    {renderLockButton('Studio')}
                  </Stack>
                  <Autocomplete
                    freeSolo
                    size="small"
                    noOptionsText="无匹配项"
                    options={suggestions.studios}
                    value={draft.studio}
                    inputValue={draft.studio}
                    onInputChange={(_, val) => updateField('studio', val, 'Studio')}
                    renderInput={(params) => <TextField {...params} placeholder="搜索或输入" />}
                  />
                </Box>

                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>导演</Typography>
                    {renderLockButton('Director')}
                  </Stack>
                  <Autocomplete
                    freeSolo
                    size="small"
                    noOptionsText="无匹配项"
                    options={suggestions.directors}
                    value={draft.director}
                    inputValue={draft.director}
                    onInputChange={(_, val) => updateField('director', val, 'Director')}
                    renderInput={(params) => <TextField {...params} placeholder="搜索或输入" />}
                  />
                </Box>

                <Box>
                  <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                    <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>系列</Typography>
                    {renderLockButton('Series')}
                  </Stack>
                  <Autocomplete
                    freeSolo
                    size="small"
                    noOptionsText="无匹配项"
                    options={suggestions.series}
                    value={draft.series}
                    inputValue={draft.series}
                    onInputChange={(_, val) => updateField('series', val, 'Series')}
                    renderInput={(params) => <TextField {...params} placeholder="搜索或输入" />}
                  />
                </Box>

                <Box>
                  <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', mb: 0.65 }}>发行商</Typography>
                  <TextField
                    size="small"
                    fullWidth
                    placeholder="可选"
                    value={draft.publisher}
                    onChange={(e) => updateField('publisher', e.target.value)}
                  />
                </Box>
              </Box>

              {/* 第 4 行：演员 */}
              <Box>
                <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                  <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>演员</Typography>
                  {renderLockButton('Actors')}
                </Stack>
                <Autocomplete
                  multiple
                  freeSolo
                  clearOnBlur={false}
                  limitTags={12}
                  size="small"
                  noOptionsText="无匹配项，按回车或失焦后自动添加"
                  options={suggestions.actors}
                  value={draft.actors}
                  inputValue={actorsInput}
                  onInputChange={(_, val, reason) => {
                    if (reason !== 'reset' || val === '') setActorsInput(val)
                  }}
                  onChange={(_, values) => {
                    updateField('actors', normalizeUniqueStrings(values.map((v) => String(v))), 'Actors')
                    setActorsInput('')
                  }}
                  onBlur={() => {
                    if (actorsInput.trim()) {
                      updateField('actors', appendPendingItem(draft.actors, actorsInput), 'Actors')
                      setActorsInput('')
                    }
                  }}
                  slotProps={{
                    chip: {
                      size: 'small',
                      sx: {
                        maxWidth: 220,
                        '& .MuiChip-label': {
                          overflow: 'hidden',
                          textOverflow: 'ellipsis',
                          whiteSpace: 'nowrap',
                        },
                      },
                    },
                  }}
                  renderInput={(params) => <TextField {...params} placeholder="搜索或回车" />}
                />
              </Box>

              {/* 第 5 行：快捷特征 + 影片标签 + 我的标签 */}
              <Box sx={{ p: 1.5, borderRadius: 2, border: 1, borderColor: 'divider', bgcolor: subtleSurface }}>
                <Stack spacing={1.25}>
                  <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                    <Stack direction="row" spacing={0.75} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>快捷</Typography>
                      {QUICK_FEATURE_PILLS.map((pill) => {
                        const active = draft.genres.some((g) => g.toLowerCase() === pill.toLowerCase())
                        return (
                          <Chip
                            key={pill}
                            size="small"
                            clickable
                            color={active ? 'primary' : 'default'}
                            variant={active ? 'filled' : 'outlined'}
                            label={pill}
                            onClick={() => {
                              const next = active
                                ? draft.genres.filter((g) => g.toLowerCase() !== pill.toLowerCase())
                                : [...draft.genres, pill]
                              updateField('genres', next, 'Genres')
                            }}
                          />
                        )
                      })}
                    </Stack>
                    {renderLockButton('Genres')}
                  </Stack>

                  <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2, minmax(0,1fr))' }, gap: 1.5 }}>
                    <Box>
                      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', mb: 0.35 }}>影片标签</Typography>
                      <Autocomplete
                        multiple
                        freeSolo
                        clearOnBlur={false}
                        limitTags={12}
                        size="small"
                        noOptionsText="无匹配项，按回车或失焦后自动添加"
                        options={suggestions.genres}
                        value={draft.genres}
                        inputValue={genresInput}
                        onInputChange={(_, val, reason) => {
                          if (reason !== 'reset' || val === '') setGenresInput(val)
                        }}
                        onChange={(_, values) => {
                          updateField('genres', normalizeUniqueStrings(values.map((v) => String(v))), 'Genres')
                          setGenresInput('')
                        }}
                        onBlur={() => {
                          if (genresInput.trim()) {
                            updateField('genres', appendPendingItem(draft.genres, genresInput), 'Genres')
                            setGenresInput('')
                          }
                        }}
                        slotProps={{
                          chip: {
                            size: 'small',
                            sx: {
                              maxWidth: 220,
                              '& .MuiChip-label': {
                                overflow: 'hidden',
                                textOverflow: 'ellipsis',
                                whiteSpace: 'nowrap',
                              },
                            },
                          },
                        }}
                        renderInput={(params) => <TextField {...params} placeholder="搜索或回车" />}
                      />
                    </Box>

                    <Box>
                      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', mb: 0.35 }}>我的标签</Typography>
                      <Autocomplete
                        multiple
                        freeSolo
                        clearOnBlur={false}
                        limitTags={12}
                        size="small"
                        noOptionsText="无匹配项，按回车或失焦后自动添加"
                        options={suggestions.tags}
                        value={draft.tags}
                        inputValue={tagsInput}
                        onInputChange={(_, val, reason) => {
                          if (reason !== 'reset' || val === '') setTagsInput(val)
                        }}
                        onChange={(_, values) => {
                          updateField('tags', normalizeUniqueStrings(values.map((v) => String(v))))
                          setTagsInput('')
                        }}
                        onBlur={() => {
                          if (tagsInput.trim()) {
                            updateField('tags', appendPendingItem(draft.tags, tagsInput))
                            setTagsInput('')
                          }
                        }}
                        slotProps={{
                          chip: {
                            size: 'small',
                            sx: {
                              maxWidth: 220,
                              '& .MuiChip-label': {
                                overflow: 'hidden',
                                textOverflow: 'ellipsis',
                                whiteSpace: 'nowrap',
                              },
                            },
                          },
                        }}
                        renderInput={(params) => <TextField {...params} placeholder="搜索或回车" />}
                      />
                    </Box>
                  </Box>
                </Stack>
              </Box>

              {/* 第 6 行：简介 */}
              <Box>
                <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                  <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>简介</Typography>
                  <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
                    <Typography variant="caption" color="text.secondary">{draft.description.length} 字</Typography>
                    {renderLockButton('Description')}
                  </Stack>
                </Stack>
                <TextField
                  multiline
                  minRows={2}
                  maxRows={5}
                  size="small"
                  fullWidth
                  placeholder="简介或备注"
                  value={draft.description}
                  onChange={(e) => updateField('description', e.target.value, 'Description')}
                />
              </Box>

              {/* 第 7 行：封面、详情图、剧照、截图 */}
              <Box sx={{ p: 1.5, borderRadius: 2, border: 1, borderColor: 'divider', bgcolor: subtleSurface }}>
                <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: 'flex-start' }}>
                  <Stack direction="row" spacing={1.5} sx={{ flexShrink: 0 }}>
                    {renderSingleImageSlot('封面', 'Poster', posterAsset, 96, posterInputRef)}
                    {renderSingleImageSlot('详情图', 'Fanart', fanartAsset, 210, fanartInputRef)}
                  </Stack>

                  <Box sx={{ flex: 1, minWidth: 0, width: '100%' }}>
                    <Stack direction="row" spacing={1} sx={{ minHeight: 32, mb: 0.75, alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                      <Stack direction="row" spacing={0.5} sx={{ p: 0.35, borderRadius: 1.5, bgcolor: 'background.paper', border: 1, borderColor: 'divider' }}>
                        <Button
                          size="small"
                          variant={galleryTab === 'stills' ? 'contained' : 'text'}
                          color={galleryTab === 'stills' ? 'primary' : 'inherit'}
                          onClick={() => setGalleryTab('stills')}
                          sx={{ minHeight: 24, px: 1.25, py: 0, fontSize: '0.75rem' }}
                        >
                          剧照 ({stills.length})
                        </Button>
                        <Button
                          size="small"
                          variant={galleryTab === 'screenshots' ? 'contained' : 'text'}
                          color={galleryTab === 'screenshots' ? 'primary' : 'inherit'}
                          onClick={() => setGalleryTab('screenshots')}
                          sx={{ minHeight: 24, px: 1.25, py: 0, fontSize: '0.75rem' }}
                        >
                          截图 ({screenshots.length})
                        </Button>
                        <Button
                          size="small"
                          variant={galleryTab === 'gifs' ? 'contained' : 'text'}
                          color={galleryTab === 'gifs' ? 'primary' : 'inherit'}
                          onClick={() => setGalleryTab('gifs')}
                          sx={{ minHeight: 24, px: 1.25, py: 0, fontSize: '0.75rem' }}
                        >
                          GIF ({gifs.length})
                        </Button>
                      </Stack>

                      <Stack direction="row" spacing={0.75}>
                        <Button
                          size="small"
                          variant="outlined"
                          startIcon={<AddRoundedIcon sx={{ fontSize: 15 }} />}
                          disabled={Boolean(busyAction)}
                          onClick={() => galleryUploadRef.current?.click()}
                          sx={{ minHeight: 28, px: 1.1, fontSize: '0.75rem' }}
                        >
                          上传
                        </Button>
                      </Stack>
                    </Stack>

                    <Box
                      {...dropHandlers(galleryAssetType)}
                      sx={{
                        display: 'flex',
                        alignItems: 'stretch',
                        gap: 1,
                        height: 140,
                        overflowX: 'auto',
                        pb: 0.75,
                        borderRadius: 1.5,
                        scrollbarWidth: 'thin',
                        '&::-webkit-scrollbar': { height: 6 },
                        '&::-webkit-scrollbar-thumb': { bgcolor: alpha(theme.palette.text.primary, 0.28), borderRadius: 999 },
                        outline: dragTarget === galleryAssetType
                          ? `2px solid ${theme.palette.primary.main}`
                          : 'none',
                      }}
                    >
                      {galleryAssets.map((asset) => {
                        const pinnedUserShot = galleryTab === 'screenshots' && (asset.locked || asset.ownership === 'User')
                        return (
                        <Box
                          key={asset.id}
                          onClick={() => asset.url && setLightbox({ url: asset.url, caption: `${galleryTab === 'stills' ? '剧照' : galleryTab === 'screenshots' ? '截图' : 'GIF'} #${asset.id}` })}
                          sx={{
                            position: 'relative',
                            flexShrink: 0,
                            width: 172,
                            height: '100%',
                            borderRadius: 1.5,
                            border: 1,
                            borderColor: pinnedUserShot ? 'warning.main' : 'divider',
                            bgcolor: 'background.default',
                            overflow: 'hidden',
                            cursor: 'pointer',
                            '&:hover .gal-overlay': { opacity: 1 },
                          }}
                        >
                          <SmartImage src={asset.thumbnailUrl || asset.url!} alt={asset.type} fit="cover" />
                          {pinnedUserShot && (
                            <Box
                              sx={{
                                position: 'absolute',
                                top: 5,
                                left: 5,
                                zIndex: 2,
                                px: 0.65,
                                py: 0.15,
                                borderRadius: 1,
                                bgcolor: 'rgba(217, 119, 6, 0.9)',
                                color: '#fff',
                                fontSize: '0.64rem',
                                fontWeight: 750,
                                lineHeight: 1.3,
                                pointerEvents: 'none',
                              }}
                            >
                              置顶锁定
                            </Box>
                          )}
                          <Box
                            className="gal-overlay"
                            sx={{
                              position: 'absolute',
                              inset: 0,
                              opacity: 0,
                              transition: 'opacity .16s ease',
                              background: 'linear-gradient(180deg, rgba(8,12,20,.65) 0%, rgba(8,12,20,0) 45%, rgba(8,12,20,.78) 100%)',
                              p: 0.5,
                              display: 'flex',
                              flexDirection: 'column',
                              justifyContent: 'space-between',
                            }}
                          >
                            <Box sx={{ display: 'flex', justifyContent: 'flex-end' }}>
                              <IconButton
                                size="small"
                                aria-label="删除图片"
                                onClick={(e) => { e.stopPropagation(); void handleDeleteAsset(asset) }}
                                sx={{ width: 22, height: 22, bgcolor: 'rgba(0,0,0,.65)', color: '#fff', '&:hover': { bgcolor: 'error.main' } }}
                              >
                                <DeleteOutlineRoundedIcon sx={{ fontSize: 14 }} />
                              </IconButton>
                            </Box>
                            {(galleryTab === 'screenshots' || galleryTab === 'stills') && asset.id > 0 && (
                              <Stack direction="row" spacing={0.5}>
                                <Button
                                  size="small"
                                  variant="contained"
                                  onClick={(e) => { e.stopPropagation(); void handleSetScreenshotDisplay(asset, 'wall') }}
                                  sx={{ minWidth: 0, minHeight: 22, px: 0.75, py: 0, fontSize: '0.68rem' }}
                                >
                                  设封面
                                </Button>
                                <Button
                                  size="small"
                                  variant="contained"
                                  onClick={(e) => { e.stopPropagation(); void handleSetScreenshotDisplay(asset, 'detail') }}
                                  sx={{ minWidth: 0, minHeight: 22, px: 0.75, py: 0, fontSize: '0.68rem' }}
                                >
                                  设详情图
                                </Button>
                              </Stack>
                            )}
                          </Box>
                        </Box>
                        )
                      })}

                      <Button
                        variant="outlined"
                        onClick={() => galleryUploadRef.current?.click()}
                        disabled={Boolean(busyAction)}
                        sx={{
                          flexShrink: 0,
                          width: 112,
                          height: '100%',
                          borderStyle: 'dashed',
                          borderColor: 'divider',
                          color: 'text.secondary',
                          flexDirection: 'column',
                          gap: 0.5,
                        }}
                      >
                        <AddRoundedIcon fontSize="small" />
                        <Typography variant="caption">添加{galleryTab === 'stills' ? '剧照' : galleryTab === 'screenshots' ? '截图' : 'GIF'}</Typography>
                      </Button>
                    </Box>
                  </Box>
                </Stack>

                <input ref={posterInputRef} type="file" accept="image/*" hidden onChange={(e) => { if (e.target.files) void handleUploadFiles('Poster', e.target.files); e.target.value = '' }} />
                <input ref={fanartInputRef} type="file" accept="image/*" hidden onChange={(e) => { if (e.target.files) void handleUploadFiles('Fanart', e.target.files); e.target.value = '' }} />
                <input ref={stillsInputRef} type="file" accept="image/*" multiple hidden onChange={(e) => { if (e.target.files) void handleUploadFiles('Preview', e.target.files); e.target.value = '' }} />
                <input ref={screenshotsInputRef} type="file" accept="image/*" multiple hidden onChange={(e) => { if (e.target.files) void handleUploadFiles('Screenshot', e.target.files); e.target.value = '' }} />
                <input ref={gifInputRef} type="file" accept="image/gif,image/webp,.gif,.webp" multiple hidden onChange={(e) => { if (e.target.files) void handleUploadFiles('GIF', e.target.files); e.target.value = '' }} />
              </Box>
            </Stack>
          ) : (
            <Stack spacing={1.5}>
              <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                <Typography variant="caption" color="text.secondary" noWrap sx={{ fontFamily: 'monospace', maxWidth: 520 }}>
                  {xmlPreview.targetPath || state.nfo.targetPath || '默认受控 NFO 路径'}
                </Typography>
                <Button size="small" variant="outlined" startIcon={<ContentCopyRoundedIcon />} onClick={() => void handleCopyXml()}>
                  复制
                </Button>
              </Stack>

              {xmlLoading ? (
                <Box sx={{ minHeight: 260, display: 'grid', placeItems: 'center' }}><CircularProgress size={28} /></Box>
              ) : (
                <Box
                  component="pre"
                  sx={{
                    m: 0,
                    p: 2,
                    borderRadius: 2,
                    border: 1,
                    borderColor: 'divider',
                    bgcolor: 'background.default',
                    overflowX: 'auto',
                    fontFamily: 'monospace',
                    fontSize: '0.8rem',
                    lineHeight: 1.65,
                  }}
                >
                  {xmlPreview.xml.split('\n').map((line, i) => {
                    const changed = Boolean(xmlPreview.baseXml) && !baseXmlLines.has(line)
                    return (
                      <Box
                        key={`${i}-${line}`}
                        component="span"
                        sx={{
                          display: 'block',
                          ...(changed ? {
                            bgcolor: alpha(theme.palette.primary.main, 0.14),
                            borderLeft: `3px solid ${theme.palette.primary.main}`,
                            pl: 1,
                            ml: -1.35,
                          } : {}),
                        }}
                      >
                        {line}
                      </Box>
                    )
                  })}
                </Box>
              )}
            </Stack>
          )}
        </DialogContent>

        {state && draft && (
          <Box sx={{ px: 3, py: 1.5, borderTop: 1, borderColor: 'divider', bgcolor: subtleSurface }}>
            <Stack spacing={1.25}>
              {state.nfo.hasNfo && (state.nfo.ownership !== 'LMM' || state.nfo.locked) && writeNfo && (
                <Stack
                  direction={{ xs: 'column', sm: 'row' }}
                  spacing={1}
                  sx={{
                    px: 1.5,
                    py: 0.75,
                    borderRadius: 1.5,
                    border: 1,
                    borderColor: alpha(theme.palette.warning.main, 0.5),
                    bgcolor: alpha(theme.palette.warning.main, 0.08),
                    alignItems: { sm: 'center' },
                    justifyContent: 'space-between',
                  }}
                >
                  <Typography variant="caption" color="warning.main" sx={{ fontWeight: 700 }}>
                    用户 NFO 受保护：
                  </Typography>
                  <RadioGroup
                    row
                    value={nfoPolicy}
                    onChange={(e) => setNfoPolicy(e.target.value as 'separate' | 'overwrite' | 'none')}
                  >
                    <FormControlLabel value="separate" control={<Radio size="small" />} label={<Typography variant="caption">另存 .lmm.nfo</Typography>} />
                    <FormControlLabel value="overwrite" control={<Radio size="small" />} label={<Typography variant="caption">覆盖原文件</Typography>} />
                    <FormControlLabel value="none" control={<Radio size="small" />} label={<Typography variant="caption">仅存库</Typography>} />
                  </RadioGroup>
                </Stack>
              )}

              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
                <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
                  <FormControlLabel
                    control={<Checkbox size="small" checked={writeNfo} onChange={(_, c) => setWriteNfo(c)} />}
                    label={<Typography variant="body2" sx={{ fontWeight: 600 }}>写入 .nfo</Typography>}
                    sx={{ mr: 0 }}
                  />
                  {changedCount > 0 && (
                    <Typography variant="caption" color="text.secondary">改动 {changedCount} 项</Typography>
                  )}
                </Stack>

                <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end' }}>
                  <Button
                    variant="outlined"
                    color="inherit"
                    disabled={saving || changedCount === 0}
                    onClick={() => {
                      if (baseline && state) {
                        setDraft(baseline)
                        setLocks(new Set(state.lockedFields))
                        setStatusMessage('已重置修改')
                      }
                    }}
                  >
                    重置
                  </Button>
                  <Button variant="outlined" disabled={saving || loading} onClick={() => void handleSave(false)}>
                    保存
                  </Button>
                  {typeof nextMovieId === 'number' && nextMovieId > 0 && (
                    <Button
                      variant="contained"
                      disabled={saving || loading}
                      endIcon={<NavigateNextRoundedIcon />}
                      onClick={() => void handleSave(true)}
                    >
                      保存并下一部
                    </Button>
                  )}
                </Stack>
              </Stack>
            </Stack>
          </Box>
        )}
      </Dialog>

      <Dialog open={Boolean(lightbox)} onClose={() => setLightbox(null)} maxWidth="lg" fullWidth>
        <DialogTitle sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', py: 1.25 }}>
          <Typography variant="subtitle2" sx={{ fontWeight: 700 }}>{lightbox?.caption}</Typography>
          <IconButton size="small" onClick={() => setLightbox(null)}><CloseRoundedIcon fontSize="small" /></IconButton>
        </DialogTitle>
        <DialogContent sx={{ height: '72vh', display: 'grid', placeItems: 'center', bgcolor: 'background.default', p: 1.5 }}>
          {lightbox && <SmartImage src={lightbox.url} alt={lightbox.caption} fit="contain" eager />}
        </DialogContent>
      </Dialog>
    </>
  )
}
