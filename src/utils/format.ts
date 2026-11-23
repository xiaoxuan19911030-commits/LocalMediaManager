export function formatBytes(bytes?: number | null, options?: { empty?: string; decimals?: number }): string {
  if (!bytes || bytes <= 0) return options?.empty ?? '未知'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index += 1
  }
  const decimals = index === 0 ? 0 : (options?.decimals ?? 2)
  return `${value.toFixed(decimals)} ${units[index]}`
}

export function pathBaseName(path?: string | null, fallback = ''): string {
  return path?.replace(/[\\/]+$/, '').split(/[\\/]/).filter(Boolean).at(-1) || fallback
}
