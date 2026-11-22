export function getMainScrollContainer(): HTMLElement | null {
  return typeof document === 'undefined' ? null : document.querySelector<HTMLElement>('main')
}

export function getMainScrollTop(): number {
  const main = getMainScrollContainer()
  return main ? main.scrollTop : (typeof window === 'undefined' ? 0 : window.scrollY)
}

export function scrollMainTo(top: number, behavior: ScrollBehavior = 'auto'): void {
  const main = getMainScrollContainer()
  if (main) {
    main.scrollTo({ top, behavior })
  } else if (typeof window !== 'undefined') {
    window.scrollTo({ top, behavior })
  }
}
