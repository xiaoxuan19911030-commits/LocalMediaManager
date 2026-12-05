import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControlLabel,
  MenuItem,
  Paper,
  Stack,
  Switch,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useEffect, useMemo, useRef, useState } from 'react'
import { buildCandidateCodeSuggestions } from '@/components/workspace/candidateSuggestions'
import { bridge } from '@/services/bridge'
import type { MetadataCandidate, ScanLaunchResult, SuggestedMovieCode } from '@/types/media'

function CandidateCover({
  coverPreviewToken,
  coverUrl,
  title,
}: {
  coverPreviewToken?: string
  coverUrl?: string
  title?: string
}) {
  const [blobUrl, setBlobUrl] = useState<string>('')
  const [fallbackFailed, setFallbackFailed] = useState(false)

  useEffect(() => {
    setBlobUrl('')
    setFallbackFailed(false)
    if (!coverPreviewToken) return undefined

    const controller = new AbortController()
    let createdUrl = ''
    let cancelled = false

    void bridge.fetchCandidateCoverBlob(coverPreviewToken, controller.signal)
      .then((blob) => {
        if (cancelled || !blob || blob.size === 0) return
        createdUrl = URL.createObjectURL(blob)
        setBlobUrl(createdUrl)
      })
      .catch(() => {
        // Ignore transient preview errors and fall back to coverUrl or placeholder.
      })

    return () => {
      cancelled = true
      controller.abort()
      if (createdUrl) URL.revokeObjectURL(createdUrl)
    }
  }, [coverPreviewToken])

  const displayUrl = blobUrl || (!coverPreviewToken && !fallbackFailed ? coverUrl || '' : '')
  if (!displayUrl) {
    return (
      <Box
        sx={{
          width: 72,
          height: 98,
          borderRadius: 1,
          bgcolor: 'action.hover',
          border: 1,
          borderColor: 'divider',
          display: 'grid',
          placeItems: 'center',
          flexShrink: 0,
          color: 'text.secondary',
        }}
      >
        <MovieRoundedIcon fontSize="small"/>
      </Box>
    )
  }
  return (
    <Box
      component="img"
      src={displayUrl}
      alt={title || '候选封面'}
      referrerPolicy="no-referrer"
      onError={() => {
        if (blobUrl) setBlobUrl('')
        else setFallbackFailed(true)
      }}
      sx={{
        width: 72,
        height: 98,
        borderRadius: 1,
        objectFit: 'cover',
        border: 1,
        borderColor: 'divider',
        bgcolor: 'action.hover',
        flexShrink: 0,
      }}
    />
  )
}

function codesDiffer(left?: string, right?: string) {
  const l = (left || '').trim().toUpperCase()
  const r = (right || '').trim().toUpperCase()
  return Boolean(l && r && l !== r)
}

export function MetadataCandidateDialog({
  open,
  movieId,
  initialCode,
  originalFileName,
  onClose,
  onApplied,
}: {
  open: boolean
  movieId: number
  initialCode?: string
  originalFileName?: string
  onClose: () => void
  onApplied: (result: ScanLaunchResult) => void
}) {
  const [query, setQuery] = useState(initialCode || '')
  const [source, setSource] = useState<string>('')
  const [overwrite, setOverwrite] = useState(true)
  const [loading, setLoading] = useState(false)
  const [applyingKey, setApplyingKey] = useState('')
  const [error, setError] = useState('')
  const [warnings, setWarnings] = useState<string[]>([])
  const [candidates, setCandidates] = useState<MetadataCandidate[]>([])
  const [serverFileName, setServerFileName] = useState<string | undefined>(originalFileName)
  const [serverSuggestions, setServerSuggestions] = useState<SuggestedMovieCode[]>([])
  const [amaneEnabled, setAmaneEnabled] = useState(false)
  const searchSeqRef = useRef(0)

  const displayFileName = serverFileName || originalFileName || ''
  const cleanQuery = query.trim().toUpperCase()

  const suggestions = useMemo(
    () => buildCandidateCodeSuggestions({
      currentCode: initialCode,
      queryCode: query,
      originalFileName: displayFileName,
      serverSuggestions,
    }),
    [initialCode, query, displayFileName, serverSuggestions],
  )

  const firstAlternativeSuggestion = useMemo(
    () => suggestions.find((item) => item.code !== cleanQuery),
    [suggestions, cleanQuery],
  )

  const runSearch = async (targetQuery: string, targetSource: string) => {
    const clean = targetQuery.trim()
    if (!clean) {
      setError('请输入要搜索的番号。')
      return
    }
    const seq = ++searchSeqRef.current
    setLoading(true)
    setError('')
    setWarnings([])
    try {
      const result = await bridge.searchMovieSyncCandidates(movieId, clean, targetSource || undefined)
      if (seq !== searchSeqRef.current) return
      setCandidates(result.candidates)
      setWarnings(result.warnings)
      if (result.originalFileName) setServerFileName(result.originalFileName)
      if (result.suggestedCodes) setServerSuggestions(result.suggestedCodes)
      if (typeof result.amaneEnabled === 'boolean') setAmaneEnabled(result.amaneEnabled)
    } catch (reason) {
      if (seq !== searchSeqRef.current) return
      setCandidates([])
      setError((reason as Error).message)
    } finally {
      if (seq === searchSeqRef.current) setLoading(false)
    }
  }

  useEffect(() => {
    if (!open) return
    const nextCode = (initialCode || '').trim()
    setQuery(nextCode)
    setSource('')
    setOverwrite(true)
    setError('')
    setWarnings([])
    setCandidates([])
    setServerFileName(originalFileName)
    setServerSuggestions([])
    setAmaneEnabled(false)
    setApplyingKey('')
    if (nextCode) {
      void runSearch(nextCode, '')
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, movieId, initialCode, originalFileName])

  const applyCandidate = async (candidate: MetadataCandidate) => {
    const key = `${candidate.source}:${candidate.provider}:${candidate.externalId}`
    setApplyingKey(key)
    setError('')
    try {
      const launched = await bridge.applyMovieSyncCandidate(movieId, {
        source: candidate.source,
        provider: candidate.provider,
        externalId: candidate.externalId,
        code: candidate.code,
        overwrite,
      })
      onApplied(launched)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setApplyingKey('')
    }
  }

  const applyAmaneDirect = async () => {
    const targetCode = cleanQuery || (initialCode || '').trim().toUpperCase()
    if (!targetCode) {
      setError('请输入要提交给 Amane 的番号。')
      return
    }
    await applyCandidate({
      source: 'Amane',
      provider: 'Amane',
      externalId: targetCode,
      code: targetCode,
      exactCodeMatch: true,
    })
  }

  const handleSelectSuggestion = (code: string) => {
    setQuery(code)
    void runSearch(code, source)
  }

  const isAmaneMode = source === 'Amane'
  const amaneCodeWillChange = codesDiffer(initialCode, cleanQuery)

  return (
    <Dialog open={open} onClose={() => !applyingKey && onClose()} maxWidth="md" fullWidth>
      <DialogTitle sx={{ pb: 1 }}>
        <Typography variant="h6" component="div" sx={{ fontWeight: 750 }}>选择候选元数据匹配</Typography>
        <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.25 }}>
          对照原始文件名，点选建议番号或手输搜索；个人评分与自定义标签始终受保护
        </Typography>
      </DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          {/* Zone 1: 当前影片对照条 */}
          <Box
            sx={{
              bgcolor: 'action.hover',
              borderRadius: 1.5,
              px: 1.5,
              py: 1,
              border: 1,
              borderColor: 'divider',
              display: 'flex',
              flexWrap: 'wrap',
              alignItems: 'center',
              columnGap: 2.5,
              rowGap: 0.75,
            }}
          >
            <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexShrink: 0 }}>
              <Typography variant="caption" color="text.secondary">当前番号</Typography>
              <Chip
                size="small"
                variant="outlined"
                label={(initialCode || '').trim() || '未识别'}
                sx={{ fontFamily: 'monospace', fontWeight: 700, bgcolor: 'background.paper' }}
              />
            </Stack>
            <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', minWidth: 0, flex: 1 }}>
              <Typography variant="caption" color="text.secondary" sx={{ flexShrink: 0 }}>原始文件名</Typography>
              <Typography
                variant="caption"
                sx={{
                  fontFamily: 'monospace',
                  color: displayFileName ? 'text.primary' : 'text.secondary',
                  overflowWrap: 'anywhere',
                }}
              >
                {displayFileName || '未记录文件名'}
              </Typography>
            </Stack>
          </Box>

          {/* Zone 2: 搜索栏 + 智能猜号候选 */}
          <Stack spacing={1}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
              <TextField
                size="small"
                fullWidth
                label="搜索番号"
                value={query}
                placeholder="例如 VEMA-172 / STARS-210 / FOCS-020"
                onChange={(event) => setQuery(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') {
                    event.preventDefault()
                    void runSearch(query, source)
                  }
                }}
                slotProps={{ htmlInput: { style: { fontFamily: 'monospace' } } }}
              />
              <TextField
                select
                size="small"
                label="来源"
                value={source}
                onChange={(event) => {
                  const nextSource = event.target.value
                  setSource(nextSource)
                  if (query.trim()) void runSearch(query, nextSource)
                }}
                sx={{ minWidth: { sm: 175 }, flexShrink: 0 }}
              >
                <MenuItem value="">全部搜索源 (MT+JB)</MenuItem>
                <MenuItem value="MetaTube">仅 MetaTube</MenuItem>
                <MenuItem value="JavBus">仅 JavBus</MenuItem>
                <MenuItem value="Amane">仅 Amane（直连同步）</MenuItem>
              </TextField>
              <Button
                variant="contained"
                startIcon={<SearchRoundedIcon/>}
                disabled={loading || Boolean(applyingKey)}
                onClick={() => void runSearch(query, source)}
                sx={{ whiteSpace: 'nowrap', flexShrink: 0 }}
              >
                搜索候选
              </Button>
            </Stack>

            {suggestions.length > 0 && (
              <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 600 }}>
                  智能猜号：
                </Typography>
                {suggestions.map((item) => {
                  const selected = cleanQuery === item.code.toUpperCase()
                  return (
                    <Tooltip key={item.code} title={item.reason}>
                      <Chip
                        size="small"
                        clickable
                        disabled={loading || Boolean(applyingKey)}
                        color={selected ? 'primary' : 'default'}
                        variant={selected ? 'filled' : 'outlined'}
                        onClick={() => handleSelectSuggestion(item.code)}
                        label={`${item.kind} · ${item.code}`}
                        sx={{ fontFamily: 'monospace', fontWeight: 600 }}
                      />
                    </Tooltip>
                  )
                })}
              </Stack>
            )}
          </Stack>

          {error && <Alert severity="error">{error}</Alert>}
          {warnings.map((warning, index) => (
            <Alert key={`${warning}-${index}`} severity="warning">{warning}</Alert>
          ))}

          {/* Zone 3: 候选结果区 */}
          {loading ? (
            <Box sx={{ py: 4, display: 'grid', placeItems: 'center' }}>
              <Stack spacing={1} sx={{ alignItems: 'center' }}>
                <CircularProgress size={26}/>
                <Typography variant="body2" color="text.secondary">正在搜索远端候选条目…</Typography>
              </Stack>
            </Box>
          ) : isAmaneMode ? (
            <Paper variant="outlined" sx={{ p: 2, borderRadius: 2, bgcolor: 'action.hover' }}>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
                <Box sx={{ minWidth: 0, flex: 1 }}>
                  <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                    <Typography sx={{ fontFamily: 'monospace', fontWeight: 800 }}>
                      {cleanQuery || (initialCode || '').trim() || '未指定番号'}
                    </Typography>
                    <Chip size="small" variant="outlined" label="Amane 异步同步"/>
                    {amaneCodeWillChange && cleanQuery && (
                      <Chip size="small" color="warning" variant="outlined" label={`将修正：${initialCode} → ${cleanQuery}`}/>
                    )}
                  </Stack>
                  <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.75 }}>
                    Amane 为多源聚合异步同步（支持 FC2 / 无码 / 有码 / 国产），确认番号后直接创建后台任务。
                  </Typography>
                </Box>
                <Button
                  variant="contained"
                  size="small"
                  startIcon={<AutoAwesomeRoundedIcon/>}
                  disabled={Boolean(applyingKey) || (!cleanQuery && !(initialCode || '').trim())}
                  onClick={() => void applyAmaneDirect()}
                  sx={{ whiteSpace: 'nowrap', flexShrink: 0 }}
                >
                  {applyingKey.startsWith('Amane:') ? '提交中…' : '使用 Amane 同步'}
                </Button>
              </Stack>
            </Paper>
          ) : candidates.length === 0 ? (
            <Paper variant="outlined" sx={{ p: 2.5, textAlign: 'center', borderRadius: 2, borderStyle: 'dashed' }}>
              <Stack spacing={1.25} sx={{ alignItems: 'center' }}>
                <Typography variant="body2" sx={{ fontWeight: 650 }}>
                  {cleanQuery.startsWith('FC2-')
                    ? `MetaTube / JavBus 未返回 ${cleanQuery} 的搜索候选`
                    : error
                      ? '搜索未返回候选。'
                      : `未在已选搜索源中找到 ${cleanQuery || '该番号'}`}
                </Typography>
                <Typography variant="caption" color="text.secondary" sx={{ maxWidth: 520 }}>
                  {cleanQuery.startsWith('FC2-')
                    ? 'JavBus 不收录 FC2；若已启用 Amane，可直接点击下方「直接用 Amane 按此番号同步」走 FC2 路由。'
                    : firstAlternativeSuggestion
                      ? `检测到可能的防和谐或文件名候选：点击下面按钮可直接试搜 ${firstAlternativeSuggestion.code}。`
                      : '可以调整上方番号重试，或切换来源为「仅 Amane（直连同步）」。'}
                </Typography>
                {firstAlternativeSuggestion && (
                  <Button
                    variant="contained"
                    size="small"
                    startIcon={<SearchRoundedIcon/>}
                    disabled={Boolean(applyingKey)}
                    onClick={() => handleSelectSuggestion(firstAlternativeSuggestion.code)}
                  >
                    一键试搜 {firstAlternativeSuggestion.code}（{firstAlternativeSuggestion.kind}）
                  </Button>
                )}
              </Stack>
            </Paper>
          ) : (
            <Stack spacing={1} sx={{ maxHeight: 400, overflowY: 'auto', pr: 0.5 }}>
              {candidates.map((candidate) => {
                const key = `${candidate.source}:${candidate.provider}:${candidate.externalId}`
                const busy = applyingKey === key
                const codeWillChange = codesDiffer(initialCode, candidate.code)
                return (
                  <Paper key={key} variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                    <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
                      <CandidateCover
                        coverPreviewToken={candidate.coverPreviewToken}
                        coverUrl={candidate.coverUrl}
                        title={candidate.title}
                      />
                      <Box sx={{ minWidth: 0, flex: 1 }}>
                        <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                          {candidate.code && (
                            <Typography sx={{ fontFamily: 'monospace', fontWeight: 800 }}>
                              {candidate.code}
                            </Typography>
                          )}
                          <Chip size="small" variant="outlined" label={`${candidate.source} · ${candidate.provider}`}/>
                          {candidate.releaseDate && <Chip size="small" variant="outlined" label={candidate.releaseDate}/>}
                          {codeWillChange ? (
                            <Chip size="small" color="warning" variant="outlined" label={`将修正：${initialCode} → ${candidate.code}`}/>
                          ) : candidate.exactCodeMatch ? (
                            <Chip size="small" color="success" label="番号完全匹配"/>
                          ) : null}
                        </Stack>
                        <Typography variant="body2" sx={{ fontWeight: 700, mt: 0.5, overflowWrap: 'anywhere' }}>
                          {candidate.title || candidate.code || candidate.externalId}
                        </Typography>
                        <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.25, overflowWrap: 'anywhere' }}>
                          远端 ID：{candidate.externalId}
                        </Typography>
                      </Box>
                      <Button
                        variant="contained"
                        size="small"
                        disabled={Boolean(applyingKey)}
                        onClick={() => void applyCandidate(candidate)}
                        sx={{ whiteSpace: 'nowrap', flexShrink: 0 }}
                      >
                        {busy ? '提交中…' : '选用此候选'}
                      </Button>
                    </Stack>
                  </Paper>
                )
              })}
            </Stack>
          )}
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 2.5, py: 1.25, flexWrap: 'wrap', justifyContent: 'space-between', gap: 1 }}>
        <FormControlLabel
          sx={{ m: 0 }}
          control={<Switch size="small" checked={overwrite} onChange={(event) => setOverwrite(event.target.checked)}/>}
          label={
            <Typography variant="caption" color="text.secondary">
              覆盖现有同步资料（保留个人评分、自定义标签与锁定字段）
            </Typography>
          }
        />
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', ml: 'auto' }}>
          {(amaneEnabled || isAmaneMode) && (
            <Button
              variant="outlined"
              size="small"
              startIcon={<AutoAwesomeRoundedIcon/>}
              disabled={Boolean(applyingKey) || (!cleanQuery && !(initialCode || '').trim())}
              onClick={() => void applyAmaneDirect()}
            >
              直接用 Amane 按 {cleanQuery || initialCode || '当前番号'} 同步
            </Button>
          )}
          <Button onClick={onClose} disabled={Boolean(applyingKey)}>关闭</Button>
        </Stack>
      </DialogActions>
    </Dialog>
  )
}
