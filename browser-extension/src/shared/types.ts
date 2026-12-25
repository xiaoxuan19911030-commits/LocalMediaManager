export type CardVisualMode = 'scrim'

export type SupportedCookieSiteKey = 'javbus' | 'javdb' | 'javlibrary' | 'dmm' | 'fc2'

export interface ExtensionConfig {
  serverUrl: string
  token: string
  javbusDomains: string[]
  cardVisualMode: CardVisualMode
  hideOwned: boolean
  hideDeleted: boolean
  showEditionBadges: boolean
  showFloatingBar: boolean
  floatingBarCollapsed: boolean
}

export interface CodeCheckItem {
  inputCode: string
  normalizedCode: string
  status: 'owned' | 'deleted' | 'not_owned'
  movieId?: number | null
  rating?: number | null
  title?: string | null
  actors?: string | null
  deletedAt?: string | null
  lastRating?: number | null
  reason?: string | null
  libraryName?: string | null
  hasSubtitle?: boolean
  isUncensored?: boolean
  is4k?: boolean
}

export interface CodeCheckResponse {
  items: CodeCheckItem[]
  ownedCount: number
  deletedCount: number
  notOwnedCount: number
}

export interface ExtensionPingResponse {
  ok: boolean
  product: string
  version: string
  devTag: string
  movieCount: number
  deletedCount: number
  javBusBaseUrl: string
  javBusMirrorUrls: string[]
  amaneConfigured: boolean
}

export interface SyncSiteCookieResponse {
  saved: boolean
  siteKey: SupportedCookieSiteKey
  siteLabel: string
  cookieLength: number
  syncedToAmane: boolean
  message: string
}

export interface PairPayload {
  serverUrl: string
  token: string
  javBusBaseUrl?: string
  javBusMirrorUrls?: string[]
}

export type RuntimeRequest =
  | { type: 'GET_CONFIG' }
  | { type: 'SAVE_CONFIG'; patch: Partial<ExtensionConfig> }
  | { type: 'PAIR_WITH_LMM'; payload: PairPayload }
  | { type: 'PING_LMM'; serverUrl?: string; token?: string }
  | { type: 'CHECK_CODES'; codes: string[]; bypassCache?: boolean }
  | { type: 'ADD_DELETED_HISTORY'; payload: { code: string; title?: string; actors?: string; reason?: string } }
  | { type: 'SYNC_SITE_COOKIE'; siteKey: SupportedCookieSiteKey; tabUrl: string }
  | { type: 'ADD_JAVBUS_DOMAIN'; domain: string }
  | { type: 'OPEN_LMM_MOVIE'; movieId?: number | null; code?: string }
  | { type: 'CLEAR_CACHE' }
