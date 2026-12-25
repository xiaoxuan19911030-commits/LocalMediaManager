import AddRoundedIcon from '@mui/icons-material/AddRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import DownloadRoundedIcon from '@mui/icons-material/DownloadRounded'
import HistoryRoundedIcon from '@mui/icons-material/HistoryRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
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
  FormControlLabel,
  IconButton,
  InputAdornment,
  Paper,
  Rating,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useCallback, useEffect, useState } from 'react'
import { appConfirm } from '@/components/AppConfirmDialog'
import { EmptyState, SurfaceSection } from '@/components/ProductComponents'
import { bridge } from '@/services/bridge'
import { showToast } from '@/services/toast'
import type { DeletedMovieHistoryItem, ImportHistoricalDeletedResult } from '@/types/media'

const PAGE_SIZE = 100

function sourceTypeLabel(sourceType: string) {
  if (sourceType === 'Imported') return '只读资料库'
  if (sourceType === 'Manual') return '手动避雷'
  return '标准影片库'
}

function escapeCsvCell(value: string) {
  if (/[",\r\n]/.test(value)) return `"${value.replace(/"/g, '""')}"`
  return value
}

export function DeletedHistoryPanel({ query, onTotalChange }: { query: string; onTotalChange?: (total: number) => void }) {
  const [items, setItems] = useState<DeletedMovieHistoryItem[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const [addOpen, setAddOpen] = useState(false)
  const [codeInput, setCodeInput] = useState('')
  const [titleInput, setTitleInput] = useState('')
  const [actorsInput, setActorsInput] = useState('')
  const [ratingInput, setRatingInput] = useState<number | null>(1)
  const [reasonInput, setReasonInput] = useState('封面党 / 避雷')
  const [addBusy, setAddBusy] = useState(false)

  const [importOpen, setImportOpen] = useState(false)
  const [importLoading, setImportLoading] = useState(false)
  const [importApplying, setImportApplying] = useState(false)
  const [includeAuditLogs, setIncludeAuditLogs] = useState(true)
  const [includeLegacyRatingMemory, setIncludeLegacyRatingMemory] = useState(false)
  const [importPreview, setImportPreview] = useState<ImportHistoricalDeletedResult | null>(null)

  const loadImportPreview = useCallback((audit: boolean, legacy: boolean) => {
    setImportLoading(true)
    bridge.importHistoricalDeletedHistory({
      previewOnly: true,
      includeAuditLogs: audit,
      includeLegacyRatingMemory: legacy,
    })
      .then(setImportPreview)
      .catch((reason: Error) => {
        showToast({ message: reason.message, severity: 'error' })
        setImportPreview(null)
      })
      .finally(() => setImportLoading(false))
  }, [])

  const openImportDialog = () => {
    setImportOpen(true)
    setIncludeAuditLogs(true)
    setIncludeLegacyRatingMemory(false)
    loadImportPreview(true, false)
  }

  const submitHistoricalImport = async () => {
    if (importApplying || !importPreview || importPreview.totalImportable === 0) return
    setImportApplying(true)
    try {
      const res = await bridge.importHistoricalDeletedHistory({
        previewOnly: false,
        includeAuditLogs,
        includeLegacyRatingMemory,
      })
      showToast({ message: res.message, severity: 'success' })
      setImportOpen(false)
      setPage(1)
      load()
    } catch (reason) {
      showToast({ message: (reason as Error).message, severity: 'error' })
    } finally {
      setImportApplying(false)
    }
  }

  useEffect(() => {
    setPage(1)
  }, [query])

  const load = useCallback(() => {
    setLoading(true)
    setError('')
    bridge.deletedHistoryList(query.trim(), PAGE_SIZE, (page - 1) * PAGE_SIZE)
      .then((res) => {
        setItems(res.items)
        setTotal(res.total)
        onTotalChange?.(res.total)
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setLoading(false))
  }, [onTotalChange, page, query])

  useEffect(() => {
    load()
  }, [load])

  const submitManualAdd = async () => {
    const code = codeInput.trim()
    if (!code || addBusy) return
    setAddBusy(true)
    try {
      const created = await bridge.addDeletedHistory({
        code,
        title: titleInput.trim() || undefined,
        actors: actorsInput.trim() || undefined,
        lastRating: ratingInput && ratingInput > 0 ? ratingInput : null,
        reason: reasonInput.trim() || undefined,
      })
      showToast({ message: `已将 ${created.displayCode} 加入已删番号簿。`, severity: 'success' })
      setAddOpen(false)
      setCodeInput('')
      setTitleInput('')
      setActorsInput('')
      setRatingInput(1)
      setReasonInput('封面党 / 避雷')
      setPage(1)
      load()
    } catch (reason) {
      showToast({ message: (reason as Error).message, severity: 'error' })
    } finally {
      setAddBusy(false)
    }
  }

  const removeOne = async (item: DeletedMovieHistoryItem) => {
    if (busy) return
    setBusy(true)
    try {
      await bridge.removeDeletedHistory(item.id)
      setItems((prev) => prev.filter((x) => x.id !== item.id))
      setTotal((prev) => {
        const next = Math.max(0, prev - 1)
        onTotalChange?.(next)
        return next
      })
      showToast({ message: `已移出 ${item.displayCode}。`, severity: 'success' })
    } catch (reason) {
      showToast({ message: (reason as Error).message, severity: 'error' })
    } finally {
      setBusy(false)
    }
  }

  const clearAll = async () => {
    if (busy || total === 0) return
    const confirmed = await appConfirm({
      title: '清空已删番号簿？',
      message: `确定清空全部 ${total} 条已删番号记录吗？此操作仅清除记录簿本身，不影响现有媒体库与磁盘文件。`,
      confirmText: '确认清空',
      tone: 'error',
    })
    if (!confirmed) return
    setBusy(true)
    try {
      const res = await bridge.clearDeletedHistory()
      setItems([])
      setTotal(0)
      onTotalChange?.(0)
      setPage(1)
      showToast({ message: `已清空 ${res.removedCount} 条已删番号记录。`, severity: 'success' })
    } catch (reason) {
      showToast({ message: (reason as Error).message, severity: 'error' })
    } finally {
      setBusy(false)
    }
  }

  const exportCsv = async () => {
    if (busy || total === 0) return
    setBusy(true)
    try {
      const all: DeletedMovieHistoryItem[] = []
      const batchSize = 500
      for (let offset = 0; offset < total; offset += batchSize) {
        const res = await bridge.deletedHistoryList(query.trim(), batchSize, offset)
        all.push(...res.items)
        if (res.items.length < batchSize) break
      }
      const header = ['番号', '标题', '演员', '删前评分', '来源类型', '原媒体库', '备注', '删除时间']
      const lines = [
        header.join(','),
        ...all.map((item) => [
          item.displayCode,
          item.title,
          item.actors,
          item.lastRating ? String(item.lastRating) : '',
          sourceTypeLabel(item.sourceLibraryType),
          item.libraryName,
          item.reason,
          item.deletedAt.slice(0, 19).replace('T', ' '),
        ].map(escapeCsvCell).join(',')),
      ]
      const blob = new Blob(['\uFEFF' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
      const url = URL.createObjectURL(blob)
      const anchor = document.createElement('a')
      anchor.href = url
      anchor.download = `已删番号簿_${new Date().toISOString().slice(0, 10)}.csv`
      anchor.click()
      window.setTimeout(() => URL.revokeObjectURL(url), 1000)
      showToast({ message: `已导出 ${all.length} 条记录。`, severity: 'success' })
    } catch (reason) {
      showToast({ message: (reason as Error).message, severity: 'error' })
    } finally {
      setBusy(false)
    }
  }

  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE))

  return (
    <Stack spacing={1.5}>
      <SurfaceSection
        title={`已删番号簿（共 ${total.toLocaleString()} 条）`}
        description="独立轻量记录表，不留磁盘 .nfo 或空文件夹、不膨胀主库；标准库删片默认记录（只读库可选，普通/文件夹库不记录）。影片墙搜番号时自动提醒，且自动为后续浏览器插件提供已删状态查询。"
        action={
          <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
            <Button size="small" variant="contained" startIcon={<AddRoundedIcon/>} onClick={() => setAddOpen(true)}>
              手动添加避雷
            </Button>
            <Button size="small" variant="outlined" startIcon={<HistoryRoundedIcon/>} disabled={busy} onClick={openImportDialog}>
              导入历史删除
            </Button>
            <Button size="small" variant="outlined" startIcon={<DownloadRoundedIcon/>} disabled={busy || total === 0} onClick={() => void exportCsv()}>
              导出 CSV
            </Button>
            <Button size="small" variant="outlined" color="error" startIcon={<DeleteSweepRoundedIcon/>} disabled={busy || total === 0} onClick={() => void clearAll()}>
              清空全部
            </Button>
          </Stack>
        }
      >
        {error && <Alert severity="error" sx={{ mb: 1.5 }}>{error}</Alert>}
        {loading ? (
          <Box sx={{ minHeight: 200, display: 'grid', placeItems: 'center' }}>
            <CircularProgress size={26}/>
          </Box>
        ) : items.length === 0 ? (
          <EmptyState
            title={query.trim() ? '未找到匹配的已删番号' : '已删番号簿暂无记录'}
            description={query.trim()
              ? '当前关键词没有命中已删番号记录。'
              : '以后删除标准影片库中带番号的影片时，会自动将番号与删前评分记录于此；也可以点右上角「手动添加避雷」预先录入。'}
          />
        ) : (
          <Stack spacing={1.25}>
            <TableContainer component={Paper} variant="outlined" sx={{ borderRadius: 2 }}>
              <Table size="small">
                <TableHead>
                  <TableRow>
                    <TableCell sx={{ fontWeight: 750, whiteSpace: 'nowrap' }}>番号</TableCell>
                    <TableCell sx={{ fontWeight: 750 }}>标题 / 演员</TableCell>
                    <TableCell sx={{ fontWeight: 750, whiteSpace: 'nowrap' }}>删前评分</TableCell>
                    <TableCell sx={{ fontWeight: 750, whiteSpace: 'nowrap' }}>来源与备注</TableCell>
                    <TableCell sx={{ fontWeight: 750, whiteSpace: 'nowrap' }}>删除日期</TableCell>
                    <TableCell align="right" sx={{ fontWeight: 750, whiteSpace: 'nowrap' }}>操作</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {items.map((item) => (
                    <TableRow key={item.id} hover>
                      <TableCell sx={{ fontFamily: 'ui-monospace, monospace', fontWeight: 800, whiteSpace: 'nowrap' }}>
                        {item.displayCode}
                      </TableCell>
                      <TableCell sx={{ maxWidth: 360 }}>
                        <Typography variant="body2" noWrap title={item.title || undefined}>
                          {item.title || '—'}
                        </Typography>
                        {item.actors && (
                          <Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block' }} title={item.actors}>
                            {item.actors}
                          </Typography>
                        )}
                      </TableCell>
                      <TableCell sx={{ whiteSpace: 'nowrap' }}>
                        {item.lastRating && item.lastRating > 0
                          ? <Chip size="small" color="warning" variant="outlined" label={`${item.lastRating} ★`} sx={{ fontWeight: 700, height: 22 }}/>
                          : <Typography variant="caption" color="text.secondary">未评分</Typography>}
                      </TableCell>
                      <TableCell>
                        <Stack direction="row" spacing={0.5} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                          <Chip size="small" variant="outlined" label={sourceTypeLabel(item.sourceLibraryType)} sx={{ height: 20, fontSize: '0.7rem' }}/>
                          {item.libraryName && <Typography variant="caption" color="text.secondary">{item.libraryName}</Typography>}
                          {item.reason && <Typography variant="caption" color="text.secondary">· {item.reason}</Typography>}
                        </Stack>
                      </TableCell>
                      <TableCell sx={{ whiteSpace: 'nowrap' }}>
                        <Typography variant="caption" color="text.secondary">
                          {item.deletedAt ? item.deletedAt.slice(0, 10) : '—'}
                        </Typography>
                      </TableCell>
                      <TableCell align="right" sx={{ whiteSpace: 'nowrap' }}>
                        <Tooltip title="从已删番号簿移出">
                          <span>
                            <IconButton size="small" color="error" disabled={busy} onClick={() => void removeOne(item)}>
                              <DeleteOutlineRoundedIcon fontSize="small"/>
                            </IconButton>
                          </span>
                        </Tooltip>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </TableContainer>
            {totalPages > 1 && (
              <Stack direction="row" spacing={1} sx={{ justifyContent: 'center', alignItems: 'center' }}>
                <Button size="small" variant="outlined" disabled={page <= 1} onClick={() => setPage(p => Math.max(1, p - 1))}>上一页</Button>
                <Typography variant="caption" color="text.secondary">{page} / {totalPages}</Typography>
                <Button size="small" variant="outlined" disabled={page >= totalPages} onClick={() => setPage(p => Math.min(totalPages, p + 1))}>下一页</Button>
              </Stack>
            )}
          </Stack>
        )}
      </SurfaceSection>

      <Dialog open={addOpen} onClose={addBusy ? undefined : () => setAddOpen(false)} fullWidth maxWidth="xs">
        <DialogTitle>手动添加避雷 / 已删番号</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5} sx={{ mt: 0.5 }}>
            <TextField
              size="small"
              label="番号"
              placeholder="例如：SSIS-001 或 FC2-PPV-123456"
              value={codeInput}
              onChange={(event) => setCodeInput(event.target.value)}
              required
              autoFocus
              fullWidth
            />
            <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
              <Typography variant="body2" color="text.secondary">参考评分：</Typography>
              <Rating
                size="small"
                value={ratingInput}
                onChange={(_, value) => setRatingInput(value)}
              />
              {ratingInput && <Typography variant="caption" color="text.secondary">{ratingInput} 星</Typography>}
            </Stack>
            <TextField
              size="small"
              label="备注（选填）"
              placeholder="例如：封面党、画质差、已阅删除"
              value={reasonInput}
              onChange={(event) => setReasonInput(event.target.value)}
              fullWidth
            />
            <TextField
              size="small"
              label="标题（选填）"
              value={titleInput}
              onChange={(event) => setTitleInput(event.target.value)}
              fullWidth
            />
            <TextField
              size="small"
              label="演员（选填）"
              value={actorsInput}
              onChange={(event) => setActorsInput(event.target.value)}
              fullWidth
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setAddOpen(false)} disabled={addBusy}>取消</Button>
          <Button variant="contained" disabled={addBusy || !codeInput.trim()} onClick={() => void submitManualAdd()}>
            {addBusy ? '保存中…' : '加入番号簿'}
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={importOpen} onClose={importApplying ? undefined : () => setImportOpen(false)} fullWidth maxWidth="sm">
        <DialogTitle>导入历史已删记录</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5}>
            <Typography variant="body2" color="text.secondary">
              自动从数据库既有历史记录中提取标准番号，跳过普通库无番号短视频、当前库内仍存在的影片以及已登记记录，并保留当时的删前评分与删除时间。
            </Typography>
            <Stack spacing={0.75}>
              <FormControlLabel
                control={
                  <Checkbox
                    size="small"
                    checked={includeAuditLogs}
                    disabled={importLoading || importApplying}
                    onChange={(_, checked) => {
                      setIncludeAuditLogs(checked)
                      loadImportPreview(checked, includeLegacyRatingMemory)
                    }}
                  />
                }
                label={
                  <Typography variant="body2" sx={{ fontWeight: 700 }}>
                    历史删除审计记录（OperationAudit · 可导入 {importPreview?.auditCandidates ?? '…'} 条）
                  </Typography>
                }
              />
              <FormControlLabel
                control={
                  <Checkbox
                    size="small"
                    checked={includeLegacyRatingMemory}
                    disabled={importLoading || importApplying}
                    onChange={(_, checked) => {
                      setIncludeLegacyRatingMemory(checked)
                      loadImportPreview(includeAuditLogs, checked)
                    }}
                  />
                }
                label={
                  <Typography variant="body2">
                    同时导入早期旧版评分记忆表（仅限现库已不存在的番号 · 额外 {importPreview?.legacyRatingCandidates ?? '…'} 条）
                  </Typography>
                }
              />
            </Stack>
            {importLoading ? (
              <Stack direction="row" spacing={1} sx={{ alignItems: 'center', py: 1 }}>
                <CircularProgress size={18}/>
                <Typography variant="body2" color="text.secondary">正在扫描历史记录并过滤无番号项…</Typography>
              </Stack>
            ) : importPreview && (
              <Stack spacing={1}>
                <Alert severity={importPreview.totalImportable > 0 ? 'info' : 'success'} sx={{ py: 0.5 }}>
                  {importPreview.message}
                </Alert>
                {importPreview.sampleCodes.length > 0 && (
                  <Box>
                    <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 0.5 }}>
                      待导入示例（前 {importPreview.sampleCodes.length} 个）：
                    </Typography>
                    <Stack direction="row" spacing={0.5} useFlexGap sx={{ flexWrap: 'wrap' }}>
                      {importPreview.sampleCodes.map((code) => (
                        <Chip key={code} size="small" variant="outlined" label={code} sx={{ fontFamily: 'ui-monospace, monospace', fontSize: '0.72rem' }}/>
                      ))}
                    </Stack>
                  </Box>
                )}
              </Stack>
            )}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setImportOpen(false)} disabled={importApplying}>取消</Button>
          <Button
            variant="contained"
            disabled={importLoading || importApplying || !importPreview || importPreview.totalImportable === 0}
            onClick={() => void submitHistoricalImport()}
          >
            {importApplying ? '导入中…' : `确认导入 ${importPreview?.totalImportable ?? 0} 条`}
          </Button>
        </DialogActions>
      </Dialog>
    </Stack>
  )
}

export function DeletedHistoryDialog({
  open,
  onClose,
  initialQuery = '',
  onTotalChange,
}: {
  open: boolean
  onClose: () => void
  initialQuery?: string
  onTotalChange?: (total: number) => void
}) {
  const [searchInput, setSearchInput] = useState(initialQuery)
  const [debouncedQuery, setDebouncedQuery] = useState(initialQuery)

  useEffect(() => {
    if (open) {
      setSearchInput(initialQuery)
      setDebouncedQuery(initialQuery)
    }
  }, [initialQuery, open])

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedQuery(searchInput.trim()), 200)
    return () => window.clearTimeout(timer)
  }, [searchInput])

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="md">
      <DialogTitle sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1.5, flexWrap: 'wrap' }}>
        <span>已删番号簿</span>
        <TextField
          size="small"
          placeholder="搜索番号、标题、演员、备注"
          value={searchInput}
          onChange={(event) => setSearchInput(event.target.value)}
          sx={{ width: { xs: '100%', sm: 260 } }}
          slotProps={{
            input: {
              startAdornment: (
                <InputAdornment position="start">
                  <SearchRoundedIcon fontSize="small"/>
                </InputAdornment>
              ),
            },
          }}
        />
      </DialogTitle>
      <DialogContent dividers>
        {open && <DeletedHistoryPanel query={debouncedQuery} onTotalChange={onTotalChange}/>}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>关闭</Button>
      </DialogActions>
    </Dialog>
  )
}
