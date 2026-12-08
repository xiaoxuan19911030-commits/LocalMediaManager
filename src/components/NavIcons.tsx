import type { CSSProperties } from 'react'

type NavIconProps = {
  size?: number
  style?: CSSProperties
}

export function NavHomeIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-home-roof" x1="3" y1="3" x2="21" y2="12" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#FB7185" />
          <stop offset="100%" stopColor="#EF4444" />
        </linearGradient>
        <linearGradient id="lmm-nav-home-wall" x1="5" y1="10" x2="19" y2="21" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#FFF7ED" />
          <stop offset="100%" stopColor="#FED7AA" />
        </linearGradient>
      </defs>
      <path d="M5.5 11.5L12 6l6.5 5.5v8a1.5 1.5 0 0 1-1.5 1.5H7a1.5 1.5 0 0 1-1.5-1.5v-8z" fill="url(#lmm-nav-home-wall)" />
      <path d="M3.5 12L12 4.5 20.5 12" stroke="url(#lmm-nav-home-roof)" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" />
      <rect x="10.2" y="14.2" width="3.6" height="6.8" rx="1" fill="#3B82F6" />
      <rect x="7.3" y="13.5" width="2.2" height="2.4" rx="0.5" fill="#38BDF8" />
      <path d="M4.5 21h15" stroke="#22C55E" strokeWidth="1.8" strokeLinecap="round" />
    </svg>
  )
}

export function NavMoviesIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-movies-frame" x1="3" y1="4" x2="21" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#6366F1" />
          <stop offset="100%" stopColor="#38BDF8" />
        </linearGradient>
      </defs>
      <rect x="2.5" y="4.5" width="19" height="15" rx="3" fill="url(#lmm-nav-movies-frame)" />
      <rect x="6.5" y="7" width="11" height="10" rx="1.6" fill="#E0F2FE" fillOpacity="0.92" />
      <path d="M10.5 9.8l4.4 2.2-4.4 2.2V9.8z" fill="#2563EB" />
      <circle cx="4.5" cy="8" r="0.9" fill="#E0E7FF" />
      <circle cx="4.5" cy="12" r="0.9" fill="#E0E7FF" />
      <circle cx="4.5" cy="16" r="0.9" fill="#E0E7FF" />
      <circle cx="19.5" cy="8" r="0.9" fill="#E0E7FF" />
      <circle cx="19.5" cy="12" r="0.9" fill="#E0E7FF" />
      <circle cx="19.5" cy="16" r="0.9" fill="#E0E7FF" />
    </svg>
  )
}

export function NavLibrariesIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-folder-back" x1="3" y1="4" x2="18" y2="12" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#F59E0B" />
          <stop offset="100%" stopColor="#D97706" />
        </linearGradient>
        <linearGradient id="lmm-nav-folder-front" x1="3" y1="8" x2="21" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#FDE047" />
          <stop offset="100%" stopColor="#F59E0B" />
        </linearGradient>
      </defs>
      <path d="M3 7a2.5 2.5 0 0 1 2.5-2.5h4.1c.6 0 1.2.28 1.6.75L12.6 7h5.9A2.5 2.5 0 0 1 21 9.5v2H3V7z" fill="url(#lmm-nav-folder-back)" />
      <rect x="2.5" y="8.5" width="19" height="11.5" rx="2.6" fill="url(#lmm-nav-folder-front)" />
      <path d="M6.5 12h11" stroke="#FFFBEB" strokeOpacity="0.65" strokeWidth="1.4" strokeLinecap="round" />
    </svg>
  )
}

export function NavActorsIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-actors-main" x1="4" y1="5" x2="16" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#C084FC" />
          <stop offset="100%" stopColor="#7C3AED" />
        </linearGradient>
        <linearGradient id="lmm-nav-actors-sub" x1="12" y1="6" x2="22" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#A78BFA" />
          <stop offset="100%" stopColor="#6D28D9" />
        </linearGradient>
      </defs>
      <circle cx="16.2" cy="9.2" r="2.6" fill="url(#lmm-nav-actors-sub)" />
      <path d="M13 18.5c.3-2.5 2-4 4.3-4 2 0 3.5 1.3 3.7 4H13z" fill="url(#lmm-nav-actors-sub)" />
      <circle cx="9.2" cy="8.5" r="3.2" fill="url(#lmm-nav-actors-main)" />
      <path d="M3.2 19.2c.4-3.3 2.7-5.2 6-5.2s5.6 1.9 6 5.2H3.2z" fill="url(#lmm-nav-actors-main)" />
    </svg>
  )
}

export function NavTagsIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-tag" x1="3" y1="3" x2="21" y2="21" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#FDE68A" />
          <stop offset="55%" stopColor="#FBBF24" />
          <stop offset="100%" stopColor="#F59E0B" />
        </linearGradient>
      </defs>
      <path d="M11.6 3.6H18.4A2 2 0 0 1 20.4 5.6v6.8a2 2 0 0 1-.59 1.41l-7.6 7.6a2 2 0 0 1-2.83 0l-6.8-6.8a2 2 0 0 1 0-2.83l7.6-7.6A2 2 0 0 1 11.6 3.6z" fill="url(#lmm-nav-tag)" />
      <circle cx="16.2" cy="7.8" r="1.7" fill="#FFFBEB" stroke="#D97706" strokeWidth="1" />
    </svg>
  )
}

export function NavFavoritesIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-heart" x1="4" y1="4" x2="20" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#FB7185" />
          <stop offset="100%" stopColor="#E11D48" />
        </linearGradient>
      </defs>
      <path d="M12 20.4s-7.5-4.7-9.1-9.4C1.7 7.6 3.9 4.2 7.4 4.2c2 0 3.7 1 4.6 2.5.9-1.5 2.6-2.5 4.6-2.5 3.5 0 5.7 3.4 4.5 6.8-1.6 4.7-9.1 9.4-9.1 9.4z" fill="url(#lmm-nav-heart)" />
      <path d="M6.4 7.7c.7-.9 1.7-1.3 2.5-1.2" stroke="#FFE4E6" strokeWidth="1.5" strokeLinecap="round" opacity="0.85" />
    </svg>
  )
}

export function NavHistoryIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-clock" x1="3" y1="3" x2="21" y2="21" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#38BDF8" />
          <stop offset="100%" stopColor="#2563EB" />
        </linearGradient>
      </defs>
      <circle cx="12" cy="12" r="9" fill="url(#lmm-nav-clock)" />
      <path d="M12 7.2v5.1l3.6 2.1" stroke="#FFFFFF" strokeWidth="2.1" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  )
}

export function NavTasksIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-bolt" x1="6" y1="2" x2="18" y2="22" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#FDA4AF" />
          <stop offset="50%" stopColor="#FB7185" />
          <stop offset="100%" stopColor="#F97316" />
        </linearGradient>
      </defs>
      <path d="M13.6 2.5L5.4 13.1h5.7l-1.5 8.4 9-11.2h-5.8l.8-7.8z" fill="url(#lmm-nav-bolt)" stroke="#FB7185" strokeWidth="0.6" strokeLinejoin="round" />
    </svg>
  )
}

export function NavSettingsIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-gear" x1="4" y1="3" x2="20" y2="21" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#CBD5E1" />
          <stop offset="100%" stopColor="#64748B" />
        </linearGradient>
      </defs>
      <path d="M10.4 3.2h3.2l.6 2.2c.5.18 1 .42 1.44.71l2-.95 2.26 2.26-.95 2c.29.45.53.94.71 1.44l2.14.6v3.2l-2.14.6c-.18.5-.42 1-.71 1.44l.95 2-2.26 2.26-2-.95c-.45.29-.94.53-1.44.71l-.6 2.14h-3.2l-.6-2.14a6.8 6.8 0 0 1-1.44-.71l-2 .95-2.26-2.26.95-2a6.8 6.8 0 0 1-.71-1.44l-2.14-.6v-3.2l2.14-.6c.18-.5.42-1 .71-1.44l-.95-2L6.5 5.16l2 .95c.45-.29.94-.53 1.44-.71l.46-2.2z" fill="url(#lmm-nav-gear)" />
      <circle cx="12" cy="12" r="3.4" fill="#F8FAFC" />
      <circle cx="12" cy="12" r="1.8" fill="#94A3B8" />
    </svg>
  )
}

export function NavMoreIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-more" x1="4" y1="4" x2="20" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#A78BFA" />
          <stop offset="100%" stopColor="#6366F1" />
        </linearGradient>
      </defs>
      <rect x="4" y="4" width="7" height="7" rx="2.2" fill="url(#lmm-nav-more)" />
      <rect x="13" y="4" width="7" height="7" rx="2.2" fill="url(#lmm-nav-more)" opacity="0.82" />
      <rect x="4" y="13" width="7" height="7" rx="2.2" fill="url(#lmm-nav-more)" opacity="0.82" />
      <rect x="13" y="13" width="7" height="7" rx="2.2" fill="url(#lmm-nav-more)" />
    </svg>
  )
}

export function NavAiIcon({ size = 20, style }: NavIconProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" aria-hidden="true" style={style}>
      <defs>
        <linearGradient id="lmm-nav-ai-grad" x1="2" y1="2" x2="22" y2="22" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#3B82F6" />
          <stop offset="55%" stopColor="#8B5CF6" />
          <stop offset="100%" stopColor="#EC4899" />
        </linearGradient>
      </defs>
      <path
        d="M12 2.5l2.2 6.1L20.3 10.8l-6.1 2.2L12 19.1l-2.2-6.1-6.1-2.2 6.1-2.2L12 2.5z"
        fill="url(#lmm-nav-ai-grad)"
      />
      <path
        d="M18.5 14.7l1 2.8 2.8 1-2.8 1-1 2.8-1-2.8-2.8-1 2.8-1 1-2.8z"
        fill="url(#lmm-nav-ai-grad)"
        opacity="0.9"
      />
    </svg>
  )
}
