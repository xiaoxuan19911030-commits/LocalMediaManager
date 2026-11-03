import { movieWallMinWidth, type MovieWallPosterOrientation, type MovieWallPosterSize } from '@/components/workspace/movieWallDisplay'

export function movieWallGridTemplate(orientation: MovieWallPosterOrientation, size: MovieWallPosterSize) {
  const min = movieWallMinWidth[orientation][size]
  return `repeat(auto-fill, minmax(min(100%, ${min}px), 1fr))`
}
