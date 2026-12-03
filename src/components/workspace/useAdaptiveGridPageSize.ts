import { useCallback, useLayoutEffect, useState } from 'react'
import { movieWallPageCapacity } from './movieWallPageCapacity'

interface AdaptiveGridOptions {
  defaultPageSize?: number
  minCardWidth?: number
  maxPageSize?: number
  estimatedCardHeight?: number
}

const cachedCapacities = new Map<string, number>()

function estimateInitialPageSize(defaultPageSize: number, minCardWidth: number, maxPageSize: number, estimatedCardHeight?: number) {
  const key = `${minCardWidth}:${maxPageSize}:${estimatedCardHeight ?? 'auto'}`
  const cached = cachedCapacities.get(key)
  if (cached) return cached
  if (typeof window === 'undefined') return defaultPageSize
  const containerWidth = Math.max(320, window.innerWidth - 268)
  const gap = 10
  const columns = Math.max(1, Math.floor((containerWidth + gap) / (minCardWidth + gap)))
  const approxCardHeight = estimatedCardHeight ?? (minCardWidth <= 160 ? 192 : 96)
  const availableHeight = Math.max(approxCardHeight, window.innerHeight - 200)
  const rows = Math.max(1, Math.ceil(availableHeight / (approxCardHeight + gap)))
  return Math.max(columns, Math.min(maxPageSize, columns * rows))
}

/** Calculates how many cards fit in the current viewport so entity pages do not leave a partial screen. */
export function useAdaptiveGridPageSize({ defaultPageSize = 48, minCardWidth = 180, maxPageSize = 96, estimatedCardHeight }: AdaptiveGridOptions = {}) {
  const [pageSize, setPageSize] = useState(() => estimateInitialPageSize(defaultPageSize, minCardWidth, maxPageSize, estimatedCardHeight))
  const [grid, setGrid] = useState<HTMLDivElement | null>(null)
  const gridRef = useCallback((node: HTMLDivElement | null) => { setGrid(node) }, [])

  useLayoutEffect(() => {
    if (!grid) return
    let timer: number | undefined
    let lastWidth = -1
    let lastViewportHeight = -1
    const nominalCardHeight = estimatedCardHeight ?? (minCardWidth <= 160 ? 192 : 96)
    const measure = () => {
      const currentWidth = grid.clientWidth
      const currentViewportHeight = window.innerHeight
      if (Math.abs(currentWidth - lastWidth) < 1 && Math.abs(currentViewportHeight - lastViewportHeight) < 1) return
      const styles = window.getComputedStyle(grid)
      const columnGap = Number.parseFloat(styles.columnGap) || 0
      const rowGap = Number.parseFloat(styles.rowGap) || columnGap
      const gridRect = grid.getBoundingClientRect()
      const card = grid.firstElementChild as HTMLElement | null
      const trackCount = styles.gridTemplateColumns && styles.gridTemplateColumns !== 'none'
        ? styles.gridTemplateColumns.trim().split(/\s+/).filter(token => token.endsWith('px')).length
        : 0
      const cardWidth = trackCount > 0
        ? Math.max(1, (gridRect.width - Math.max(0, trackCount - 1) * columnGap) / trackCount)
        : (card ? card.getBoundingClientRect().width : minCardWidth)
      const main = grid.closest('main')
      const scrollTop = main ? main.scrollTop : window.scrollY
      const containerTop = Math.max(0, gridRect.top + scrollTop)
      const capacity = movieWallPageCapacity({
        containerWidth: gridRect.width,
        cardWidth,
        cardHeight: nominalCardHeight,
        containerTop,
        viewportHeight: currentViewportHeight,
        columnGap,
        rowGap,
        bottomMargin: 24,
        maxPageSize,
      })
      if (capacity === undefined) return
      lastWidth = currentWidth
      lastViewportHeight = currentViewportHeight
      cachedCapacities.set(`${minCardWidth}:${maxPageSize}:${estimatedCardHeight ?? 'auto'}`, capacity)
      setPageSize((current) => current === capacity ? current : capacity)
    }
    const schedule = () => {
      if (Math.abs(grid.clientWidth - lastWidth) < 1 && Math.abs(window.innerHeight - lastViewportHeight) < 1) return
      if (timer !== undefined) window.clearTimeout(timer)
      timer = window.setTimeout(() => { timer = undefined; measure() }, 120)
    }
    const observer = new ResizeObserver(schedule)
    observer.observe(grid)
    window.addEventListener('resize', schedule)
    measure()
    return () => {
      if (timer !== undefined) window.clearTimeout(timer)
      observer.disconnect()
      window.removeEventListener('resize', schedule)
    }
  }, [defaultPageSize, estimatedCardHeight, grid, maxPageSize, minCardWidth])

  return { pageSize, gridRef }
}
