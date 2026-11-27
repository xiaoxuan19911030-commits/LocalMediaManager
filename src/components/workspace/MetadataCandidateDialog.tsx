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
  Typography,
} from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { bridge } from '@/services/bridge'
import type { MetadataCandidate, ScanLaunchResult } from '@/types/media'

function CandidateCover({ url, title }: { url?: string; title?: string }) {
  const [failed, setFailed] = useState(false)
  if (!url || failed) {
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
      src={url}
      alt={title || '候选封面'}
      referrerPolicy="no-referrer"
      onError={() => setFailed(true)}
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

export function MetadataCandidateDialog({
  open,
  movieId,
  initialCode,
  onClose,
  onApplied,
}: {
  open: boolean
  movieId: number
  initialCode?: string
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
  const searchSeqRef = useRef(0)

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
    setApplyingKey('')
    if (nextCode) {
      void runSearch(nextCode, '')
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, movieId, initialCode])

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

  return (
    <Dialog open={open} onClose={() => !applyingKey && onClose()} maxWidth="md" fullWidth>
      <DialogTitle>选择候选元数据匹配</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          <Typography variant="body2" color="text.secondary">
            遇到一号多片或自动识别张冠李戴时，可在此搜索远端候选条目并手动指定精确匹配（个人评分与自定义标签仍受保护）。
          </Typography>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
            <TextField
              size="small"
              fullWidth
              label="搜索番号"
              value={query}
              placeholder="例如 SSIS-123"
              onChange={(event) => setQuery(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === 'Enter') {
                  event.preventDefault()
                  void runSearch(query, source)
                }
              }}
            />
            <TextField
              select
              size="small"
              label="来源"
              value={source}
              onChange={(event) => setSource(event.target.value)}
              sx={{ minWidth: { sm: 150 }, flexShrink: 0 }}
            >
              <MenuItem value="">全部已启用</MenuItem>
              <MenuItem value="MetaTube">仅 MetaTube</MenuItem>
              <MenuItem value="JavBus">仅 JavBus</MenuItem>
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
          <FormControlLabel
            control={<Switch checked={overwrite} onChange={(event) => setOverwrite(event.target.checked)}/>}
            label="覆盖现有同步资料（保留个人评分、自定义标签与手工锁定字段）"
          />
          {error && <Alert severity="error">{error}</Alert>}
          {warnings.map((warning, index) => (
            <Alert key={`${warning}-${index}`} severity="warning">{warning}</Alert>
          ))}
          {loading ? (
            <Box sx={{ py: 4, display: 'grid', placeItems: 'center' }}>
              <Stack spacing={1} sx={{ alignItems: 'center' }}>
                <CircularProgress size={26}/>
                <Typography variant="body2" color="text.secondary">正在搜索远端候选条目…</Typography>
              </Stack>
            </Box>
          ) : candidates.length === 0 ? (
            <Paper variant="outlined" sx={{ p: 3, textAlign: 'center', borderRadius: 2 }}>
              <Typography color="text.secondary">
                {error ? '搜索未返回候选。' : '暂无候选结果；可以调整番号或切换来源后重试。'}
              </Typography>
            </Paper>
          ) : (
            <Stack spacing={1} sx={{ maxHeight: 420, overflowY: 'auto', pr: 0.5 }}>
              {candidates.map((candidate) => {
                const key = `${candidate.source}:${candidate.provider}:${candidate.externalId}`
                const busy = applyingKey === key
                return (
                  <Paper key={key} variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                    <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
                      <CandidateCover url={candidate.coverUrl} title={candidate.title}/>
                      <Box sx={{ minWidth: 0, flex: 1 }}>
                        <Typography sx={{ fontWeight: 800, overflowWrap: 'anywhere' }}>
                          {candidate.title || candidate.code || candidate.externalId}
                        </Typography>
                        <Stack direction="row" spacing={0.75} useFlexGap sx={{ mt: 0.75, flexWrap: 'wrap', alignItems: 'center' }}>
                          {candidate.code && <Chip size="small" label={candidate.code}/>}
                          <Chip size="small" variant="outlined" label={`${candidate.source} · ${candidate.provider}`}/>
                          {candidate.releaseDate && <Chip size="small" variant="outlined" label={candidate.releaseDate}/>}
                          {candidate.exactCodeMatch && <Chip size="small" color="success" label="番号完全匹配"/>}
                        </Stack>
                        <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.5, overflowWrap: 'anywhere' }}>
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
      <DialogActions>
        <Button onClick={onClose} disabled={Boolean(applyingKey)}>关闭</Button>
      </DialogActions>
    </Dialog>
  )
}
