import type { OrganizerItem } from '@/types/media'

export type RenamePreviewBucket = 'shortVideo' | 'shortened' | 'coded'

export interface GroupedOrganizerPreviewItems {
  shortVideo: OrganizerItem[]
  shortened: OrganizerItem[]
  coded: OrganizerItem[]
}

function getDestinationBaseName(path: string): string {
  const parts = path.split(/[/\\]/)
  return parts[parts.length - 1] ?? path
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

export function classifyOrganizerPreviewItem(
  item: OrganizerItem,
  gibberishPrefix = '短视频',
): RenamePreviewBucket {
  if (item.ruleKind !== 'Uncoded') {
    return 'coded'
  }
  const destName = getDestinationBaseName(item.destinationPath)
  const customPrefix = gibberishPrefix.trim() || '短视频'
  const prefixPattern = new RegExp(`^${escapeRegExp(customPrefix)}\\d{3,}`, 'i')
  const matchesNumberedPrefix = prefixPattern.test(destName) || /^短视频\d{3,}/.test(destName)
  if (item.isAutoNumbered || item.reason?.includes('自动编号') || matchesNumberedPrefix) {
    return 'shortVideo'
  }
  return 'shortened'
}

export function groupOrganizerPreviewItems(
  items: OrganizerItem[],
  gibberishPrefix = '短视频',
): GroupedOrganizerPreviewItems {
  const shortVideo: OrganizerItem[] = []
  const shortened: OrganizerItem[] = []
  const coded: OrganizerItem[] = []
  for (const item of items) {
    const bucket = classifyOrganizerPreviewItem(item, gibberishPrefix)
    if (bucket === 'shortVideo') {
      shortVideo.push(item)
    } else if (bucket === 'shortened') {
      shortened.push(item)
    } else {
      coded.push(item)
    }
  }
  return { shortVideo, shortened, coded }
}
