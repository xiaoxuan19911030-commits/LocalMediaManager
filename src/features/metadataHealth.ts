export const metadataHealthFilters = {
  'incomplete-all': '资料不完整', incomplete: '缺少信息', complete: '已同步', unscraped: '未同步', 'missing-director': '缺导演', 'missing-studio': '缺厂商', 'missing-series': '缺系列',
  'missing-description': '缺简介', 'missing-duration': '缺时长', 'missing-actors': '缺演员', 'missing-tags': '缺刮削标签',
  'missing-poster': '缺海报', 'missing-fanart': '缺背景图', 'missing-preview': '缺剧照', 'missing-screenshot': '缺截图',
  'missing-nfo': '缺 NFO', 'missing-media': '原始媒体文件不存在',
} as const
type MetadataHealthFilter = keyof typeof metadataHealthFilters
export const isMetadataHealthFilter = (value: string | null): value is MetadataHealthFilter => Boolean(value && value in metadataHealthFilters)
