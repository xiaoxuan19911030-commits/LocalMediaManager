const NETWORK_FAILURE_PATTERN = /failed to fetch|load failed|networkerror|network request failed|err_connection|err_network|err_internet|err_timed_out|econnrefused|econnreset|etimedout|aborterror|request timed out|connection timed out|无法连接|连接超时|请求超时|连接失败|服务未响应|网络错误/i

const ENGLISH_ERROR_RULES: Array<[RegExp, string]> = [
  [/failed to fetch|load failed|networkerror|network request failed|err_connection|err_network|econnrefused/i, '无法连接到服务，请检查服务是否已启动或网络连接是否正常。'],
  [/the ssl connection|ssl|tls|certificate|err_cert/i, '安全连接（SSL/TLS）建立失败，请检查代理设置或系统时间。'],
  [/sqlite error.*(?:locked|busy)|database is locked/i, '数据库正被占用，请稍后重试。'],
  [/sqlite error/i, '数据库操作失败，请稍后重试或查看运行日志。'],
  [/unexpected token|is not valid json|json.*(?:parse|invalid|end of json)/i, '服务返回了无法解析的数据，请稍后重试。'],
  [/uriformatexception|invalid uri|invalid url/i, '地址格式无效，请检查相关配置。'],
  [/timeout|timed out|taskcanceled|aborted/i, '请求超时，请检查服务状态、磁盘连接或网络后重试。'],
  [/connection refused|actively refused/i, '服务拒绝连接，请确认后台服务已启动。'],
  [/enoent|no such file|could not find file/i, '文件不存在、已被移动或所在存储未挂载。'],
  [/eacces|eperm|permission denied|access to the path/i, '没有访问权限，请检查目录授权或权限设置。'],
  [/no space left|not enough space/i, '磁盘空间不足，请清理空间后重试。'],
  [/bridge request failed\s*\((\d+)\)/i, '服务请求失败，请稍后重试。'],
]

const STATUS_FALLBACK: Record<number, string> = {
  400: '请求参数有误，请检查输入内容。',
  401: '需要登录或解锁后再操作。',
  403: '没有权限执行此操作。',
  404: '请求的资源不存在或已被删除。',
  408: '请求超时，请稍后重试。',
  409: '数据状态已变更或存在冲突，请刷新后重试。',
  413: '上传内容过大，超出允许范围。',
  429: '操作过于频繁，请稍后再试。',
  500: '服务内部处理出错，请稍后重试或查看运行日志。',
  502: '服务暂时不可达（网关异常），请稍后重试。',
  503: '服务正在启动或负载较高，请稍后重试。',
  504: '服务响应超时，请稍后重试。',
}

export function isNetworkFailure(message?: string | null): boolean {
  if (!message) return false
  return NETWORK_FAILURE_PATTERN.test(message)
}

export function httpStatusFallbackMessage(status: number, context?: string): string {
  if (STATUS_FALLBACK[status]) return STATUS_FALLBACK[status]
  return context ? `${context}（状态码 ${status}）` : `请求失败（状态码 ${status}）。`
}

export function translateBridgeError(raw?: string | null, fallbackStatus?: number): string {
  const text = (raw ?? '').replace(/\r?\n+/g, ' ').trim()
  if (!text) {
    return typeof fallbackStatus === 'number' ? httpStatusFallbackMessage(fallbackStatus) : '请求失败，请稍后重试。'
  }
  if (/[\u4e00-\u9fa5]/.test(text)) return text
  const httpOnly = text.match(/^HTTP\s+(\d{3})$/i)
  if (httpOnly) return httpStatusFallbackMessage(Number(httpOnly[1]))
  const bridgeStatus = text.match(/^Bridge request failed\s*\((\d{3})\)$/i)
  if (bridgeStatus) return httpStatusFallbackMessage(Number(bridgeStatus[1]))
  for (const [pattern, zh] of ENGLISH_ERROR_RULES) {
    if (pattern.test(text)) return zh
  }
  return typeof fallbackStatus === 'number' ? httpStatusFallbackMessage(fallbackStatus) : text
}
