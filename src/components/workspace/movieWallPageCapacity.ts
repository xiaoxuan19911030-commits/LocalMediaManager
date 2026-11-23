export interface MovieWallCapacityInput {
  containerWidth: number
  cardWidth: number
  cardHeight: number
  containerTop: number
  viewportHeight: number
  columnGap: number
  rowGap: number
  bottomMargin?: number
  maxPageSize?: number
}

export function movieWallPageCapacity(input: MovieWallCapacityInput): number | undefined {
  const { containerWidth, cardWidth, cardHeight, containerTop, viewportHeight, columnGap, rowGap } = input
  if (containerWidth <= 0 || cardWidth <= 0 || cardHeight <= 0) return undefined
  const columns = Math.max(1, Math.round((containerWidth + columnGap) / (cardWidth + columnGap)))
  const rowHeight = cardHeight + rowGap
  const availableHeight = Math.max(rowHeight, viewportHeight - containerTop - (input.bottomMargin ?? 16))
  const rows = Math.max(1, Math.ceil(availableHeight / rowHeight))
  return Math.min(input.maxPageSize ?? 96, columns * rows)
}
