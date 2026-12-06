const STATUS_LABELS: Record<string, string> = {
  Pending: '等待中',
  Queued: '排队中',
  Preparing: '准备中',
  FetchingMetadata: '获取元数据',
  DownloadingImages: '下载图片',
  WritingMetadata: '写入元数据',
  WritingNfo: '写入 NFO',
  Retrying: '等待重试',
  PreviewReady: '待确认',
  Running: '运行中',
  Paused: '已暂停',
  Completed: '已完成',
  CompletedWithErrors: '已完成（含错误）',
  CompletedWithWarnings: '已完成（含警告）',
  NoResult: '无匹配结果',
  Blocked: '已阻塞',
  Failed: '已失败',
  Cancelled: '已取消',
  Idle: '空闲',
}

export function formatTaskStatusLabel(status?: string | null): string {
  if (!status) return ''
  return STATUS_LABELS[status] ?? status
}
