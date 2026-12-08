export const BACK_TO_TOP_THRESHOLD = 600

const BACK_TO_TOP_ROUTES = new Set<string>([
  '/smart-organization',
  '/tasks',
  '/organizer',
  '/data-center',
  '/settings',
])

export function isBackToTopRoute(pathname: string): boolean {
  const normalized = pathname.replace(/\/+$/, '') || '/'
  return BACK_TO_TOP_ROUTES.has(normalized)
}

export function shouldShowBackToTop(pathname: string, scrollTop: number): boolean {
  return isBackToTopRoute(pathname) && Number.isFinite(scrollTop) && scrollTop > BACK_TO_TOP_THRESHOLD
}
