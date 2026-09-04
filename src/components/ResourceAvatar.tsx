import { Avatar, type AvatarProps } from '@mui/material'
import { useResolvedImageResource } from '@/services/imageResources'

export function ResourceAvatar({ src, ...props }: AvatarProps) {
  const resolved = useResolvedImageResource(typeof src === 'string' ? src : undefined)
  return <Avatar {...props} src={resolved.url} onError={() => { void resolved.retryOnce() }}/>
}
