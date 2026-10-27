import { Avatar, type AvatarProps } from '@mui/material'
import { useResolvedImageResource } from '@/services/imageResources'
import { normalizeWebAssetUrl } from '@/services/clientPlatform'

export function ResourceAvatar({ src, ...props }: AvatarProps) {
  const resolved = useResolvedImageResource(normalizeWebAssetUrl(typeof src === 'string' ? src : undefined))
  return <Avatar {...props} src={resolved.url} onError={() => { void resolved.retryOnce() }}/>
}
