import Hls from 'hls.js'

export interface AttachMediaSourceOptions {
  src: string
  isHls: boolean
  startPosition?: number
  onReady?: () => void
  onFatalError?: (message: string) => void
}

export function attachMediaSource(
  video: HTMLVideoElement,
  options: AttachMediaSourceOptions,
): () => void {
  const { src, isHls, startPosition, onReady, onFatalError } = options
  if (!src) return () => undefined

  if (isHls) {
    if (Hls.isSupported()) {
      let networkRetries = 0
      let mediaRetries = 0
      const hls = new Hls({
        enableWorker: false,
        lowLatencyMode: false,
        startFragPrefetch: true,
        maxBufferLength: 24,
        maxMaxBufferLength: 60,
        backBufferLength: 30,
        startPosition: typeof startPosition === 'number' && Number.isFinite(startPosition) && startPosition > 0 ? startPosition : -1,
        fragLoadingTimeOut: 45_000,
        manifestLoadingTimeOut: 30_000,
      })

      hls.on(Hls.Events.MANIFEST_PARSED, () => {
        onReady?.()
      })

      hls.on(Hls.Events.ERROR, (_event, data) => {
        if (!data.fatal) return
        if (data.type === Hls.ErrorTypes.NETWORK_ERROR && networkRetries < 2) {
          networkRetries += 1
          hls.startLoad()
          return
        }
        if (data.type === Hls.ErrorTypes.MEDIA_ERROR && mediaRetries < 1) {
          mediaRetries += 1
          hls.recoverMediaError()
          return
        }
        hls.destroy()
        const detail = typeof data.details === 'string' ? `（${data.details}）` : ''
        onFatalError?.(`兼容切片流加载失败${detail}，可尝试重试或使用外部播放器打开。`)
      })

      hls.loadSource(src)
      hls.attachMedia(video)
      return () => {
        hls.destroy()
      }
    }

    if (video.canPlayType('application/vnd.apple.mpegurl')) {
      video.src = src
      if (typeof startPosition === 'number' && Number.isFinite(startPosition) && startPosition > 0) {
        const applyStart = () => {
          if (video.duration > 0) {
            video.currentTime = Math.min(startPosition, Math.max(0, video.duration - 1))
          }
        }
        video.addEventListener('loadedmetadata', applyStart, { once: true })
        onReady?.()
        return () => {
          video.removeEventListener('loadedmetadata', applyStart)
          try {
            video.pause()
            video.removeAttribute('src')
            video.load()
          } catch {
            // ignore cleanup errors
          }
        }
      }
      onReady?.()
      return () => {
        try {
          video.pause()
          video.removeAttribute('src')
          video.load()
        } catch {
          // ignore cleanup errors
        }
      }
    }
  }

  video.src = src
  onReady?.()
  return () => {
    try {
      video.pause()
      video.removeAttribute('src')
      video.load()
    } catch {
      // ignore cleanup errors
    }
  }
}
