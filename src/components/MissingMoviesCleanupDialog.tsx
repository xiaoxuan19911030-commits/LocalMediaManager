import { Alert, Box, Button, Checkbox, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, Paper, Stack, Typography } from '@mui/material'
import { useEffect, useState } from 'react'
import { bridge } from '@/services/bridge'
import { formatVisiblePathsInText, useVisiblePathMappings } from '@/services/visiblePath'
import type { MissingMoviesPurgePreview, MissingMoviesPurgeResult } from '@/types/media'

export interface MissingMoviesCleanupScope {
  query?: string
  libraryId?: number
  actorId?: number
  ratingFilter?: string
  libraryName?: string
}

export function MissingMoviesCleanupDialog({
  open,
  scope,
  onClose,
  onCompleted,
}: {
  open: boolean
  scope?: MissingMoviesCleanupScope
  onClose: () => void
  onCompleted: (result: MissingMoviesPurgeResult) => void
}) {
  const [protectRated, setProtectRated] = useState(true)
  useVisiblePathMappings()
  const [preview, setPreview] = useState<MissingMoviesPurgePreview>()
  const [loading, setLoading] = useState(false)
  const [executing, setExecuting] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    if (!open) {
      setPreview(undefined)
      setError('')
      setLoading(false)
      setExecuting(false)
      setProtectRated(true)
      return
    }
    let active = true
    setLoading(true)
    setError('')
    void bridge.previewMissingMoviesPurge({
      query: scope?.query,
      libraryId: scope?.libraryId,
      actorId: scope?.actorId,
      ratingFilter: scope?.ratingFilter,
      protectRatedOrFavorite: protectRated,
    })
      .then((result) => {
        if (active) setPreview(result)
      })
      .catch((reason: Error) => {
        if (active) setError(reason.message)
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => { active = false }
  }, [open, scope?.actorId, scope?.libraryId, scope?.query, scope?.ratingFilter, protectRated])

  const execute = async () => {
    if (!preview || executing || loading || preview.targetDeleteCount === 0) return
    setExecuting(true)
    setError('')
    try {
      const result = await bridge.executeMissingMoviesPurge({
        query: scope?.query,
        libraryId: scope?.libraryId,
        actorId: scope?.actorId,
        ratingFilter: scope?.ratingFilter,
        protectRatedOrFavorite: protectRated,
        confirmationToken: preview.confirmationToken,
        expectedCount: preview.targetDeleteCount,
      })
      onCompleted(result)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      setExecuting(false)
    }
  }

  return <Dialog open={open} onClose={executing ? undefined : onClose} fullWidth maxWidth="sm">
    <DialogTitle>
      一键清理缺失影片记录
      {scope?.libraryName && <Typography variant="body2" color="text.secondary" sx={{ mt: .25 }}>范围：{scope.libraryName}</Typography>}
    </DialogTitle>
    <DialogContent dividers>
      <Stack spacing={1.5}>
        {loading && !preview && <Stack direction="row" spacing={1} sx={{ alignItems: 'center', py: 2 }}>
          <CircularProgress size={20}/>
          <Typography variant="body2">正在统计缺失影片范围…</Typography>
        </Stack>}
        {preview && <>
          <Alert severity={preview.targetDeleteCount > 0 ? 'warning' : 'info'}>
            当前范围内共命中 <strong>{preview.totalMissingMovies}</strong> 部已无现存视频文件的缺失影片；
            {preview.protectedRatedCount > 0
              ? (protectRated
                ? `其中 ${preview.protectedRatedCount} 部已评分/已收藏将跳过保护，本次计划清理 ${preview.targetDeleteCount} 条记录。`
                : `包含 ${preview.protectedRatedCount} 部已评分/已收藏影片，本次计划全部清理共 ${preview.targetDeleteCount} 条记录。`)
              : `本次计划清理 ${preview.targetDeleteCount} 条记录。`}
          </Alert>
          {preview.byLibrary.length > 0 && <Box>
            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: .75, fontWeight: 700 }}>按媒体库分布（请确认不存在整库离线误扫）</Typography>
            <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap' }}>
              {preview.byLibrary.map((entry) => (
                <Chip key={`${entry.libraryId ?? 'none'}-${entry.libraryName}`} size="small" variant="outlined" label={`${entry.libraryName}：${entry.count} 部`}/>
              ))}
            </Stack>
          </Box>}
          {preview.samplePaths.length > 0 && <Box>
            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: .5, fontWeight: 700 }}>抽样失效路径 / 标题</Typography>
            <Paper variant="outlined" sx={{ p: 1, borderRadius: 1.5, bgcolor: 'action.hover' }}>
              <Stack spacing={.5}>
                {preview.samplePaths.map((sample, index) => (
                  <Typography key={`${index}-${sample}`} variant="caption" sx={{ fontFamily: 'monospace', overflowWrap: 'anywhere' }}>{formatVisiblePathsInText(sample)}</Typography>
                ))}
              </Stack>
            </Paper>
          </Box>}
          <FormControlLabel
            control={<Checkbox checked={protectRated} disabled={loading || executing} onChange={(_, checked) => setProtectRated(checked)}/>}
            label={<Typography variant="body2">保护已评分 / 已收藏影片（跳过 {preview.protectedRatedCount} 部）</Typography>}
          />
          <Stack spacing={.5}>
            {preview.warnings.map((warning) => (
              <Typography key={warning} variant="body2" color="text.secondary">• {warning}</Typography>
            ))}
          </Stack>
        </>}
        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </DialogContent>
    <DialogActions>
      <Button onClick={onClose} disabled={executing}>取消</Button>
      <Button color="error" variant="contained" disabled={loading || executing || !preview || preview.targetDeleteCount === 0} onClick={() => void execute()}>
        {executing ? '清理中…' : `确认清理 ${preview?.targetDeleteCount ?? 0} 条缺失影片记录`}
      </Button>
    </DialogActions>
  </Dialog>
}
