import NewReleasesRoundedIcon from '@mui/icons-material/NewReleasesRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import { Box, Card, CardContent, Checkbox, Chip, IconButton, Rating, Tooltip, Typography } from '@mui/material'
import { alpha } from '@mui/material/styles'
import { Children, memo, useCallback, useEffect, useLayoutEffect, useRef, useState, type MouseEvent, type ReactNode } from 'react'
import { SmartImage } from '@/components/SmartImage'
import { movieWallGridTemplate } from '@/components/workspace/movieWallGrid'
import { movieWallPageCapacity } from '@/components/workspace/movieWallPageCapacity'
import { defaultMovieWallDisplay, movieWallAspectRatio, type MovieWallDisplaySettings } from '@/components/workspace/movieWallDisplay'
import type { MediaItem } from '@/types/media'
import { bridge } from '@/services/bridge'
import { coverCropForMovie, invalidateCoverCrop, type CoverCropBatchScope } from '@/services/coverCropBatch'
import { movieWallDiagnostic } from '@/components/workspace/movieWallDiagnostics'

const isRecent = (value: string) => {
  if (!value) return false
  const time = new Date(value).getTime()
  return Number.isFinite(time) && Date.now() - time < 30 * 24 * 60 * 60 * 1000
}

function originalPosterUrl(url: string) {
  try {
    const parsed = new URL(url, typeof window === 'undefined' ? 'http://localhost' : window.location.href)
    parsed.searchParams.set('variant', 'original')
    parsed.searchParams.set('source', 'poster')
    parsed.searchParams.delete('ticket')
    return parsed.toString()
  } catch {
    return url
  }
}

export function MediaCardGrid({ children, display = defaultMovieWallDisplay, onPageCapacityChange, measureOnly = false, diagnostic = movieWallDiagnostic }: { children?: ReactNode; display?: MovieWallDisplaySettings; onPageCapacityChange?: (capacity: number) => void; measureOnly?: boolean; diagnostic?: typeof movieWallDiagnostic }) {
  const gridRef = useRef<HTMLDivElement>(null)
  const hasItems = measureOnly || Children.count(children) > 0
  useLayoutEffect(() => {
    const grid = gridRef.current
    if (!grid || !onPageCapacityChange || !hasItems) return
    const updateCapacity = () => {
      const card = grid.firstElementChild as HTMLElement | null
      diagnostic('MOVIEWALL_RESIZE_OBSERVER_CALLBACK', { target: 'grid', width: grid.clientWidth, height: grid.clientHeight })
      if (!card) return
      const styles = window.getComputedStyle(grid)
      const gap = Number.parseFloat(styles.columnGap) || 0
      const gridRect = grid.getBoundingClientRect()
      const cardRect = card.getBoundingClientRect()
      diagnostic('MOVIEWALL_MEASURE_EFFECT_ENTER', { containerRef: true, measureCardRef: true, containerClientWidth: grid.clientWidth, containerClientHeight: grid.clientHeight, containerRect: { width: gridRect.width, height: gridRect.height }, cardClientWidth: card.clientWidth, cardClientHeight: card.clientHeight, cardRect: { width: cardRect.width, height: cardRect.height } })
      const capacity = movieWallPageCapacity({
        containerWidth: gridRect.width, cardWidth: cardRect.width, cardHeight: cardRect.height,
        containerTop: gridRect.top, viewportHeight: window.innerHeight, columnGap: gap,
        rowGap: Number.parseFloat(styles.rowGap) || gap,
      })
      diagnostic('MOVIEWALL_CAPACITY_INPUT', { containerWidth: gridRect.width, containerHeight: gridRect.height, cardWidth: cardRect.width, cardHeight: cardRect.height, gap, rowGap: Number.parseFloat(styles.rowGap) || gap, containerTop: gridRect.top, viewportHeight: window.innerHeight })
      if (capacity === undefined) diagnostic('MOVIEWALL_CAPACITY_UNDEFINED', { reasons: { containerWidth: gridRect.width <= 0, containerHeight: gridRect.height <= 0, cardWidth: cardRect.width <= 0, cardHeight: cardRect.height <= 0 } })
      else diagnostic('MOVIEWALL_CAPACITY_RESULT', { capacity })
      if (capacity) onPageCapacityChange(capacity)
    }
    const observer = new ResizeObserver(updateCapacity)
    diagnostic('MOVIEWALL_RESIZE_OBSERVER_CREATE', { width: grid.clientWidth, height: grid.clientHeight })
    observer.observe(grid)
    window.addEventListener('resize', updateCapacity)
    updateCapacity()
    return () => { observer.disconnect(); diagnostic('MOVIEWALL_RESIZE_OBSERVER_DISCONNECT'); window.removeEventListener('resize', updateCapacity) }
  }, [hasItems, display.posterOrientation, display.posterSize, onPageCapacityChange, measureOnly])

  return <Box ref={gridRef} sx={{
    display: 'grid',
    gridTemplateColumns: movieWallGridTemplate(display.posterOrientation, display.posterSize),
    gap: { xs: 1.25, md: 1.5 },
    minWidth: 0,
    width: '100%',
  }}>{measureOnly ? <Box aria-hidden sx={{ width: '100%', '&::before': { content: '""', display: 'block', aspectRatio: movieWallAspectRatio[display.posterOrientation] }, '&::after': { content: '""', display: 'block', height: 114 } }} /> : children}</Box>
}

export const MediaCard = memo(function MediaCard({ item, display = defaultMovieWallDisplay, onPlay, onOpen, selected, onSelect, onRatingClick, onContextMenu, coverCropScope }: { item: MediaItem; display?: MovieWallDisplaySettings; onPlay: (item: MediaItem) => void; onOpen?: (item: MediaItem) => void; selected?: boolean; onSelect?: (item: MediaItem, selected: boolean) => void; onRatingClick?: (item: MediaItem, value: number | null) => void; onContextMenu?: (event: MouseEvent, item: MediaItem) => void; coverCropScope?: CoverCropBatchScope }) {
  const [coverFailed, setCoverFailed] = useState(false)
  const [coverUrl, setCoverUrl] = useState(item.coverUrl)
  const [coverFallback, setCoverFallback] = useState(false)
  const [coverPosition, setCoverPosition] = useState(() => item.coverCrop ? `${(item.coverCrop.focusX * 100).toFixed(2)}% ${(item.coverCrop.focusY * 100).toFixed(2)}%` : '50% 50%')
  const coverVisible = useRef(false)
  const coverScopeRef = useRef<CoverCropBatchScope | undefined>(coverCropScope)
  if (import.meta.env.DEV) console.debug('[MediaCard] Render Start', { id: item.dataId, code: item.code })
  const clickTimer = useRef<number | undefined>(undefined)
  useEffect(() => {
    setCoverFailed(false)
    setCoverFallback(false)
    setCoverUrl(item.coverUrl)
  }, [item.coverUrl])
  useEffect(() => {
    setCoverPosition(item.coverCrop ? `${(item.coverCrop.focusX * 100).toFixed(2)}% ${(item.coverCrop.focusY * 100).toFixed(2)}%` : '50% 50%')
  }, [item.coverCrop, item.coverUrl])
  const resolveCoverFocus = useCallback(() => coverCropForMovie(item.dataId, coverCropScope)
    .then(crop => setCoverPosition(`${(crop.focusX * 100).toFixed(2)}% ${(crop.focusY * 100).toFixed(2)}%`))
    .catch(() => undefined), [coverCropScope, item.dataId])
  const handleCoverVisible = useCallback(() => {
    if (coverScopeRef.current !== coverCropScope) {
      coverScopeRef.current = coverCropScope
      coverVisible.current = false
    }
    if (coverVisible.current || item.coverCrop) return
    coverVisible.current = true
    void resolveCoverFocus()
  }, [item.coverCrop, resolveCoverFocus])
  useEffect(() => { coverVisible.current = false }, [coverUrl, item.dataId])
  useEffect(() => {
    const refreshCoverFocus = (event: Event) => {
      if ((event as CustomEvent<number>).detail === item.dataId && coverVisible.current) {
        invalidateCoverCrop(item.dataId)
        resolveCoverFocus()
      }
    }
    window.addEventListener('lmm:cover-crop-updated', refreshCoverFocus)
    return () => window.removeEventListener('lmm:cover-crop-updated', refreshCoverFocus)
  }, [coverCropScope, item.dataId, resolveCoverFocus])
  useEffect(() => () => { if (clickTimer.current) window.clearTimeout(clickTimer.current) }, [])
  const recent = isRecent(item.importedAt)
  const displayTitle = item.title && !item.title.includes('\uFFFD') ? item.title : ''
  const primaryText = item.code || displayTitle || `影片 ${item.dataId}`
  const metadataStatus = item.metadataStatus
  const metadataStatusTooltip = metadataStatus.state === 'partial' && metadataStatus.missingItems.length > 0
    ? `${metadataStatus.label}：${metadataStatus.missingItems.join('、')}`
    : metadataStatus.label
  return (
    <Card data-lmm-movie-card role={onOpen ? 'button' : undefined} tabIndex={onOpen ? 0 : undefined} onContextMenu={(event) => onContextMenu?.(event, item)} onDoubleClick={(event) => { event.preventDefault(); event.stopPropagation(); if (clickTimer.current) window.clearTimeout(clickTimer.current); onPlay(item) }} onKeyDown={(event) => { if (onOpen && (event.key === 'Enter' || event.key === ' ')) { event.preventDefault(); onOpen(item) } }}
      onClick={() => { if (!onOpen) return; if (clickTimer.current) window.clearTimeout(clickTimer.current); clickTimer.current = window.setTimeout(() => onOpen(item), 180) }} sx={{ overflow: 'hidden', minWidth: 0, cursor: onOpen ? 'pointer' : 'default', position: 'relative', borderColor: selected ? 'primary.main' : undefined,
        transition: 'transform .22s cubic-bezier(.2,.8,.2,1), border-color .22s ease, box-shadow .22s ease',
        '&:hover': onOpen ? { transform: 'translateY(-5px)', borderColor: 'primary.main', boxShadow: (theme) => `0 14px 32px ${alpha(theme.palette.common.black, theme.palette.mode === 'dark' ? .32 : .14)}` } : undefined,
        '&:hover .media-play': { opacity: 1, transform: 'translate(-50%,-50%) scale(1)' }, '&:hover .media-image': { transform: 'scale(1.025)' },
        '@media (prefers-reduced-motion: reduce)': { transition: 'none', '& .media-image, & .media-play': { transition: 'none' } } }}>
      <Box sx={{ position: 'relative', aspectRatio: movieWallAspectRatio[display.posterOrientation], bgcolor: 'action.hover', overflow: 'hidden' }}>
        {coverUrl && !coverFailed ? (
          <Box className="media-image" sx={{ position: 'absolute', inset: 0, transition: 'transform .35s cubic-bezier(.2,.8,.2,1)' }}>
            <SmartImage src={coverUrl} alt={primaryText} position={coverPosition} onVisible={handleCoverVisible} onError={() => {
              if (!coverFallback && item.coverUrl) {
                const fallback = originalPosterUrl(item.coverUrl)
                if (fallback !== coverUrl) {
                  setCoverFallback(true)
                  setCoverUrl(fallback)
                  return
                }
              }
              setCoverFailed(true)
            }}/>
          </Box>
        ) : (
          <Box sx={{ height: '100%', display: 'grid', placeItems: 'center', color: 'text.disabled', px: 1.5, textAlign: 'center', bgcolor: 'action.hover' }}>暂无海报</Box>
        )}
        <Box sx={{ position: 'absolute', top: 8, left: 8, right: 8, display: 'flex', gap: .75, alignItems: 'start', flexWrap: 'wrap' }}>
          {onSelect && (
            <Checkbox checked={Boolean(selected)} onClick={(event) => event.stopPropagation()} onChange={(_, checked) => onSelect(item, checked)} slotProps={{ input: { 'aria-label': `选择 ${primaryText}` } }} sx={{ p: .5, bgcolor: 'rgba(10,13,20,.72)', borderRadius: 1.5, color: 'common.white', '&.Mui-checked': { color: 'primary.light' } }}/>
          )}
          {recent && (
            <Chip size="small" color="success" icon={<NewReleasesRoundedIcon/>} label="新加入" sx={{ fontWeight: 750 }}/>
          )}
          {((item.fileCount ?? 1) > 1 || (item.segmentCount ?? 0) > 1) && (
            <Chip size="small" color="info" label={(item.segmentCount ?? 0) > 1 ? `${item.segmentCount} 个分段` : `${item.fileCount ?? 0} 个文件`} sx={{ fontWeight: 750, bgcolor: 'rgba(10,13,20,.72)', color: 'common.white' }}/>
          )}
          {metadataStatus.state !== 'complete' && <Tooltip title={metadataStatusTooltip}>
            <Chip size="small" variant="outlined" color={metadataStatus.state === 'partial' ? 'warning' : 'default'} label={metadataStatus.label} sx={{ fontWeight: 750, bgcolor: 'rgba(10,13,20,.72)', color: 'common.white', borderColor: 'rgba(255,255,255,.42)' }}/>
          </Tooltip>}
        </Box>
        <Tooltip title="播放">
          <IconButton className="media-play" onClick={(event) => { event.stopPropagation(); onPlay(item) }} color="primary"
            sx={{ position: 'absolute', left: '50%', top: '50%', opacity: { xs: 1, md: 0 }, transform: { xs: 'translate(-50%,-50%) scale(1)', md: 'translate(-50%,-50%) scale(.82)' },
              transition: 'opacity .2s ease, transform .2s ease', bgcolor: 'rgba(10,13,20,.86)', backdropFilter: 'blur(8px)', width: 46, height: 46,
              '&:hover': { bgcolor: 'primary.main', color: 'primary.contrastText' } }}>
            <PlayArrowRoundedIcon />
          </IconButton>
        </Tooltip>
      </Box>
      <CardContent sx={{ p: 1.1, '&:last-child': { pb: 1.1 } }}>
        <Typography noWrap align="center" sx={{ fontWeight: 800 }}>{item.code || `#${item.dataId}`}</Typography>
        <Tooltip title={displayTitle || primaryText} placement="top"><Typography variant="caption" color="text.secondary" noWrap align="center" sx={{ display: 'block', mt: .15 }}>{displayTitle || primaryText}</Typography></Tooltip>
        <Typography variant="body2" color="text.secondary" noWrap align="center" sx={{ mt: .6 }}>
          {item.importedAt?.slice(0, 10) || '日期未知'}
        </Typography>
        <Box onClick={(event) => event.stopPropagation()} onDoubleClick={(event) => event.stopPropagation()} sx={{ display: 'flex', justifyContent: 'center' }}>
          <Rating size="medium" value={Math.max(0, Math.min(5, item.grade))} onChange={(_, value) => onRatingClick?.(item, value)} sx={{ mt: .5, display: 'flex', '& .MuiRating-icon': { mx: .08 } }} />
        </Box>
      </CardContent>
    </Card>
  )
})
