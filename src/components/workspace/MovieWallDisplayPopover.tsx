import { Box, ButtonBase, ClickAwayListener, Divider, Paper, Slider, Stack, Typography } from '@mui/material'
import { alpha, useTheme } from '@mui/material/styles'
import { useCallback, useEffect, useMemo, useRef, useState, type MutableRefObject } from 'react'
import { computeShrinkDelta, prefersReducedMotion, SHRINK_ANIMATION_MS, triggerTargetLandingCue } from '@/utils/shrinkLandingCue'
import {
  MOVIE_WALL_CARD_SCALE_DEFAULT,
  MOVIE_WALL_CARD_SCALE_MAX,
  MOVIE_WALL_CARD_SCALE_MIN,
  movieWallPresetForScale,
  movieWallPresetScale,
  normalizeMovieWallDisplay,
  type MovieWallBrowseMode,
  type MovieWallDisplaySettings,
  type MovieWallPosterOrientation,
  type MovieWallPosterSize,
} from '@/components/workspace/movieWallDisplay'

const orientationOptions: { key: MovieWallPosterOrientation; label: string }[] = [
  { key: 'portrait', label: '竖版卡片' },
  { key: 'landscape', label: '横屏大卡' },
]

const browseOptions: { key: MovieWallBrowseMode; label: string }[] = [
  { key: 'pagination', label: '分页浏览' },
  { key: 'waterfall', label: '瀑布流' },
]

const imageOptions = [
  { key: 'poster' as const, label: '海报' },
  { key: 'thumbnail' as const, label: '缩略图' },
  { key: 'fanart' as const, label: '背景图' },
]

function ChoiceRow<T extends string>({ label, description, value, options, onChange }: {
  label: string
  description?: string
  value: T
  options: { key: T; label: string }[]
  onChange: (value: T) => void
}) {
  return <Stack spacing={0.55}>
    <Typography variant="caption" sx={{ fontWeight: 800, color: 'text.primary' }}>{label}</Typography>
    {description && <Typography variant="caption" color="text.secondary" sx={{ mt: -0.25, lineHeight: 1.3 }}>{description}</Typography>}
    <Box sx={{ display: 'grid', gridTemplateColumns: `repeat(${options.length}, minmax(0, 1fr))`, gap: 0.45 }}>
      {options.map(option => <ButtonBase
        key={option.key}
        onClick={() => onChange(option.key)}
        sx={{
          minHeight: 34,
          px: 0.75,
          py: 0.5,
          borderRadius: 1.25,
          border: '1px solid',
          borderColor: value === option.key ? 'primary.main' : 'divider',
          bgcolor: value === option.key ? 'action.selected' : 'transparent',
          color: value === option.key ? 'primary.main' : 'text.secondary',
          fontWeight: value === option.key ? 800 : 500,
          fontSize: '0.75rem',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          lineHeight: 1.15,
        }}
      >
        <span>{option.label}</span>
      </ButtonBase>)}
    </Box>
  </Stack>
}

export function MovieWallDisplayPopover({ open, anchorEl, value, closeRef, onClose, onChange }: {
  open: boolean
  anchorEl: HTMLElement | null
  value: MovieWallDisplaySettings
  closeRef?: MutableRefObject<(() => void) | null>
  onClose: () => void
  onChange: (value: MovieWallDisplaySettings) => void
}) {
  const theme = useTheme()
  const display = useMemo(() => normalizeMovieWallDisplay(value), [value])
  const preset = movieWallPresetForScale(display.posterOrientation, display.cardScale ?? 100)
  const paperRef = useRef<HTMLDivElement | null>(null)
  const closeTimerRef = useRef<number | null>(null)
  const [shrinking, setShrinking] = useState(false)
  const [shrinkDelta, setShrinkDelta] = useState<{ dx: number; dy: number } | null>(null)

  const position = useMemo(() => {
    const rect = anchorEl?.getBoundingClientRect()
    if (!rect) return { top: 72, right: 16 }
    return {
      top: Math.min(window.innerHeight - 120, Math.max(8, rect.bottom + 8)),
      right: Math.max(8, window.innerWidth - rect.right),
    }
  }, [anchorEl, open])

  useEffect(() => {
    if (open) {
      if (closeTimerRef.current !== null) {
        window.clearTimeout(closeTimerRef.current)
        closeTimerRef.current = null
      }
      setShrinking(false)
      setShrinkDelta(null)
    }
  }, [open])

  useEffect(() => () => {
    if (closeTimerRef.current !== null) window.clearTimeout(closeTimerRef.current)
  }, [])

  const closeWithShrink = useCallback(() => {
    if (!open || shrinking) return
    const target = anchorEl ?? (document.querySelector('[data-guide-target="wall-display"]') as HTMLElement | null)
    if (!target) {
      onClose()
      return
    }
    if (prefersReducedMotion()) {
      onClose()
      triggerTargetLandingCue(target, theme.palette.primary.main, '平时点这里即可调整')
      return
    }
    const delta = computeShrinkDelta(paperRef.current, target)
    if (!delta) {
      onClose()
      triggerTargetLandingCue(target, theme.palette.primary.main, '平时点这里即可调整')
      return
    }
    setShrinkDelta(delta)
    setShrinking(true)
    closeTimerRef.current = window.setTimeout(() => {
      closeTimerRef.current = null
      setShrinking(false)
      setShrinkDelta(null)
      onClose()
      triggerTargetLandingCue(target, theme.palette.primary.main, '平时点这里即可调整')
    }, SHRINK_ANIMATION_MS)
  }, [anchorEl, onClose, open, shrinking, theme.palette.primary.main])

  useEffect(() => {
    if (!closeRef) return
    closeRef.current = open ? closeWithShrink : null
    return () => {
      if (closeRef.current === closeWithShrink) closeRef.current = null
    }
  }, [closeRef, closeWithShrink, open])

  useEffect(() => {
    if (!open) return
    const onKey = (event: globalThis.KeyboardEvent) => { if (event.key === 'Escape') closeWithShrink() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [closeWithShrink, open])

  if (!open) return null

  const apply = (patch: Partial<MovieWallDisplaySettings>) => onChange(normalizeMovieWallDisplay({ ...display, ...patch }))
  const choosePreset = (size: MovieWallPosterSize) => apply({
    posterSize: size,
    cardScale: movieWallPresetScale[display.posterOrientation][size],
  })

  return <ClickAwayListener onClickAway={(event) => {
    if (anchorEl && event.target instanceof Node && anchorEl.contains(event.target)) return
    closeWithShrink()
  }}>
    <Paper
      ref={paperRef}
      elevation={12}
      role="dialog"
      aria-label="影片墙显示设置"
      sx={{
        position: 'fixed',
        top: position.top,
        right: position.right,
        zIndex: (t) => t.zIndex.modal,
        width: 'min(360px, calc(100vw - 16px))',
        maxHeight: 'min(760px, calc(100vh - 24px))',
        overflowY: 'auto',
        p: 1.5,
        borderRadius: shrinking ? '28px' : 2.25,
        border: '1px solid',
        borderColor: 'divider',
        bgcolor: (t) => t.palette.mode === 'dark' ? 'rgba(24,27,34,.96)' : 'rgba(255,255,255,.97)',
        backdropFilter: 'blur(12px)',
        boxShadow: shrinking
          ? `0 8px 28px ${alpha(theme.palette.primary.main, 0.36)}`
          : '0 22px 60px rgba(0,0,0,.35)',
        willChange: 'transform, opacity',
        ...(shrinking && shrinkDelta ? {
          transform: `translate3d(${shrinkDelta.dx.toFixed(1)}px, ${shrinkDelta.dy.toFixed(1)}px, 0) scale(0.08)`,
          opacity: 0.08,
          transition: `transform ${SHRINK_ANIMATION_MS}ms cubic-bezier(0.4, 0, 0.2, 1), opacity ${SHRINK_ANIMATION_MS}ms cubic-bezier(0.4, 0, 0.2, 1), border-radius ${SHRINK_ANIMATION_MS}ms cubic-bezier(0.4, 0, 0.2, 1)`,
          pointerEvents: 'none',
        } : undefined),
      }}
    >
      <Stack spacing={1.25}>
        <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1 }}>
          <Typography sx={{ fontWeight: 900, fontSize: '0.92rem' }}>显示</Typography>
          <Typography variant="caption" color="text.secondary">实时预览</Typography>
        </Box>
        <ChoiceRow
          label="封面方向"
          value={display.posterOrientation}
          options={orientationOptions}
          onChange={posterOrientation => apply({
            posterOrientation,
            wallImageSource: posterOrientation === 'landscape' ? 'fanart' : 'thumbnail',
          })}
        />
        <ChoiceRow label="浏览模式" value={display.browseMode ?? 'pagination'} options={browseOptions} onChange={browseMode => apply({ browseMode })}/>
        <Stack spacing={0.55}>
          <Box sx={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 1 }}>
            <Typography variant="caption" sx={{ fontWeight: 800 }}>卡片大小</Typography>
            <Typography variant="caption" color="text.secondary">
              {preset ? `${preset === 'small' ? '小' : preset === 'medium' ? '中' : '大'} · ${display.cardScale}%` : `自定义 · ${display.cardScale}%`}
            </Typography>
          </Box>
          <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(3, minmax(0,1fr))', gap: 0.45 }}>
            {(['small', 'medium', 'large'] as const).map(size => <ButtonBase
              key={size}
              onClick={() => choosePreset(size)}
              sx={{
                minHeight: 32,
                borderRadius: 1.25,
                border: '1px solid',
                borderColor: preset === size ? 'primary.main' : 'divider',
                bgcolor: preset === size ? 'action.selected' : 'transparent',
                color: preset === size ? 'primary.main' : 'text.secondary',
                fontSize: '0.76rem',
                fontWeight: preset === size ? 800 : 500,
              }}
            >{size === 'small' ? '小' : size === 'medium' ? '中' : '大'}</ButtonBase>)}
          </Box>
          <Box sx={{ px: 0.4 }}>
            <Slider
              size="small"
              min={MOVIE_WALL_CARD_SCALE_MIN}
              max={MOVIE_WALL_CARD_SCALE_MAX}
              step={1}
              value={display.cardScale ?? MOVIE_WALL_CARD_SCALE_DEFAULT}
              onChange={(_, next) => apply({ cardScale: Array.isArray(next) ? next[0] : next })}
              valueLabelDisplay="auto"
              valueLabelFormat={(next) => `${next}%`}
              aria-label="卡片大小缩放"
            />
          </Box>
          <Box sx={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <Typography variant="caption" color="text.secondary">70%</Typography>
            <ButtonBase
              onClick={() => apply({ cardScale: MOVIE_WALL_CARD_SCALE_DEFAULT, posterSize: 'medium' })}
              sx={{ fontSize: '0.68rem', color: 'primary.main', px: 0.6, py: 0.3, borderRadius: 1 }}
            >恢复默认</ButtonBase>
            <Typography variant="caption" color="text.secondary">150%</Typography>
          </Box>
        </Stack>
        <Divider/>
        <ChoiceRow label="展示墙图片来源" value={display.wallImageSource} options={imageOptions} onChange={wallImageSource => apply({ wallImageSource })}/>
        <Typography variant="caption" color="text.secondary" sx={{ mt: -0.55, lineHeight: 1.3 }}>横版推荐使用背景图，竖版推荐使用缩略图</Typography>
        <ChoiceRow label="详情页图片来源" value={display.detailImageSource} options={imageOptions} onChange={detailImageSource => apply({ detailImageSource })}/>
        <Divider/>
        <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.45 }}>已自动保存 · 各页面实时同步</Typography>
        <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.45 }}>此显示设置将同时影响影片墙、演员页、标签页、女优作品、最近播放与收藏页面。</Typography>
      </Stack>
    </Paper>
  </ClickAwayListener>
}
