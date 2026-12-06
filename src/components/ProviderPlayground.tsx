import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import ExpandLessRoundedIcon from '@mui/icons-material/ExpandLessRounded'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Chip, Collapse, Divider, LinearProgress, List, ListItemButton, ListItemText, Paper, Stack, TextField, ToggleButton, ToggleButtonGroup, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { HelpTip } from '@/components/HelpTip'
import { SurfaceSection } from '@/components/ProductComponents'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge } from '@/services/bridge'
import type { ProviderDashboardItem, ProviderFailureCategory, ProviderHealthStatus, ProviderPlaygroundResult } from '@/types/providerEngine'

type View = 'raw' | 'result' | 'merge' | 'diagnostics'

export function ProviderPlayground() {
  const [expanded, setExpanded] = useState(false)
  const [loadedOnce, setLoadedOnce] = useState(false)
  const [providers, setProviders] = useState<ProviderDashboardItem[]>([])
  const [selected, setSelected] = useState('Amane')
  const [code, setCode] = useState('SSIS-845')
  const [result, setResult] = useState<ProviderPlaygroundResult>()
  const [view, setView] = useState<View>('result')
  const [rawFormat, setRawFormat] = useState<'json' | 'html' | 'xml'>('json')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  const load = useCallback(async () => {
    setError('')
    try {
      const value = await bridge.providerDashboard()
      setProviders(value)
      setLoadedOnce(true)
      if (value.length > 0) {
        setSelected(current => value.some(item => item.descriptor.name === current) ? current : value[0].descriptor.name)
      }
    } catch (reason) {
      setError((reason as Error).message)
    }
  }, [])

  useEffect(() => {
    if (expanded && !loadedOnce) void load()
  }, [expanded, loadedOnce, load])

  const run = async () => {
    if (!code.trim() || !selected) return
    setBusy(true); setError(''); setNotice('')
    try {
      const value = await bridge.testProvider(selected, code.trim())
      setResult(value)
      setView('result')
      const firstFormat = value.rawResponses[0]?.format
      if (firstFormat) setRawFormat(firstFormat)
      await load()
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusy(false)
    }
  }

  const clearCache = async () => {
    setBusy(true); setError('')
    try {
      const value = await bridge.clearProviderCache()
      setNotice(`已清除 ${value.clearedEntries} 条同步源调试缓存。`)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setBusy(false)
    }
  }

  const selectedDashboard = providers.find(item => item.descriptor.name === selected)
  const capabilityLabels = useMemo(() => {
    if (!selectedDashboard) return []
    const seen = new Set<string>()
    const labels: string[] = []
    for (const rawCap of selectedDashboard.descriptor.capabilities) {
      const label = capabilityLabel(rawCap)
      if (!seen.has(label)) {
        seen.add(label)
        labels.push(label)
      }
    }
    return labels
  }, [selectedDashboard])

  const raw = result?.rawResponses.filter(item => item.format === rawFormat).map(item => item.content).join('\n\n') ?? ''
  const panel = useMemo(() => {
    if (!result) return ''
    if (view === 'raw') return raw || `本次响应没有 ${rawFormat.toUpperCase()} 内容。`
    if (view === 'result') return JSON.stringify(result.providerResult ?? { error: result.error, failureCategory: failureLabel(result.failureCategory) }, null, 2)
    if (view === 'merge') return JSON.stringify(result.mergePreview, null, 2)
    return JSON.stringify(result.diagnostics, null, 2)
  }, [raw, rawFormat, result, view])

  return (
    <Stack spacing={2}>
      {error && <Alert severity="error">{error}</Alert>}
      {notice && <Alert severity="success">{notice}</Alert>}
      <SurfaceSection
        title="同步源调试"
        titleExtra={<HelpTip heading="调试边界说明" title="仅用于按番号在线排查原始响应、解析结果与字段合并预览，不会写入或修改影片数据库。" />}
        description="按番号在线测试同步源的原始响应与合并预览。"
        action={
          <Stack direction="row" spacing={1}>
            {expanded && (
              <>
                <Button size="small" startIcon={<DeleteSweepRoundedIcon />} disabled={busy} onClick={() => void clearCache()}>清空缓存</Button>
                <Button size="small" startIcon={<RefreshRoundedIcon />} disabled={busy} onClick={() => void load()}>刷新</Button>
              </>
            )}
            <Button
              size="small"
              variant="outlined"
              endIcon={expanded ? <ExpandLessRoundedIcon /> : <ExpandMoreRoundedIcon />}
              onClick={() => setExpanded(current => !current)}
            >
              {expanded ? '收起调试' : '展开调试'}
            </Button>
          </Stack>
        }
      >
        <Collapse in={expanded} unmountOnExit>
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: '240px minmax(0, 1fr)' }, gap: 2 }}>
            <Paper variant="outlined" sx={{ p: 1, alignSelf: 'start' }}>
              <List dense disablePadding>
                {providers.map(item => (
                  <ListItemButton
                    key={item.descriptor.name}
                    selected={selected === item.descriptor.name}
                    onClick={() => { setSelected(item.descriptor.name); setResult(undefined) }}
                    sx={{ borderRadius: 1 }}
                  >
                    <ListItemText
                      primary={item.descriptor.name}
                      secondary={`${statusLabel(item.status)} · 优先级 P${item.descriptor.priority}`}
                    />
                  </ListItemButton>
                ))}
              </List>
            </Paper>
            <Stack spacing={2} sx={{ minWidth: 0 }}>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
                <TextField
                  size="small"
                  fullWidth
                  label="影片番号"
                  value={code}
                  onChange={event => setCode(event.target.value)}
                  onKeyDown={event => { if (event.key === 'Enter') void run() }}
                />
                <Button
                  variant="contained"
                  startIcon={<PlayArrowRoundedIcon />}
                  disabled={busy || !code.trim() || !selected}
                  onClick={() => void run()}
                  sx={{ minWidth: 108 }}
                >
                  {busy ? '测试中' : '开始测试'}
                </Button>
              </Stack>
              {busy && <LinearProgress />}
              {selectedDashboard && (
                <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
                  <StatusBadge tone={statusTone(selectedDashboard.status)} label={statusLabel(selectedDashboard.status)} />
                  <Chip size="small" label={`能力项 ${capabilityLabels.length}`} />
                  <Chip size="small" label={`平均 ${selectedDashboard.benchmark.averageElapsedMilliseconds.toFixed(0)} ms`} />
                  <Chip size="small" label={`成功率 ${selectedDashboard.benchmark.successRate.toFixed(0)}%`} />
                  <Chip size="small" label={`解析成功率 ${selectedDashboard.benchmark.parserSuccessRate.toFixed(0)}%`} />
                </Stack>
              )}
              {capabilityLabels.length > 0 && (
                <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
                  {capabilityLabels.map(label => <Chip key={label} size="small" variant="outlined" label={label} />)}
                </Stack>
              )}
              {result && (
                <>
                  <Divider />
                  <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                    <StatusBadge tone={result.parserSucceeded ? 'success' : 'error'} label={result.parserSucceeded ? '解析成功' : '解析失败'} />
                    <Chip size="small" label={`HTTP ${result.httpStatus ?? '-'}`} />
                    <Chip size="small" label={`${result.elapsedMilliseconds} ms`} />
                    <Chip size="small" label={`${result.fieldCount} 个字段`} />
                    <Chip size="small" color={result.cache.hit ? 'info' : 'default'} label={result.cache.hit ? '缓存命中' : '实时请求'} />
                  </Stack>
                  {result.error && (
                    <Alert severity="warning">
                      {failureLabel(result.failureCategory)}：{result.error}
                    </Alert>
                  )}
                  <ToggleButtonGroup size="small" exclusive value={view} onChange={(_, value: View | null) => value && setView(value)} sx={{ flexWrap: 'wrap' }}>
                    <ToggleButton value="raw">原始响应</ToggleButton>
                    <ToggleButton value="result">解析结果</ToggleButton>
                    <ToggleButton value="merge">合并预览</ToggleButton>
                    <ToggleButton value="diagnostics">诊断日志</ToggleButton>
                  </ToggleButtonGroup>
                  {view === 'raw' && (
                    <ToggleButtonGroup size="small" exclusive value={rawFormat} onChange={(_, value) => value && setRawFormat(value)}>
                      <ToggleButton value="json">JSON</ToggleButton>
                      <ToggleButton value="html">HTML</ToggleButton>
                      <ToggleButton value="xml">XML</ToggleButton>
                    </ToggleButtonGroup>
                  )}
                  <Paper variant="outlined" sx={{ p: 1.5, maxHeight: 480, overflow: 'auto', bgcolor: 'action.hover' }}>
                    <Typography component="pre" variant="body2" sx={{ m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', fontFamily: 'monospace' }}>{panel}</Typography>
                  </Paper>
                </>
              )}
            </Stack>
          </Box>
        </Collapse>
      </SurfaceSection>
    </Stack>
  )
}

const STATUS_BY_INDEX: ProviderHealthStatus[] = [
  'Available', 'Partial', 'Offline', 'AuthenticationRequired',
  'RateLimited', 'ConfigurationError', 'ParserBroken', 'Unsupported',
]

function normalizeStatus(value: ProviderHealthStatus | number): ProviderHealthStatus {
  if (typeof value === 'number') return STATUS_BY_INDEX[value] ?? 'Unsupported'
  return value
}

function statusLabel(raw: ProviderHealthStatus | number) {
  const value = normalizeStatus(raw)
  return ({
    Available: '可用',
    Partial: '部分可用',
    Offline: '离线',
    AuthenticationRequired: '需要认证',
    RateLimited: '已限速',
    ConfigurationError: '配置错误',
    ParserBroken: '解析异常',
    Unsupported: '未启用',
  } as Record<string, string>)[value] ?? String(value)
}

function statusTone(raw: ProviderHealthStatus | number): 'success' | 'warning' | 'error' | 'neutral' {
  const value = normalizeStatus(raw)
  if (value === 'Available') return 'success'
  if (value === 'Partial' || value === 'RateLimited') return 'warning'
  if (value === 'Unsupported') return 'neutral'
  return 'error'
}

const FAILURE_BY_INDEX: ProviderFailureCategory[] = [
  'Network', 'Timeout', 'NotFound', 'RateLimited', 'Parser', 'Cloudflare',
  'Authentication', 'EmptyResult', 'NoMatch', 'Configuration', 'Unsupported', 'Unknown',
]

function failureLabel(raw?: ProviderFailureCategory | number | null): string {
  if (raw === undefined || raw === null) return '未知错误'
  const value = typeof raw === 'number' ? (FAILURE_BY_INDEX[raw] ?? 'Unknown') : raw
  return ({
    Network: '网络错误',
    Timeout: '请求超时',
    NotFound: '未找到影片',
    RateLimited: '请求限速',
    Parser: '解析失败',
    Cloudflare: '人机验证拦截',
    Authentication: '认证失败',
    EmptyResult: '无搜索结果',
    NoMatch: '番号不匹配',
    Configuration: '配置错误',
    Unsupported: '不支持',
    Unknown: '未知错误',
  } as Record<string, string>)[value] ?? String(value)
}

function capabilityLabel(value: string) {
  return ({
    Title: '标题',
    OriginalTitle: '原标题',
    Actors: '演员',
    ActorImages: '演员头像',
    Genres: '类型',
    Tags: '标签',
    Director: '导演',
    Studio: '片商',
    Publisher: '发行商',
    Series: '系列',
    ReleaseDate: '发行日期',
    Duration: '时长',
    Description: '简介',
    Plot: '简介',
    Detail: '详情解析',
    Poster: '封面',
    Thumb: '缩略图',
    Thumbnail: '缩略图',
    Fanart: '背景图',
    Preview: '预览图',
    Rating: '评分',
    NFO: 'NFO',
    SourceURL: '来源地址',
    SearchByCode: '按番号',
    SearchByTitle: '按标题',
    SearchByFile: '按文件',
    SearchByPath: '按路径',
  } as Record<string, string>)[value] ?? value
}
