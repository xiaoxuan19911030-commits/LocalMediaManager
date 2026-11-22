import { useCallback, useLayoutEffect, useState } from 'react'

interface AdaptiveGridOptions {
  defaultPageSize?: number
  minCardWidth?: number
  maxPageSize?: number
}

const cachedCapacities = new Map<string, number>()

function estimateInitialPageSize(defaultPageSize: number, minCardWidth: number, maxPageSize: number) {
  const key = `${minCardWidth}:${maxPageSize}`
  const cached = cachedCapacities.get(key)
  if (cached) return cached
  if (typeof window === 'undefined') return defaultPageSize
  const containerWidth = Math.max(320, window.innerWidth - 268)
  const gap = 10
  const columns = Math.max(1, Math.floor((containerWidth + gap) / (minCardWidth + gap)))
  const approxCardHeight = minCardWidth <= 160 ? 192 : 96
  const availableHeight = Math.max(approxCardHeight, window.innerHeight - 200)
  const rows = Math.max(1, Math.ceil(availableHeight / (approxCardHeight + gap)))
  return Math.max(columns, Math.min(maxPageSize, columns * rows))
}

/** Calculates how many cards fit in the current viewport so entity pages do not leave a partial screen. */
export function useAdaptiveGridPageSize({ defaultPageSize = 48, minCardWidth = 180, maxPageSize = 96 }: AdaptiveGridOptions = {}) {
  const [pageSize, setPageSize] = useState(() => estimateInitialPageSize(defaultPageSize, minCardWidth, maxPageSize))
  const [grid, setGrid] = useState<HTMLDivElement | null>(null)
  const gridRef = useCallback((node: HTMLDivElement | null) => { setGrid(node) }, [])

  useLayoutEffect(() => {
    if (!grid) return
    let timer: number | undefined
    const measure = () => {
      const card = grid.firstElementChild as HTMLElement | null
      if (!card) return
      const styles = window.getComputedStyle(grid)
      const columnGap = Number.parseFloat(styles.columnGap) || 0
      const rowGap = Number.parseFloat(styles.rowGap) || columnGap
      const width = card.getBoundingClientRect().width
      const height = card.getBoundingClientRect().height
      if (width <= 0 || height <= 0) return
      const columns = Math.max(1, Math.round((grid.getBoundingClientRect().width + columnGap) / (width + columnGap)))
      const rowHeight = height + rowGap
      const availableHeight = Math.max(rowHeight, window.innerHeight - grid.getBoundingClientRect().top - 24)
      const rows = Math.max(1, Math.ceil(availableHeight / rowHeight))
      const capacity = Math.max(columns, Math.min(maxPageSize, columns * rows))
      cachedCapacities.set(`${minCardWidth}:${maxPageSize}`, capacity)
      setPageSize((current) => current === capacity ? current : capacity)
    }
    const schedule = () => {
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
  }, [defaultPageSize, grid, maxPageSize, minCardWidth])

  return { pageSize, gridRef }
}
