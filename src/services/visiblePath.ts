import { useEffect, useState } from 'react'
import { bridge } from '@/services/bridge'
import {
  formatVisibleDir,
  formatVisiblePath,
  formatVisiblePathsInText,
  getCurrentVisibleMappings,
  getVisiblePathVersion,
  setVisiblePathMappings,
  subscribeVisiblePathMappings,
} from '@/utils/visiblePathFormat'
import type { FnosPathDisplayMappingItem } from '@/types/settings'

export { formatVisibleDir, formatVisiblePath, formatVisiblePathsInText }

let loaded = false
let loadingPromise: Promise<FnosPathDisplayMappingItem[]> | undefined

export async function ensureVisiblePathMappings(force = false): Promise<FnosPathDisplayMappingItem[]> {
  if (loaded && !force) return getCurrentVisibleMappings()
  if (!force && loadingPromise) return loadingPromise
  loadingPromise = bridge.fnosPathMappings()
    .then((result) => {
      setVisiblePathMappings(result)
      loaded = true
      return getCurrentVisibleMappings()
    })
    .catch(() => getCurrentVisibleMappings())
    .finally(() => {
      loadingPromise = undefined
    })
  return loadingPromise
}

if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
  window.addEventListener('lmm:runtime-changed', () => {
    loaded = false
    void ensureVisiblePathMappings(true)
  })
}

export function useVisiblePathMappings(): number {
  const [version, setVersion] = useState(getVisiblePathVersion)
  useEffect(() => {
    const unsubscribe = subscribeVisiblePathMappings((nextVersion) => setVersion(nextVersion))
    void ensureVisiblePathMappings()
    return unsubscribe
  }, [])
  return version
}
