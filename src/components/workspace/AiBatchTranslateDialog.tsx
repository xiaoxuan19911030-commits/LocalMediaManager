import TranslateRoundedIcon from '@mui/icons-material/TranslateRounded'
import {
  Alert,
  Box,
  Button,
  Checkbox,
  Chip,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Divider,
  FormControlLabel,
  LinearProgress,
  MenuItem,
  Paper,
  Stack,
  TextField,
  Typography,
} from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { bridge, LMM_DATA_CHANGED_EVENT } from '@/services/bridge'
import { showToast } from '@/services/toast'
import type { MediaLibrary } from '@/types/media'
import type { AiBatchTranslateItemResult, AiUntranslatedMovieCandidate } from '@/types/settings'

interface AiBatchTranslateDialogProps {
  open: boolean
  configured: boolean
  onClose: () => void
  onCompleted?: () => void
}

const CHUNK_SIZE = 10

export function AiBatchTranslateDialog({ open, configured, onClose, onCompleted }: AiBatchTranslateDialogProps) {
  const [libraries, setLibraries] = useState<MediaLibrary[]>([])
  const [libraryId, setLibraryId] = useState<string>('all')
  const [query, setQuery] = useState('')
  const [items, setItems] = useState<AiUntranslatedMovieCandidate[]>([])
  const [total, setTotal] = useState(0)
  const [selectedIds, setSelectedIds] = useState<Set<number>>(new Set())
  const [translateTitle, setTranslateTitle] = useState(true)
  const [translateDescription, setTranslateDescription] = useState(true)
  const [loading, setLoading] = useState(false)
  const [running, setRunning] = useState(false)
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null)
  const [results, setResults] = useState<AiBatchTranslateItemResult[]>([])
  const [summary, setSummary] = useState<{ model: string; translated: number; skipped: number; elapsedMs: number } | null>(null)
  const [error, setError] = useState('')
  const abortRef = useRef<AbortController | null>(null)
  const loadSeqRef = useRef(0)

  const loadCandidates = useCallback(async (libValue: string, queryText: string) => {
    const seq = ++loadSeqRef.current
    setLoading(true)
    setError('')
    try {
      const parsedLib = libValue === 'all' ? undefined : Number(libValue)
      const res = await bridge.aiTranslateCandidates({
        libraryId: parsedLib && Number.isFinite(parsedLib) ? parsedLib : undefined,
        query: queryText.trim() || undefined,
        limit: 100,
        offset: 0,
      })
      if (seq !== loadSeqRef.current) return
      setItems(res.items)
      setTotal(res.total)
      setSelectedIds(new Set(res.items.map(i => i.movieId)))
    } catch (reason) {
      if (seq !== loadSeqRef.current) return
      setError(reason instanceof Error ? reason.message : '加载待翻译影片列表失败。')
    } finally {
      if (seq === loadSeqRef.current) setLoading(false)
    }
  }, [])

  useEffect(() => {
    if (!open) {
      abortRef.current?.abort()
      abortRef.current = null
      return
    }
    setResults([])
    setSummary(null)
    setError('')
    bridge.libraries().then(setLibraries).catch(() => {})
    void loadCandidates(libraryId, query)
  }, [open]) // eslint-disable-line react-hooks/exhaustive-deps

  const allSelected = useMemo(() => items.length > 0 && items.every(item => selectedIds.has(item.movieId)), [items, selectedIds])

  const toggleAll = () => {
    if (allSelected) {
      setSelectedIds(new Set())
    } else {
      setSelectedIds(new Set(items.map(i => i.movieId)))
    }
  }

  const toggleOne = (movieId: number) => {
    setSelectedIds((prev) => {
      const next = new Set(prev)
      if (next.has(movieId)) next.delete(movieId)
      else next.add(movieId)
      return next
    })
  }

  const startBatch = async () => {
    const targetIds = items.filter(item => selectedIds.has(item.movieId)).map(item => item.movieId)
    if (running || targetIds.length === 0 || (!translateTitle && !translateDescription)) return

    abortRef.current?.abort()
    const controller = new AbortController()
    abortRef.current = controller
    setRunning(true)
    setError('')
    setResults([])
    setSummary(null)
    setProgress({ done: 0, total: targetIds.length })

    let done = 0
    let translatedTotal = 0
    let skippedTotal = 0
    let elapsedTotal = 0
    let lastModel = ''
    const accumulated: AiBatchTranslateItemResult[] = []

    try {
      for (let offset = 0; offset < targetIds.length; offset += CHUNK_SIZE) {
        if (controller.signal.aborted) break
        const slice = targetIds.slice(offset, offset + CHUNK_SIZE)
        const res = await bridge.aiTranslateBatch({
          movieIds: slice,
          translateTitle,
          translateDescription,
        }, controller.signal)
        if (controller.signal.aborted) break

        done += slice.length
        translatedTotal += res.translatedCount
        skippedTotal += res.skippedCount
        elapsedTotal += res.elapsedMs
        lastModel = res.model || lastModel
        accumulated.push(...res.results)

        setProgress({ done, total: targetIds.length })
        setResults([...accumulated])
        setSummary({
          model: lastModel,
          translated: translatedTotal,
          skipped: skippedTotal,
          elapsedMs: elapsedTotal,
        })
      }

      if (translatedTotal > 0) {
        window.dispatchEvent(new CustomEvent(LMM_DATA_CHANGED_EVENT))
        onCompleted?.()
        showToast({ message: `批量纯翻译完成：成功更新 ${translatedTotal} 部影片。`, severity: 'success' })
        void loadCandidates(libraryId, query)
      } else if (!controller.signal.aborted) {
        showToast({ message: `本次共检查 ${done} 部影片，无需更新或均已跳过。`, severity: 'info' })
      }
    } catch (reason) {
      if (!controller.signal.aborted) {
        const msg = reason instanceof Error ? reason.message : '批量翻译执行失败。'
        setError(done > 0 ? `${msg}（已完成前 ${done} 部处理）` : msg)
      }
    } finally {
      if (abortRef.current === controller) abortRef.current = null
      setRunning(false)
      setProgress(null)
    }
  }

  const handleClose = () => {
    if (running) {
      abortRef.current?.abort()
    }
    onClose()
  }

  return (
    <Dialog open={open} onClose={handleClose} maxWidth="md" fullWidth>
      <DialogTitle sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1 }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <TranslateRoundedIcon color="primary"/>
          <span>批量标题 / 简介纯翻译</span>
        </Stack>
        <Typography variant="caption" color="text.secondary">
          仅翻译为简体中文并自动保留原片名，不额外联网检索
        </Typography>
      </DialogTitle>

      <DialogContent dividers>
        <Stack spacing={1.5}>
          {!configured && (
            <Alert severity="warning">AI 服务尚未完成配置，请先在右上角「配置 AI 服务」中填写接口与模型后再发起翻译。</Alert>
          )}
          {error && <Alert severity="error">{error}</Alert>}

          {/* Filter & Search Bar */}
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
            <TextField
              select
              size="small"
              label="媒体库"
              value={libraryId}
              disabled={running}
              onChange={(event) => {
                const next = event.target.value
                setLibraryId(next)
                void loadCandidates(next, query)
              }}
              sx={{ minWidth: 160 }}
            >
              <MenuItem value="all">全部媒体库</MenuItem>
              {libraries.map(lib => (
                <MenuItem key={lib.id} value={String(lib.id)}>{lib.name}</MenuItem>
              ))}
            </TextField>

            <TextField
              size="small"
              fullWidth
              label="关键词筛选"
              placeholder="按番号或片名搜索待翻译影片…"
              value={query}
              disabled={running}
              onChange={event => setQuery(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === 'Enter') void loadCandidates(libraryId, query)
              }}
            />

            <Button
              size="small"
              variant="outlined"
              disabled={loading || running}
              onClick={() => void loadCandidates(libraryId, query)}
              sx={{ flexShrink: 0, whiteSpace: 'nowrap' }}
            >
              刷新候选
            </Button>
          </Stack>

          {/* Translation Options & Select All */}
          <Stack direction="row" spacing={1.5} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
            <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
              <FormControlLabel
                control={<Checkbox size="small" checked={allSelected} indeterminate={selectedIds.size > 0 && !allSelected} disabled={running || items.length === 0} onChange={toggleAll}/>}
                label={<Typography variant="body2" sx={{ fontWeight: 700 }}>全选当前 ({selectedIds.size}/{items.length}{total > items.length ? ` · 总待译 ${total}` : ''})</Typography>}
              />
              <FormControlLabel
                control={<Checkbox size="small" checked={translateTitle} disabled={running} onChange={e => setTranslateTitle(e.target.checked)}/>}
                label={<Typography variant="body2">翻译标题</Typography>}
              />
              <FormControlLabel
                control={<Checkbox size="small" checked={translateDescription} disabled={running} onChange={e => setTranslateDescription(e.target.checked)}/>}
                label={<Typography variant="body2">翻译简介</Typography>}
              />
            </Stack>

            {summary && (
              <Typography variant="caption" color="text.secondary">
                {summary.model ? `${summary.model} · ` : ''}已译 {summary.translated} 部 · 跳过 {summary.skipped} 部 · {(summary.elapsedMs / 1000).toFixed(1)}s
              </Typography>
            )}
          </Stack>

          {running && progress && (
            <Stack spacing={0.5}>
              <LinearProgress variant="determinate" value={progress.total > 0 ? (progress.done / progress.total) * 100 : 0}/>
              <Typography variant="caption" color="text.secondary">
                正在批量纯翻译：已完成 {progress.done} / {progress.total} 部（每批 10 部）…
              </Typography>
            </Stack>
          )}

          {/* Candidate List */}
          <Paper variant="outlined" sx={{ maxHeight: 300, overflowY: 'auto', borderRadius: 1.5 }}>
            {loading ? (
              <Stack direction="row" spacing={1} sx={{ py: 4, alignItems: 'center', justifyContent: 'center' }}>
                <CircularProgress size={18}/>
                <Typography variant="body2" color="text.secondary">正在扫描需要翻译的外语标题与简介…</Typography>
              </Stack>
            ) : items.length === 0 ? (
              <Box sx={{ py: 4, px: 2, textAlign: 'center' }}>
                <Typography variant="body2" color="text.secondary">当前筛选条件下没有检测到待翻译的外语标题或简介。</Typography>
              </Box>
            ) : (
              items.map((item, idx) => (
                <Box key={item.movieId}>
                  {idx > 0 && <Divider/>}
                  <Stack
                    direction="row"
                    spacing={1}
                    onClick={() => !running && toggleOne(item.movieId)}
                    sx={{
                      px: 1.5,
                      py: 1,
                      alignItems: 'flex-start',
                      cursor: running ? 'default' : 'pointer',
                      '&:hover': running ? undefined : { bgcolor: 'action.hover' },
                    }}
                  >
                    <Checkbox
                      size="small"
                      checked={selectedIds.has(item.movieId)}
                      disabled={running}
                      sx={{ p: 0.25, mt: 0.2 }}
                    />
                    <Stack spacing={0.25} sx={{ minWidth: 0, flex: 1 }}>
                      <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                        <Typography variant="caption" sx={{ fontFamily: 'monospace', fontWeight: 700, color: 'primary.main' }}>
                          {item.code || `#${item.movieId}`}
                        </Typography>
                        {item.titleNeedsTranslation && <Chip size="small" label="标题" color="info" variant="outlined" sx={{ height: 18, fontSize: '0.68rem' }}/>}
                        {item.descriptionNeedsTranslation && <Chip size="small" label="简介" color="secondary" variant="outlined" sx={{ height: 18, fontSize: '0.68rem' }}/>}
                        {item.libraryName && (
                          <Typography variant="caption" color="text.secondary">· {item.libraryName}</Typography>
                        )}
                      </Stack>
                      <Typography variant="body2" noWrap title={item.title}>
                        {item.title || '（无标题）'}
                      </Typography>
                      {item.descriptionPreview && (
                        <Typography variant="caption" color="text.secondary" noWrap title={item.descriptionPreview}>
                          {item.descriptionPreview}
                        </Typography>
                      )}
                    </Stack>
                  </Stack>
                </Box>
              ))
            )}
          </Paper>

          {/* Execution Results */}
          {results.length > 0 && (
            <Paper variant="outlined" sx={{ maxHeight: 160, overflowY: 'auto', p: 1.25, borderRadius: 1.5, bgcolor: 'background.default' }}>
              <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', mb: 0.5 }}>
                最近执行结果（{results.length}）
              </Typography>
              <Stack spacing={0.5}>
                {results.slice(-20).reverse().map((r) => (
                  <Stack key={r.movieId} direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
                    <Typography variant="caption" sx={{ fontFamily: 'monospace', fontWeight: 700, flexShrink: 0 }}>
                      {r.code || `#${r.movieId}`}
                    </Typography>
                    <Typography variant="caption" color={r.changed ? 'success.main' : 'text.secondary'} noWrap sx={{ flex: 1 }}>
                      {r.newTitle ? `${r.newTitle} · ` : ''}{r.message}
                    </Typography>
                  </Stack>
                ))}
              </Stack>
            </Paper>
          )}
        </Stack>
      </DialogContent>

      <DialogActions sx={{ px: 2.5, py: 1.5 }}>
        {running && (
          <Button
            color="warning"
            onClick={() => abortRef.current?.abort()}
          >
            停止后续批次
          </Button>
        )}
        <Button onClick={handleClose} disabled={running}>
          关闭
        </Button>
        <Button
          variant="contained"
          startIcon={running ? <CircularProgress size={14} color="inherit"/> : <TranslateRoundedIcon/>}
          disabled={!configured || running || selectedIds.size === 0 || (!translateTitle && !translateDescription)}
          onClick={() => void startBatch()}
        >
          {running ? '翻译中…' : `开始批量翻译 (${selectedIds.size})`}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
