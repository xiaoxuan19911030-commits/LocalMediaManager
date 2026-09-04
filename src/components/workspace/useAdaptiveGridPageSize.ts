import { useLayoutEffect, useRef, useState } from 'react'

interface AdaptiveGridOptions {
  defaultPageSize?: number
  minCardWidth?: number
  maxPageSize?: number
}

/** Calculates how many cards fit in the current viewport so entity pages do not leave a partial screen. */
export function useAdaptiveGridPageSize({ defaultPageSize = 48, minCardWidth = 180, maxPageSize = 96 }: AdaptiveGridOptions = {}) {
  const [pageSize, setPageSize] = useState(defaultPageSize)
  const gridRef = useRef<HTMLDivElement | null>(null)

  useLayoutEffect(() => {
    const grid = gridRef.current
    if (!grid) return
    const update = () => {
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
      setPageSize((current) => current === capacity ? current : capacity)
    }
    const observer = new ResizeObserver(update)
    observer.observe(grid)
    window.addEventListener('resize', update)
    update()
    return () => { observer.disconnect(); window.removeEventListener('resize', update) }
  }, [defaultPageSize, maxPageSize, minCardWidth])

  return { pageSize, gridRef }
}
