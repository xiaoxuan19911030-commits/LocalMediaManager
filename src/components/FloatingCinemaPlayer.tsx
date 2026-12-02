import CameraAltRoundedIcon from '@mui/icons-material/CameraAltRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import FullscreenExitRoundedIcon from '@mui/icons-material/FullscreenExitRounded'
import FullscreenRoundedIcon from '@mui/icons-material/FullscreenRounded'
import LocalMoviesRoundedIcon from '@mui/icons-material/LocalMoviesRounded'
import PauseRoundedIcon from '@mui/icons-material/PauseRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import PushPinRoundedIcon from '@mui/icons-material/PushPinRounded'
import SettingsRoundedIcon from '@mui/icons-material/SettingsRounded'
import SkipNextRoundedIcon from '@mui/icons-material/SkipNextRounded'
import SkipPreviousRoundedIcon from '@mui/icons-material/SkipPreviousRounded'
import VolumeOffRoundedIcon from '@mui/icons-material/VolumeOffRounded'
import VolumeUpRoundedIcon from '@mui/icons-material/VolumeUpRounded'
import { Alert, Box, Button, ButtonBase, CircularProgress, Typography } from '@mui/material'
import { useCallback, useEffect, useRef, useState, type MouseEvent as ReactMouseEvent, type PointerEvent as ReactPointerEvent } from 'react'
import { clearImageMemoryCacheForMovie } from '@/components/SmartImage'
import { bridge } from '@/services/bridge'
import { clientCapabilities } from '@/services/clientPlatform'
import type { WebPlaybackLaunchDetail } from '@/services/desktopPlayback'
import { launchExternalWebPlayer } from '@/services/externalPlayerLinks'
import { invalidateMovieImages } from '@/services/imageResources'
import type { PlaybackSettings } from '@/types/settings'

const PLAYBACK_RATES = [0.5, 0.75, 1, 1.25, 1.5, 2] as const
const DEFAULT_ASPECT = 16 / 9

export interface PlayerWindowRect {
  x: number
  y: number
  width: number
  height: number
}

export interface FloatingCinemaPlayerProps {
  playback: WebPlaybackLaunchDetail
  playbackSettings: PlaybackSettings
  initialRect: PlayerWindowRect
  resumePosition: number
  pinned: boolean
  playerError: string
  onPlayerError: (message: string) => void
  onTogglePin: () => boolean
  onOpenSettings: () => void
  onClose: () => void
  onPersistRect: (rect: PlayerWindowRect) => void
  onSavePreference: (next: PlaybackSettings) => void
  onPlayQueueOffset: (offset: number) => void
  onPlaybackStarted: () => void
  onSavePosition: (currentTimeSeconds: number) => void
  onEnded: () => void
}

function formatMediaTime(seconds: number) {
  if (!Number.isFinite(seconds) || seconds < 0) return '00:00'
  const total = Math.floor(seconds)
  const h = Math.floor(total / 3600)
  const m = Math.floor((total % 3600) / 60)
  const s = total % 60
  const pad = (v: number) => String(v).padStart(2, '0')
  return h > 0 ? `${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(m)}:${pad(s)}`
}

export function fitAspectRect(rect: PlayerWindowRect, aspect: number): PlayerWindowRect {
  const safeAspect = Number.isFinite(aspect) ? Math.min(2.8, Math.max(0.45, aspect)) : DEFAULT_ASPECT
  const availW = Math.max(320, window.innerWidth - 16)
  const availH = Math.max(200, window.innerHeight - 16)
  const minW = Math.min(460, availW)
  let width = Math.min(Math.max(rect.width, minW), availW)
  let height = Math.round(width / safeAspect)
  if (height > availH) {
    height = availH
    width = Math.min(availW, Math.max(minW, Math.round(height * safeAspect)))
    height = Math.min(availH, Math.round(width / safeAspect))
  }
  const x = Math.min(Math.max(8, Math.round(rect.x)), Math.max(8, window.innerWidth - width - 8))
  const y = Math.min(Math.max(8, Math.round(rect.y)), Math.max(8, window.innerHeight - height - 8))
  return { x, y, width, height }
}

export function FloatingCinemaPlayer({
  playback,
  playbackSettings,
  initialRect,
  resumePosition,
  pinned,
  playerError,
  onPlayerError,
  onTogglePin,
  onOpenSettings,
  onClose,
  onPersistRect,
  onSavePreference,
  onPlayQueueOffset,
  onPlaybackStarted,
  onSavePosition,
  onEnded,
}: FloatingCinemaPlayerProps) {
  const containerRef = useRef<HTMLDivElement | null>(null)
  const videoRef = useRef<HTMLVideoElement | null>(null)
  const progressRef = useRef<HTMLDivElement | null>(null)
  const playbackSettingsRef = useRef(playbackSettings)
  playbackSettingsRef.current = playbackSettings

  const [videoAspect, setVideoAspect] = useState(DEFAULT_ASPECT)
  const [rect, setRect] = useState<PlayerWindowRect>(() => fitAspectRect(initialRect, DEFAULT_ASPECT))
  const rectRef = useRef(rect)
  rectRef.current = rect

  const [paused, setPaused] = useState(false)
  const [currentTime, setCurrentTime] = useState(0)
  const [duration, setDuration] = useState(0)
  const [bufferedPercent, setBufferedPercent] = useState(0)
  const [volume, setVolume] = useState(() => Math.round((playbackSettings.rememberVolume ? playbackSettings.volume : 1) * 100))
  const [muted, setMuted] = useState(() => playbackSettings.defaultMuted)
  const [playbackRate, setPlaybackRate] = useState(() => playbackSettings.playbackRate || 1)
  const [speedMenuOpen, setSpeedMenuOpen] = useState(false)
  const [isFullscreen, setIsFullscreen] = useState(false)
  const [controlsIdle, setControlsIdle] = useState(false)
  const [scrubbing, setScrubbing] = useState(false)
  const [hoverSeek, setHoverSeek] = useState<{ leftPercent: number; timeLabel: string } | null>(null)
  const [hud, setHud] = useState<{ text: string; percent?: number; visible: boolean }>({ text: '', visible: false })
  const [flashTick, setFlashTick] = useState(0)
  const [capturingShot, setCapturingShot] = useState(false)
  const [shotToast, setShotToast] = useState<{ previewUrl: string; visible: boolean }>({ previewUrl: '', visible: false })

  const idleTimerRef = useRef<number | undefined>(undefined)
  const hudTimerRef = useRef<number | undefined>(undefined)
  const toastTimerRef = useRef<number | undefined>(undefined)
  const volumeSaveTimerRef = useRef<number | undefined>(undefined)
  const clickTimerRef = useRef<number | undefined>(undefined)
  const lastPositionSaveRef = useRef(0)

  const queueLength = playback.queue?.length ?? 0
  const queueIndex = playback.queueIndex ?? 0
  const hasPrevInQueue = queueLength > 1 && queueIndex > 0
  const hasNextInQueue = queueLength > 1 && queueIndex + 1 < queueLength

  useEffect(() => {
    setVideoAspect(DEFAULT_ASPECT)
    setRect(fitAspectRect(initialRect, DEFAULT_ASPECT))
    setCurrentTime(0)
    setDuration(0)
    setBufferedPercent(0)
    setPaused(false)
    setSpeedMenuOpen(false)
    lastPositionSaveRef.current = 0
    if (playbackSettingsRef.current.defaultMode === 'fullscreen') {
      const timer = window.setTimeout(() => {
        void containerRef.current?.requestFullscreen?.().catch(() => undefined)
      }, 0)
      return () => window.clearTimeout(timer)
    }
  }, [playback.url])

  useEffect(() => {
    setRect(prev => fitAspectRect(prev, videoAspect))
  }, [videoAspect])

  useEffect(() => {
    const onWindowResize = () => {
      if (document.fullscreenElement) return
      setRect(prev => fitAspectRect(prev, videoAspect))
    }
    window.addEventListener('resize', onWindowResize)
    return () => window.removeEventListener('resize', onWindowResize)
  }, [videoAspect])

  useEffect(() => {
    const onFsChange = () => {
      setIsFullscreen(document.fullscreenElement === containerRef.current)
    }
    document.addEventListener('fullscreenchange', onFsChange)
    return () => document.removeEventListener('fullscreenchange', onFsChange)
  }, [])

  useEffect(() => () => {
    if (idleTimerRef.current !== undefined) window.clearTimeout(idleTimerRef.current)
    if (hudTimerRef.current !== undefined) window.clearTimeout(hudTimerRef.current)
    if (toastTimerRef.current !== undefined) window.clearTimeout(toastTimerRef.current)
    if (volumeSaveTimerRef.current !== undefined) window.clearTimeout(volumeSaveTimerRef.current)
    if (clickTimerRef.current !== undefined) window.clearTimeout(clickTimerRef.current)
  }, [])

  const showHud = useCallback((text: string, percent?: number) => {
    setHud({ text, percent, visible: true })
    if (hudTimerRef.current !== undefined) window.clearTimeout(hudTimerRef.current)
    hudTimerRef.current = window.setTimeout(() => {
      setHud(prev => ({ ...prev, visible: false }))
    }, 1300)
  }, [])

  const bumpIdle = useCallback(() => {
    setControlsIdle(false)
    if (idleTimerRef.current !== undefined) window.clearTimeout(idleTimerRef.current)
    if (!paused && !scrubbing && !speedMenuOpen && !playerError) {
      idleTimerRef.current = window.setTimeout(() => setControlsIdle(true), 2300)
    }
  }, [paused, scrubbing, speedMenuOpen, playerError])

  useEffect(() => {
    bumpIdle()
  }, [bumpIdle])

  useEffect(() => {
    if (!speedMenuOpen) return
    const closeMenu = () => setSpeedMenuOpen(false)
    window.addEventListener('click', closeMenu)
    return () => window.removeEventListener('click', closeMenu)
  }, [speedMenuOpen])

  useEffect(() => {
    const rate = playbackSettings.playbackRate || 1
    setPlaybackRate(rate)
    if (videoRef.current) videoRef.current.playbackRate = rate
  }, [playbackSettings.playbackRate])

  const persistVolumeSetting = useCallback((nextVolumeFraction: number) => {
    const current = playbackSettingsRef.current
    if (!current.rememberVolume) return
    if (volumeSaveTimerRef.current !== undefined) window.clearTimeout(volumeSaveTimerRef.current)
    volumeSaveTimerRef.current = window.setTimeout(() => {
      const latest = playbackSettingsRef.current
      const clamped = Math.max(0, Math.min(1, Number(nextVolumeFraction.toFixed(2))))
      if (Math.abs(latest.volume - clamped) > 0.005) {
        onSavePreference({ ...latest, volume: clamped })
      }
    }, 350)
  }, [onSavePreference])

  const setVolumePercent = useCallback((nextPercent: number, displayHud = true) => {
    const clamped = Math.max(0, Math.min(100, Math.round(nextPercent)))
    const video = videoRef.current
    if (video) {
      video.muted = false
      video.volume = clamped / 100
    }
    setMuted(false)
    setVolume(clamped)
    persistVolumeSetting(clamped / 100)
    if (displayHud) {
      showHud(clamped === 0 ? '已静音' : `音量 ${clamped}%`, clamped)
    }
    bumpIdle()
  }, [bumpIdle, persistVolumeSetting, showHud])

  const toggleMute = useCallback(() => {
    const video = videoRef.current
    const nextMuted = video ? !video.muted : !muted
    if (video) video.muted = nextMuted
    setMuted(nextMuted)
    const activePercent = video ? Math.round(video.volume * 100) : volume
    showHud(nextMuted ? '已静音' : `音量 ${activePercent}%`, nextMuted ? 0 : activePercent)
    bumpIdle()
  }, [bumpIdle, muted, showHud, volume])

  const togglePlay = useCallback(() => {
    const video = videoRef.current
    if (!video) return
    if (video.paused) {
      void video.play().catch(() => undefined)
      setPaused(false)
      showHud('继续播放')
    } else {
      video.pause()
      setPaused(true)
      showHud('已暂停')
    }
    bumpIdle()
  }, [bumpIdle, showHud])

  const seekBySeconds = useCallback((deltaSeconds: number) => {
    const video = videoRef.current
    if (!video) return
    const targetMax = Number.isFinite(video.duration) && video.duration > 0 ? video.duration : Infinity
    const nextTime = Math.max(0, Math.min(targetMax, video.currentTime + deltaSeconds))
    video.currentTime = nextTime
    setCurrentTime(nextTime)
    const sign = deltaSeconds >= 0 ? `+${Math.round(deltaSeconds)}` : `${Math.round(deltaSeconds)}`
    showHud(`${deltaSeconds >= 0 ? '快进' : '快退'} ${sign}s · ${formatMediaTime(nextTime)}`)
    bumpIdle()
  }, [bumpIdle, showHud])

  const toggleFullscreen = useCallback(() => {
    const host = containerRef.current
    if (!host) return
    if (document.fullscreenElement) {
      void document.exitFullscreen().catch(() => undefined)
    } else if (host.requestFullscreen) {
      void host.requestFullscreen().catch(() => undefined)
    }
    bumpIdle()
  }, [bumpIdle])

  const selectPlaybackRate = useCallback((nextRate: number) => {
    setSpeedMenuOpen(false)
    setPlaybackRate(nextRate)
    if (videoRef.current) videoRef.current.playbackRate = nextRate
    onSavePreference({ ...playbackSettingsRef.current, playbackRate: nextRate })
    showHud(`播放倍速 ${nextRate}x`)
    bumpIdle()
  }, [bumpIdle, onSavePreference, showHud])

  const captureScreenshot = useCallback(async () => {
    const video = videoRef.current
    if (!video || capturingShot) return
    if (video.readyState < 2 || video.videoWidth <= 0 || video.videoHeight <= 0) {
      showHud('视频画面尚未就绪，请稍候再截图')
      return
    }
    setCapturingShot(true)
    setFlashTick(t => t + 1)
    try {
      const canvas = document.createElement('canvas')
      canvas.width = video.videoWidth
      canvas.height = video.videoHeight
      const ctx = canvas.getContext('2d')
      if (!ctx) throw new Error('无法初始化画布上下文。')
      ctx.drawImage(video, 0, 0, canvas.width, canvas.height)
      const previewUrl = canvas.toDataURL('image/jpeg', 0.85)
      const blob = await new Promise<Blob>((resolve, reject) => {
        canvas.toBlob(result => (result ? resolve(result) : reject(new Error('截图编码失败。'))), 'image/jpeg', 0.92)
      })
      const stamp = Math.max(0, Math.floor(video.currentTime || 0))
      const fileName = `player-shot-${playback.movieId}-${stamp}s.jpg`
      await bridge.uploadMovieImage(playback.movieId, 'Screenshot', blob, fileName, true)
      invalidateMovieImages(playback.movieId)
      clearImageMemoryCacheForMovie(playback.movieId)
      window.dispatchEvent(new CustomEvent('lmm:cover-display-updated', { detail: playback.movieId }))
      window.dispatchEvent(new CustomEvent('lmm:movie-images-updated', { detail: { movieId: playback.movieId, type: 'Screenshot' } }))
      setShotToast({ previewUrl, visible: true })
      if (toastTimerRef.current !== undefined) window.clearTimeout(toastTimerRef.current)
      toastTimerRef.current = window.setTimeout(() => {
        setShotToast(prev => ({ ...prev, visible: false }))
      }, 2600)
      bumpIdle()
    } catch (reason) {
      const msg = reason instanceof Error ? reason.message : String(reason)
      showHud(/taint|security|cross-origin/i.test(msg) ? '跨域安全限制阻止截取当前画面' : `截图失败：${msg}`)
    } finally {
      setCapturingShot(false)
    }
  }, [bumpIdle, capturingShot, playback.movieId, showHud])

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey) return
      if (document.querySelector('.MuiDialog-root')) return
      const target = event.target
      if (target instanceof HTMLElement && (target.isContentEditable || /^(input|textarea|select)$/.test(target.tagName.toLowerCase()))) {
        if (!(target instanceof HTMLInputElement && target.type === 'range')) return
      }
      const settings = playbackSettingsRef.current
      let handled = true
      switch (event.key) {
        case 'Escape':
          if (document.fullscreenElement) {
            void document.exitFullscreen().catch(() => undefined)
          } else {
            onClose()
          }
          break
        case ' ':
          togglePlay()
          break
        case 'ArrowLeft':
          seekBySeconds(-(settings.seekBackwardSeconds || 5))
          break
        case 'ArrowRight':
          seekBySeconds(settings.seekForwardSeconds || 30)
          break
        case 'ArrowUp':
          setVolumePercent((videoRef.current ? Math.round(videoRef.current.volume * 100) : volume) + 5, true)
          break
        case 'ArrowDown':
          setVolumePercent((videoRef.current ? Math.round(videoRef.current.volume * 100) : volume) - 5, true)
          break
        case 'm':
        case 'M':
          toggleMute()
          break
        case 'f':
        case 'F':
          toggleFullscreen()
          break
        case 's':
        case 'S':
          void captureScreenshot()
          break
        default:
          handled = false
      }
      if (handled) {
        event.preventDefault()
        event.stopImmediatePropagation()
      }
    }
    window.addEventListener('keydown', onKey, true)
    return () => window.removeEventListener('keydown', onKey, true)
  }, [captureScreenshot, onClose, seekBySeconds, setVolumePercent, toggleFullscreen, toggleMute, togglePlay, volume])

  const handleStageClick = (event: ReactMouseEvent<HTMLDivElement>) => {
    const el = event.target as HTMLElement
    if (el.closest('[data-player-ui="true"]')) return
    if (clickTimerRef.current !== undefined) window.clearTimeout(clickTimerRef.current)
    clickTimerRef.current = window.setTimeout(() => {
      clickTimerRef.current = undefined
      togglePlay()
    }, 170)
  }

  const handleStageDoubleClick = (event: ReactMouseEvent<HTMLDivElement>) => {
    const el = event.target as HTMLElement
    if (el.closest('[data-player-ui="true"]')) return
    if (clickTimerRef.current !== undefined) {
      window.clearTimeout(clickTimerRef.current)
      clickTimerRef.current = undefined
    }
    toggleFullscreen()
  }

  const handleTopDragPointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (isFullscreen || (event.target as HTMLElement).closest('button')) return
    event.preventDefault()
    const startX = event.clientX
    const startY = event.clientY
    const origin = rectRef.current
    const dragHost = event.currentTarget
    dragHost.setPointerCapture(event.pointerId)
    const onMove = (ev: PointerEvent) => {
      const next = fitAspectRect({
        ...origin,
        x: origin.x + ev.clientX - startX,
        y: origin.y + ev.clientY - startY,
      }, videoAspect)
      setRect(next)
    }
    const onUp = () => {
      dragHost.removeEventListener('pointermove', onMove)
      dragHost.removeEventListener('pointerup', onUp)
      dragHost.removeEventListener('pointercancel', onUp)
      onPersistRect(rectRef.current)
    }
    dragHost.addEventListener('pointermove', onMove)
    dragHost.addEventListener('pointerup', onUp)
    dragHost.addEventListener('pointercancel', onUp)
  }

  const handleResizePointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (isFullscreen) return
    event.preventDefault()
    event.stopPropagation()
    const startX = event.clientX
    const origin = rectRef.current
    const handle = event.currentTarget
    handle.setPointerCapture(event.pointerId)
    const onMove = (ev: PointerEvent) => {
      const next = fitAspectRect({
        ...origin,
        width: origin.width + (ev.clientX - startX),
        height: Math.round((origin.width + (ev.clientX - startX)) / videoAspect),
      }, videoAspect)
      setRect(next)
    }
    const onUp = () => {
      handle.removeEventListener('pointermove', onMove)
      handle.removeEventListener('pointerup', onUp)
      handle.removeEventListener('pointercancel', onUp)
      onPersistRect(rectRef.current)
    }
    handle.addEventListener('pointermove', onMove)
    handle.addEventListener('pointerup', onUp)
    handle.addEventListener('pointercancel', onUp)
  }

  const seekToPointer = (clientX: number) => {
    const bar = progressRef.current
    const video = videoRef.current
    if (!bar || !video || !Number.isFinite(video.duration) || video.duration <= 0) return
    const bounds = bar.getBoundingClientRect()
    const ratio = Math.max(0, Math.min(1, (clientX - bounds.left) / Math.max(1, bounds.width)))
    const nextTime = ratio * video.duration
    video.currentTime = nextTime
    setCurrentTime(nextTime)
    showHud(`跳转到 ${formatMediaTime(nextTime)}`)
  }

  const handleProgressPointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    event.stopPropagation()
    event.preventDefault()
    setScrubbing(true)
    seekToPointer(event.clientX)
    const bar = event.currentTarget
    bar.setPointerCapture(event.pointerId)
    const onMove = (ev: PointerEvent) => seekToPointer(ev.clientX)
    const onUp = () => {
      setScrubbing(false)
      bar.removeEventListener('pointermove', onMove)
      bar.removeEventListener('pointerup', onUp)
      bar.removeEventListener('pointercancel', onUp)
      bumpIdle()
    }
    bar.addEventListener('pointermove', onMove)
    bar.addEventListener('pointerup', onUp)
    bar.addEventListener('pointercancel', onUp)
  }

  const openWithSystemDefaultFallback = async () => {
    try {
      if (playback.localFilePath) {
        await bridge.openMedia('', playback.localFilePath, playback.extension || '.mp4', false)
      } else {
        await bridge.openMedia('', playback.url, playback.extension || '.mp4', true)
      }
      onClose()
    } catch (reason) {
      onPlayerError(reason instanceof Error ? reason.message : '未能唤起系统默认播放器。')
    }
  }

  const formatVideoError = (video: HTMLVideoElement | null) => {
    const code = video?.error?.code
    if (code === 1) return '视频加载被中止，请点击重试。'
    if (code === 2) return '网络或连接中断，请检查网络后点击重试。'
    if (code === 3 || code === 4) {
      return clientCapabilities().isDesktop
        ? '内置播放器暂不支持此视频编码/封装格式，可点击右侧「系统播放器打开」或在设置中指定外部播放器。'
        : '当前浏览器不支持此视频编码或封装格式，可使用「新窗口」或复制直链调用外部播放器。'
    }
    return '视频播放中断，请点击重试或改用外部播放器。'
  }

  const playedPercent = duration > 0 ? Math.min(100, Math.max(0, (currentTime / duration) * 100)) : 0
  const showOverlay = !controlsIdle || paused || scrubbing || speedMenuOpen || Boolean(playerError)

  return (
    <Box
      ref={containerRef}
      data-testid="cinema-player"
      onMouseMove={bumpIdle}
      onMouseEnter={bumpIdle}
      onClick={handleStageClick}
      onDoubleClick={handleStageDoubleClick}
      onWheel={(event) => {
        event.preventDefault()
        event.stopPropagation()
        const currentPercent = videoRef.current ? Math.round(videoRef.current.volume * 100) : volume
        setVolumePercent(currentPercent + (event.deltaY < 0 ? 5 : -5), true)
      }}
      sx={isFullscreen
        ? {
            position: 'fixed',
            inset: 0,
            width: '100vw',
            height: '100vh',
            zIndex: 1800,
            bgcolor: '#000',
            color: '#fff',
            overflow: 'hidden',
            cursor: showOverlay ? 'default' : 'none',
            userSelect: 'none',
          }
        : {
            position: 'fixed',
            left: rect.x,
            top: rect.y,
            width: rect.width,
            height: rect.height,
            zIndex: pinned ? 1600 : 1200,
            borderRadius: '12px',
            bgcolor: '#000',
            color: '#fff',
            overflow: 'hidden',
            boxShadow: '0 26px 72px rgba(0, 0, 0, 0.58), 0 0 0 1px rgba(255, 255, 255, 0.16)',
            cursor: showOverlay ? 'default' : 'none',
            userSelect: 'none',
          }}
    >
      <video
        ref={videoRef}
        key={playback.url}
        crossOrigin="anonymous"
        src={playback.url}
        preload="metadata"
        autoPlay
        playsInline
        onPlay={() => {
          setPaused(false)
          onPlaybackStarted()
        }}
        onPause={() => {
          setPaused(true)
          if (videoRef.current && Number.isFinite(videoRef.current.currentTime)) {
            onSavePosition(videoRef.current.currentTime)
          }
        }}
        onVolumeChange={(event) => {
          const v = event.currentTarget
          setMuted(v.muted)
          setVolume(Math.round(v.volume * 100))
        }}
        onLoadedMetadata={(event) => {
          const video = event.currentTarget
          if (video.videoWidth > 0 && video.videoHeight > 0) {
            setVideoAspect(video.videoWidth / video.videoHeight)
          }
          const activeRate = playbackSettingsRef.current.playbackRate || 1
          const activeVol = playbackSettingsRef.current.rememberVolume ? playbackSettingsRef.current.volume : 1
          const activeMute = playbackSettingsRef.current.defaultMuted
          video.playbackRate = activeRate
          video.volume = activeVol
          video.muted = activeMute
          setPlaybackRate(activeRate)
          setVolume(Math.round(activeVol * 100))
          setMuted(activeMute)
          if (Number.isFinite(video.duration)) setDuration(video.duration)
          if (!playback.isMultiFile && playbackSettingsRef.current.rememberProgress && resumePosition > 0 && video.duration > 0) {
            const restored = Math.min(resumePosition, Math.max(0, video.duration - 1))
            video.currentTime = restored
            setCurrentTime(restored)
          }
        }}
        onTimeUpdate={(event) => {
          const video = event.currentTarget
          setCurrentTime(video.currentTime)
          if (Number.isFinite(video.duration) && video.duration > 0) {
            setDuration(video.duration)
            if (video.buffered.length > 0) {
              const end = video.buffered.end(video.buffered.length - 1)
              setBufferedPercent(Math.min(100, Math.max(0, (end / video.duration) * 100)))
            }
          }
          if (Date.now() - lastPositionSaveRef.current > 10_000) {
            lastPositionSaveRef.current = Date.now()
            onSavePosition(video.currentTime)
          }
        }}
        onProgress={(event) => {
          const video = event.currentTarget
          if (Number.isFinite(video.duration) && video.duration > 0 && video.buffered.length > 0) {
            const end = video.buffered.end(video.buffered.length - 1)
            setBufferedPercent(Math.min(100, Math.max(0, (end / video.duration) * 100)))
          }
        }}
        onError={(event) => onPlayerError(formatVideoError(event.currentTarget))}
        onEnded={onEnded}
        style={{
          width: '100%',
          height: '100%',
          display: 'block',
          objectFit: isFullscreen ? 'contain' : 'cover',
          background: '#000',
        }}
      />

      {/* Ultra-light semi-transparent top bar floating directly over video */}
      <Box
        data-player-ui="true"
        onPointerDown={handleTopDragPointerDown}
        sx={{
          position: 'absolute',
          top: 0,
          left: 0,
          right: 0,
          height: 48,
          px: 1.75,
          pt: 1,
          pb: 1.25,
          background: 'linear-gradient(180deg, rgba(0, 0, 0, 0.44) 0%, rgba(0, 0, 0, 0.14) 68%, transparent 100%)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: 1.25,
          cursor: isFullscreen ? 'default' : 'move',
          zIndex: 5,
          opacity: showOverlay ? 1 : 0,
          transform: showOverlay ? 'translateY(0)' : 'translateY(-6px)',
          pointerEvents: showOverlay ? 'auto' : 'none',
          transition: 'opacity .22s ease, transform .22s ease',
        }}
      >
        <Box sx={{ display: 'flex', alignItems: 'center', gap: 1, minWidth: 0, textShadow: '0 1px 4px rgba(0,0,0,0.72)' }}>
          <LocalMoviesRoundedIcon sx={{ fontSize: 17, color: 'rgba(255,255,255,0.92)', flexShrink: 0 }} />
          <Typography noWrap sx={{ fontWeight: 650, fontSize: 13, letterSpacing: '0.2px' }}>
            {playback.displayName}
          </Typography>
          {queueLength > 1 && (
            <Box
              sx={{
                fontSize: 10.5,
                fontWeight: 700,
                color: 'rgba(255,255,255,0.92)',
                px: 0.9,
                py: 0.15,
                borderRadius: 999,
                bgcolor: 'rgba(255,255,255,0.16)',
                flexShrink: 0,
              }}
            >
              {`第 ${queueIndex + 1} / ${queueLength} 段`}
            </Box>
          )}
        </Box>

        <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.4, flexShrink: 0 }}>
          <ButtonBase
            title={pinned ? '取消置顶' : '置顶窗口'}
            aria-label={pinned ? '取消置顶' : '置顶窗口'}
            aria-pressed={pinned}
            onClick={(e) => {
              e.stopPropagation()
              const nextPinned = onTogglePin()
              showHud(nextPinned ? '已置顶播放窗' : '已取消置顶')
            }}
            sx={{
              width: 28,
              height: 28,
              borderRadius: '7px',
              color: pinned ? '#60a5fa' : 'rgba(255,255,255,0.92)',
              bgcolor: pinned ? 'rgba(46,134,255,0.28)' : 'transparent',
              '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
            }}
          >
            <PushPinRoundedIcon sx={{ fontSize: 16, transform: pinned ? 'none' : 'rotate(45deg)' }} />
          </ButtonBase>

          <ButtonBase
            title="播放器设置"
            aria-label="播放器设置"
            onClick={(e) => {
              e.stopPropagation()
              onOpenSettings()
            }}
            sx={{
              width: 28,
              height: 28,
              borderRadius: '7px',
              color: 'rgba(255,255,255,0.92)',
              '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
            }}
          >
            <SettingsRoundedIcon sx={{ fontSize: 16 }} />
          </ButtonBase>

          <ButtonBase
            title="关闭播放器 (Esc)"
            aria-label="关闭播放器"
            onClick={(e) => {
              e.stopPropagation()
              onClose()
            }}
            sx={{
              width: 28,
              height: 28,
              borderRadius: '7px',
              color: 'rgba(255,255,255,0.92)',
              '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
            }}
          >
            <CloseRoundedIcon sx={{ fontSize: 17 }} />
          </ButtonBase>
        </Box>
      </Box>

      {/* Center play badge when paused */}
      <Box
        sx={{
          position: 'absolute',
          left: '50%',
          top: '50%',
          transform: paused && !playerError ? 'translate(-50%, -50%) scale(1)' : 'translate(-50%, -50%) scale(0.92)',
          width: 60,
          height: 60,
          borderRadius: '50%',
          border: '1px solid rgba(255,255,255,0.26)',
          bgcolor: 'rgba(10, 14, 22, 0.5)',
          backdropFilter: 'blur(10px)',
          display: 'grid',
          placeItems: 'center',
          color: '#fff',
          opacity: paused && !playerError ? 1 : 0,
          pointerEvents: 'none',
          transition: 'opacity .18s ease, transform .18s ease',
          zIndex: 3,
        }}
      >
        <PlayArrowRoundedIcon sx={{ fontSize: 32, ml: 0.35 }} />
      </Box>

      {/* HUD feedback pill */}
      <Box
        sx={{
          position: 'absolute',
          top: 50,
          left: '50%',
          transform: hud.visible ? 'translateX(-50%) translateY(0)' : 'translateX(-50%) translateY(-6px)',
          zIndex: 9,
          pointerEvents: 'none',
          opacity: hud.visible ? 1 : 0,
          display: 'flex',
          alignItems: 'center',
          gap: 1.1,
          px: 1.75,
          py: 0.75,
          borderRadius: 999,
          bgcolor: 'rgba(12, 16, 24, 0.74)',
          backdropFilter: 'blur(14px)',
          border: '1px solid rgba(255, 255, 255, 0.18)',
          fontSize: 12.5,
          fontWeight: 750,
          color: '#fff',
          boxShadow: '0 10px 26px rgba(0,0,0,0.38)',
          transition: 'opacity .16s ease, transform .16s ease',
          whiteSpace: 'nowrap',
        }}
      >
        <span>{hud.text}</span>
        {typeof hud.percent === 'number' && (
          <Box sx={{ width: 76, height: 4.5, borderRadius: 999, bgcolor: 'rgba(255,255,255,0.22)', overflow: 'hidden' }}>
            <Box sx={{ width: `${Math.max(0, Math.min(100, hud.percent))}%`, height: '100%', bgcolor: '#2e86ff', borderRadius: 999 }} />
          </Box>
        )}
      </Box>

      {/* Shutter flash */}
      {flashTick > 0 && (
        <Box
          key={flashTick}
          sx={{
            position: 'absolute',
            inset: 0,
            bgcolor: '#fff',
            pointerEvents: 'none',
            zIndex: 10,
            '@keyframes lmmShutterFlash': {
              '0%': { opacity: 0.44 },
              '100%': { opacity: 0 },
            },
            animation: 'lmmShutterFlash .25s ease-out forwards',
          }}
        />
      )}

      {/* Top-right screenshot preview toast */}
      <Box
        sx={{
          position: 'absolute',
          top: 46,
          right: 14,
          zIndex: 11,
          display: 'flex',
          alignItems: 'center',
          gap: 1.1,
          p: '6px 10px 6px 6px',
          borderRadius: '10px',
          bgcolor: 'rgba(13, 18, 28, 0.86)',
          backdropFilter: 'blur(14px)',
          border: '1px solid rgba(255, 255, 255, 0.18)',
          boxShadow: '0 12px 28px rgba(0,0,0,0.42)',
          opacity: shotToast.visible ? 1 : 0,
          transform: shotToast.visible ? 'translateY(0) scale(1)' : 'translateY(-8px) scale(0.96)',
          pointerEvents: 'none',
          transition: 'all .22s ease',
        }}
      >
        {shotToast.previewUrl && (
          <img
            src={shotToast.previewUrl}
            alt="截图预览"
            style={{ width: 56, height: 32, objectFit: 'cover', borderRadius: 6, border: '1px solid rgba(255,255,255,0.22)' }}
          />
        )}
        <Box>
          <Typography sx={{ fontSize: 12, fontWeight: 750, color: '#fff', lineHeight: 1.3 }}>已存入影片截图并置顶</Typography>
          <Typography sx={{ fontSize: 10.5, fontWeight: 650, color: '#54e38e', lineHeight: 1.3 }}>已锁定 · 重截不会覆盖</Typography>
        </Box>
      </Box>

      {/* Inline playback error overlay */}
      {playerError && (
        <Box
          data-player-ui="true"
          onClick={(e) => e.stopPropagation()}
          sx={{ position: 'absolute', left: 14, right: 14, top: 54, zIndex: 12 }}
        >
          <Alert
            severity="warning"
            onClose={() => onPlayerError('')}
            action={
              <Box sx={{ display: 'flex', gap: 0.5, flexWrap: 'wrap' }}>
                <Button
                  color="inherit"
                  size="small"
                  onClick={() => {
                    onPlayerError('')
                    if (videoRef.current) {
                      videoRef.current.load()
                      void videoRef.current.play().catch(() => undefined)
                    }
                  }}
                >
                  重试
                </Button>
                {clientCapabilities().isDesktop ? (
                  <Button color="inherit" size="small" onClick={() => void openWithSystemDefaultFallback()}>
                    系统播放器打开
                  </Button>
                ) : (
                  <Button color="inherit" size="small" onClick={() => launchExternalWebPlayer('native', playback.url)}>
                    新窗口
                  </Button>
                )}
              </Box>
            }
          >
            {playerError}
          </Alert>
        </Box>
      )}

      {/* Ultra-light semi-transparent bottom bar floating directly over video */}
      <Box
        data-player-ui="true"
        onClick={(e) => e.stopPropagation()}
        sx={{
          position: 'absolute',
          left: 0,
          right: 0,
          bottom: 0,
          zIndex: 5,
          px: 1.75,
          pt: 2.25,
          pb: 1,
          background: 'linear-gradient(0deg, rgba(0, 0, 0, 0.56) 0%, rgba(0, 0, 0, 0.18) 65%, transparent 100%)',
          display: 'flex',
          flexDirection: 'column',
          gap: 0.25,
          opacity: showOverlay ? 1 : 0,
          transform: showOverlay ? 'translateY(0)' : 'translateY(8px)',
          pointerEvents: showOverlay ? 'auto' : 'none',
          transition: 'opacity .22s ease, transform .22s ease',
        }}
      >
        <Box
          ref={progressRef}
          onPointerDown={handleProgressPointerDown}
          onMouseMove={(event) => {
            if (!progressRef.current || duration <= 0) return
            const bounds = progressRef.current.getBoundingClientRect()
            const ratio = Math.max(0, Math.min(1, (event.clientX - bounds.left) / Math.max(1, bounds.width)))
            setHoverSeek({ leftPercent: ratio * 100, timeLabel: formatMediaTime(ratio * duration) })
          }}
          onMouseLeave={() => setHoverSeek(null)}
          sx={{
            position: 'relative',
            width: '100%',
            height: 15,
            display: 'flex',
            alignItems: 'center',
            cursor: 'pointer',
            '&:hover .lmm-progress-track': { height: 5.5 },
            '&:hover .lmm-progress-thumb': { transform: 'translateY(-50%) scale(1.15)' },
          }}
        >
          {hoverSeek && (
            <Box
              sx={{
                position: 'absolute',
                bottom: 20,
                left: `${hoverSeek.leftPercent}%`,
                transform: 'translateX(-50%)',
                px: 0.9,
                py: 0.25,
                borderRadius: '6px',
                bgcolor: 'rgba(12, 16, 24, 0.92)',
                border: '1px solid rgba(255,255,255,0.16)',
                color: '#fff',
                fontSize: 11,
                fontWeight: 700,
                fontFamily: 'ui-monospace, monospace',
                pointerEvents: 'none',
              }}
            >
              {hoverSeek.timeLabel}
            </Box>
          )}
          <Box
            className="lmm-progress-track"
            sx={{
              position: 'relative',
              width: '100%',
              height: 3,
              borderRadius: 999,
              bgcolor: 'rgba(255,255,255,0.28)',
              transition: 'height .14s ease',
              overflow: 'visible',
            }}
          >
            <Box
              sx={{
                position: 'absolute',
                inset: '0 auto 0 0',
                width: `${bufferedPercent}%`,
                borderRadius: 999,
                bgcolor: 'rgba(255,255,255,0.32)',
              }}
            />
            <Box
              sx={{
                position: 'relative',
                height: '100%',
                width: `${playedPercent}%`,
                borderRadius: 999,
                background: 'linear-gradient(90deg, #2e86ff, #60a5fa)',
              }}
            >
              <Box
                className="lmm-progress-thumb"
                sx={{
                  position: 'absolute',
                  right: -5.5,
                  top: '50%',
                  transform: 'translateY(-50%) scale(0.9)',
                  width: 11,
                  height: 11,
                  borderRadius: '50%',
                  bgcolor: '#fff',
                  boxShadow: '0 0 8px rgba(46,134,255,0.9)',
                  transition: 'transform .14s ease',
                }}
              />
            </Box>
          </Box>
        </Box>

        <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1 }}>
          {/* Bottom-left: Play/Pause (+ Prev/Next if multi-part) + Timestamp */}
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.35, minWidth: 0 }}>
            <ButtonBase
              title="播放 / 暂停 (Space)"
              aria-label="播放 / 暂停"
              onClick={togglePlay}
              sx={{
                height: 28,
                minWidth: 28,
                px: 0.75,
                borderRadius: '7px',
                color: 'rgba(255,255,255,0.95)',
                '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
              }}
            >
              {paused ? <PlayArrowRoundedIcon sx={{ fontSize: 19 }} /> : <PauseRoundedIcon sx={{ fontSize: 19 }} />}
            </ButtonBase>

            {queueLength > 1 && (
              <>
                <ButtonBase
                  disabled={!hasPrevInQueue}
                  title="上一段"
                  aria-label="上一段"
                  onClick={() => onPlayQueueOffset(-1)}
                  sx={{
                    height: 28,
                    minWidth: 26,
                    borderRadius: '7px',
                    color: hasPrevInQueue ? 'rgba(255,255,255,0.92)' : 'rgba(255,255,255,0.35)',
                    '&:hover': hasPrevInQueue ? { bgcolor: 'rgba(255,255,255,0.18)' } : {},
                  }}
                >
                  <SkipPreviousRoundedIcon sx={{ fontSize: 18 }} />
                </ButtonBase>
                <ButtonBase
                  disabled={!hasNextInQueue}
                  title="下一段"
                  aria-label="下一段"
                  onClick={() => onPlayQueueOffset(1)}
                  sx={{
                    height: 28,
                    minWidth: 26,
                    borderRadius: '7px',
                    color: hasNextInQueue ? 'rgba(255,255,255,0.92)' : 'rgba(255,255,255,0.35)',
                    '&:hover': hasNextInQueue ? { bgcolor: 'rgba(255,255,255,0.18)' } : {},
                  }}
                >
                  <SkipNextRoundedIcon sx={{ fontSize: 18 }} />
                </ButtonBase>
              </>
            )}

            <Typography
              sx={{
                ml: 0.5,
                fontSize: 12,
                fontFamily: 'ui-monospace, monospace',
                color: 'rgba(255,255,255,0.92)',
                whiteSpace: 'nowrap',
                textShadow: '0 1px 3px rgba(0,0,0,0.72)',
              }}
            >
              {`${formatMediaTime(currentTime)} / ${formatMediaTime(duration)}`}
            </Typography>
          </Box>

          {/* Bottom-right: Screenshot · Speed · Volume · Fullscreen */}
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.4, flexShrink: 0 }}>
            <ButtonBase
              disabled={capturingShot}
              title="一键截图并置顶锁定 (S)"
              aria-label="截图"
              onClick={() => void captureScreenshot()}
              sx={{
                height: 28,
                px: 0.85,
                gap: 0.5,
                borderRadius: '7px',
                fontSize: 12,
                fontWeight: 700,
                color: 'rgba(255,255,255,0.95)',
                textShadow: '0 1px 3px rgba(0,0,0,0.65)',
                '&:hover': { bgcolor: 'rgba(46, 134, 255, 0.34)', color: '#fff' },
              }}
            >
              {capturingShot ? (
                <CircularProgress size={14} color="inherit" />
              ) : (
                <CameraAltRoundedIcon sx={{ fontSize: 16 }} />
              )}
              <span>截图</span>
            </ButtonBase>

            <Box sx={{ position: 'relative' }}>
              <ButtonBase
                title="切换播放倍速"
                aria-label="切换播放倍速"
                onClick={(e) => {
                  e.stopPropagation()
                  setSpeedMenuOpen(open => !open)
                }}
                sx={{
                  height: 28,
                  minWidth: 34,
                  px: 0.75,
                  borderRadius: '7px',
                  fontSize: 12,
                  fontWeight: 750,
                  color: 'rgba(255,255,255,0.95)',
                  textShadow: '0 1px 3px rgba(0,0,0,0.65)',
                  '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
                }}
              >
                {`${playbackRate}x`}
              </ButtonBase>

              {speedMenuOpen && (
                <Box
                  onClick={(e) => e.stopPropagation()}
                  sx={{
                    position: 'absolute',
                    bottom: 34,
                    right: 0,
                    zIndex: 12,
                    p: 0.5,
                    borderRadius: '9px',
                    bgcolor: 'rgba(14, 19, 30, 0.92)',
                    backdropFilter: 'blur(14px)',
                    border: '1px solid rgba(255,255,255,0.16)',
                    display: 'flex',
                    flexDirection: 'column',
                    minWidth: 66,
                    boxShadow: '0 12px 28px rgba(0,0,0,0.45)',
                  }}
                >
                  {PLAYBACK_RATES.map(rate => {
                    const active = Math.abs(playbackRate - rate) < 0.01
                    return (
                      <ButtonBase
                        key={rate}
                        onClick={() => selectPlaybackRate(rate)}
                        sx={{
                          px: 1.25,
                          py: 0.65,
                          borderRadius: '6px',
                          fontSize: 12,
                          fontWeight: 700,
                          color: active ? '#fff' : 'rgba(255,255,255,0.88)',
                          bgcolor: active ? '#2e86ff' : 'transparent',
                          '&:hover': active ? {} : { bgcolor: 'rgba(255,255,255,0.14)' },
                        }}
                      >
                        {`${rate}x`}
                      </ButtonBase>
                    )
                  })}
                </Box>
              )}
            </Box>

            <Box
              sx={{
                display: 'flex',
                alignItems: 'center',
                gap: 0.5,
                '&:hover .lmm-vol-slider-wrap': { width: 66 },
              }}
            >
              <ButtonBase
                title="静音 (M) · ↑↓ / 滚轮调音量"
                aria-label="静音"
                onClick={toggleMute}
                sx={{
                  height: 28,
                  minWidth: 28,
                  px: 0.5,
                  borderRadius: '7px',
                  color: 'rgba(255,255,255,0.95)',
                  '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
                }}
              >
                {muted || volume === 0 ? <VolumeOffRoundedIcon sx={{ fontSize: 18 }} /> : <VolumeUpRoundedIcon sx={{ fontSize: 18 }} />}
              </ButtonBase>
              <Box
                className="lmm-vol-slider-wrap"
                sx={{
                  width: 0,
                  overflow: 'hidden',
                  display: 'flex',
                  alignItems: 'center',
                  transition: 'width .18s ease',
                }}
              >
                <input
                  type="range"
                  aria-label="音量滑块"
                  min={0}
                  max={100}
                  value={muted ? 0 : volume}
                  onChange={(e) => setVolumePercent(Number(e.target.value), true)}
                  style={{ width: 62, height: 4, accentColor: '#2e86ff', cursor: 'pointer' }}
                />
              </Box>
            </Box>

            <ButtonBase
              title="全屏 (F)"
              aria-label="全屏"
              onClick={toggleFullscreen}
              sx={{
                height: 28,
                minWidth: 28,
                px: 0.6,
                borderRadius: '7px',
                color: 'rgba(255,255,255,0.95)',
                '&:hover': { bgcolor: 'rgba(255,255,255,0.18)', color: '#fff' },
              }}
            >
              {isFullscreen ? <FullscreenExitRoundedIcon sx={{ fontSize: 19 }} /> : <FullscreenRoundedIcon sx={{ fontSize: 19 }} />}
            </ButtonBase>
          </Box>
        </Box>
      </Box>

      {/* Bottom-right aspect-locked resize corner */}
      {!isFullscreen && (
        <Box
          data-player-ui="true"
          title="拖拽等比调整窗口大小"
          onPointerDown={handleResizePointerDown}
          sx={{
            position: 'absolute',
            right: 0,
            bottom: 0,
            width: 16,
            height: 16,
            cursor: 'nwse-resize',
            zIndex: 8,
            opacity: showOverlay ? 0.78 : 0,
            transition: 'opacity .15s ease',
            '&::after': {
              content: '""',
              position: 'absolute',
              right: 4,
              bottom: 4,
              width: 7,
              height: 7,
              borderRight: '2px solid rgba(255,255,255,0.65)',
              borderBottom: '2px solid rgba(255,255,255,0.65)',
              borderRadius: '0 0 2px 0',
            },
          }}
        />
      )}
    </Box>
  )
}
