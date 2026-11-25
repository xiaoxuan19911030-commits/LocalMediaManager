import type { FnosPathDisplayMappingItem, FnosPathDisplayMappings } from '@/types/settings'

let currentMappings: FnosPathDisplayMappingItem[] = []
let mappingsVersion = 0
const listeners = new Set<(version: number) => void>()

export function notifyVisiblePathListeners() {
  mappingsVersion += 1
  for (const listener of listeners) listener(mappingsVersion)
}

export function getVisiblePathVersion(): number {
  return mappingsVersion
}

export function subscribeVisiblePathMappings(listener: (version: number) => void): () => void {
  listeners.add(listener)
  return () => { listeners.delete(listener) }
}

export function getCurrentVisibleMappings(): FnosPathDisplayMappingItem[] {
  return currentMappings
}

export function normalizeContainerPrefixes(items: FnosPathDisplayMappingItem[]): FnosPathDisplayMappingItem[] {
  return [...items]
    .filter((item) => Boolean(item.containerPrefix) && Boolean(item.displayPrefix))
    .map((item) => ({
      containerPrefix: item.containerPrefix.replace(/\\/g, '/').replace(/\/+$/, '') || '/',
      displayPrefix: item.displayPrefix.trim(),
    }))
    .sort((left, right) => right.containerPrefix.length - left.containerPrefix.length)
}

export function setVisiblePathMappings(mappings: FnosPathDisplayMappingItem[] | FnosPathDisplayMappings) {
  const list = Array.isArray(mappings) ? mappings : (mappings.enabled ? mappings.mappings : [])
  currentMappings = normalizeContainerPrefixes(list)
  notifyVisiblePathListeners()
}

export function resetVisiblePathMappings() {
  currentMappings = []
  notifyVisiblePathListeners()
}

function normalizePosixForMatch(value: string): string {
  const forward = value.trim().replace(/\\/g, '/')
  if (!forward.startsWith('/')) return forward
  return '/' + forward.split('/').filter(Boolean).join('/')
}

function parentDirectory(fullPath: string): string {
  const idx = Math.max(fullPath.lastIndexOf('\\'), fullPath.lastIndexOf('/'))
  return idx > 0 ? fullPath.slice(0, idx) : ''
}

export function formatVisiblePath(rawPath?: string | null): string {
  if (!rawPath) return ''
  const trimmed = rawPath.trim()
  if (!trimmed) return ''
  if (/^[a-zA-Z]:[/\\]/.test(trimmed) || trimmed.startsWith('\\\\')) return rawPath
  if (!trimmed.startsWith('/')) return rawPath

  const normalized = normalizePosixForMatch(trimmed)
  for (const mapping of currentMappings) {
    const prefix = mapping.containerPrefix
    if (normalized === prefix) return mapping.displayPrefix
    if (normalized.startsWith(`${prefix}/`)) {
      const relative = normalized.slice(prefix.length + 1)
      if (!relative) return mapping.displayPrefix
      const parts = relative.split('/').filter(Boolean)
      return parts.length > 0 ? `${mapping.displayPrefix} > ${parts.join(' > ')}` : mapping.displayPrefix
    }
  }

  const volMatch = /^\/vol(\d+)(?:\/(.*))?$/i.exec(normalized)
  if (volMatch) {
    const pool = `存储空间 ${volMatch[1]}`
    const rest = volMatch[2]?.split('/').filter(Boolean) ?? []
    return rest.length > 0 ? `${pool} > ${rest.join(' > ')}` : pool
  }

  return rawPath
}

export function formatVisibleDir(rawPath?: string | null): string {
  if (!rawPath) return ''
  const trimmed = rawPath.trim()
  if (!trimmed) return ''
  if (/^[a-zA-Z]:[/\\]/.test(trimmed) || trimmed.startsWith('\\\\')) return parentDirectory(rawPath)
  const dir = parentDirectory(trimmed)
  if (!dir) return formatVisiblePath(trimmed)
  return formatVisiblePath(dir)
}

const EMBEDDED_POSIX_PATH = /(?:\/media-roots\/[^\s"'<>]+|\/media-storage(?:\/[^\s"'<>]*)?|\/backup-storage(?:\/[^\s"'<>]*)?|\/data(?:\/[^\s"'<>]*)?|\/vol\d+(?:\/[^\s"'<>]*)?)/g

export function formatVisiblePathsInText(text?: string | null): string {
  if (!text) return ''
  return text.replace(EMBEDDED_POSIX_PATH, (match) => formatVisiblePath(match))
}
