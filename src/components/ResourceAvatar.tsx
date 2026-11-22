import { Avatar, type AvatarProps } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { peekResolvedImageResource, useResolvedImageResource } from '@/services/imageResources'
import { normalizeWebAssetUrl } from '@/services/clientPlatform'
import { observeNearViewport } from '@/services/sharedIntersectionObserver'

export function ResourceAvatar({ src, slotProps, ...props }: AvatarProps) {
  const normalized = normalizeWebAssetUrl(typeof src === 'string' ? src : undefined)
  const hostRef = useRef<HTMLDivElement | null>(null)
  const [visible, setVisible] = useState(() => Boolean(!normalized || peekResolvedImageResource(normalized)))

  useEffect(() => {
    if (visible || !normalized) return
    const el = hostRef.current
    if (!el) { setVisible(true); return }
    return observeNearViewport(el, () => setVisible(true))
  }, [normalized, visible])

  const resolved = useResolvedImageResource(visible ? normalized : undefined)
  const imgSlot = typeof slotProps?.img === 'object' && slotProps.img !== null ? slotProps.img : undefined
  return <Avatar
    ref={hostRef}
    {...props}
    src={resolved.url}
    slotProps={{
      ...slotProps,
      img: {
        ...imgSlot,
        decoding: 'async',
        loading: 'lazy',
        onError: (event) => {
          imgSlot?.onError?.(event)
          void resolved.retryOnce()
        },
      },
    }}
  />
}
