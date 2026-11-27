import { useMediaQuery } from '@mui/material'

export const MOBILE_MEDIA_QUERY =
  '(max-width:899.95px), (pointer: coarse) and (max-height:540px), (orientation: landscape) and (max-height:540px) and (max-width:1024px)'

export const MOBILE_LANDSCAPE_MEDIA_QUERY =
  '(orientation: landscape) and (max-height:540px) and (max-width:1024px)'

export function useMobileLayout() {
  const isMobile = useMediaQuery(MOBILE_MEDIA_QUERY)
  const isMobileLandscape = useMediaQuery(MOBILE_LANDSCAPE_MEDIA_QUERY)
  return { isMobile, isMobileLandscape }
}
