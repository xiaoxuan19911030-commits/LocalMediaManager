import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import CheckCircleRoundedIcon from '@mui/icons-material/CheckCircleRounded'
import ImageSearchRoundedIcon from '@mui/icons-material/ImageSearchRounded'
import OpenInNewRoundedIcon from '@mui/icons-material/OpenInNewRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import SettingsRoundedIcon from '@mui/icons-material/SettingsRounded'
import {
  Alert,
  Box,
  Button,
  Checkbox,
  Chip,
  CircularProgress,
  Collapse,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Divider,
  FormControlLabel,
  Link,
  Paper,
  Stack,
  Switch,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { SmartImage } from '@/components/SmartImage'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge } from '@/services/bridge'
import type { ImageAsset } from '@/types/media'
import type {
  AiImageApplyItem,
  AiImageCandidate,
  AiMovieEnrichApplyResult,
  AiMovieEnrichPreview,
  AiProviderStatus,
  AiVisionLookupResult,
} from '@/types/settings'

function isSafeHttpUrl(raw?: string | null): string | undefined {
  const trimmed = raw?.trim()
  if (!trimmed) return undefined
  try {
    const parsed = new URL(trimmed)
    return parsed.protocol === 'http:' || parsed.protocol === 'https:' ? parsed.toString() : undefined
  } catch {
    return undefined
  }
}

const imageTypeLabels: Record<string, string> = {
  Screenshot: '截图',
  Preview: '剧照',
  Poster: '封面',
  Fanart: '背景图',
  GeneratedCard: '海报卡',
  Thumbnail: '缩略图',
}

const imageTypeOrder = new Map<string, number>([
  ['Screenshot', 0],
  ['Preview', 1],
  ['Poster', 2],
  ['Fanart', 3],
  ['GeneratedCard', 4],
  ['Thumbnail', 5],
])

function AiImageCandidateThumb({ candidate }: { candidate: AiImageCandidate }) {
  const [blobUrl, setBlobUrl] = useState('')
  const [failed, setFailed] = useState(false)
  const [retryNonce, setRetryNonce] = useState(0)

  const token = useMemo(() => {
    const m = candidate.previewUrl?.match(/\/candidate-cover\/([a-f0-9]+)$/i)
    return m?.[1] ?? ''
  }, [candidate.previewUrl])
  const safeSourceUrl = useMemo(() => isSafeHttpUrl(candidate.sourceUrl), [candidate.sourceUrl])

  useEffect(() => {
    setBlobUrl('')
    if (!token) {
      setFailed(true)
      return undefined
    }
    setFailed(false)
    const controller = new AbortController()
    let created = ''
    let cancelled = false
    void bridge.fetchCandidateCoverBlob(token, controller.signal)
      .then((blob) => {
        if (cancelled) return
        if (!blob || blob.size === 0) {
          setFailed(true)
          return
        }
        created = URL.createObjectURL(blob)
        setBlobUrl(created)
      })
      .catch(() => {
        if (!cancelled) setFailed(true)
      })
    return () => {
      cancelled = true
      controller.abort()
      if (created) URL.revokeObjectURL(created)
    }
  }, [token, retryNonce])

  if (!blobUrl || failed) {
    return (
      <Box sx={{ width: '100%', height: '100%', display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', bgcolor: 'action.hover', color: 'text.secondary', px: 1, textAlign: 'center', gap: 0.75 }}>
        <Typography variant="caption" sx={{ lineHeight: 1.35 }}>
          {failed ? '缩略图预览失败' : '加载缩略图…'}
        </Typography>
        {failed && (
          <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center' }} onClick={e => e.stopPropagation()}>
            {token && (
              <Button size="small" variant="outlined" sx={{ minHeight: 22, px: 1, py: 0, fontSize: '0.7rem' }} onClick={() => setRetryNonce(v => v + 1)}>
                重试预览
              </Button>
            )}
            {safeSourceUrl && (
              <Link href={safeSourceUrl} target="_blank" rel="noopener noreferrer" underline="hover" variant="caption" sx={{ fontSize: '0.7rem' }}>
                源站链接
              </Link>
            )}
          </Stack>
        )}
      </Box>
    )
  }

  return (
    <Box
      component="img"
      src={blobUrl}
      alt={candidate.label}
      onError={() => setFailed(true)}
      sx={{ width: '100%', height: '100%', objectFit: 'cover', display: 'block' }}
    />
  )
}

const aiImageKey = (item: Pick<AiImageCandidate, 'type' | 'url'>) => `${item.type}|${item.url}`

type EnrichInnerTab = 'missing' | 'all'

export function AiMovieEnrichDialog({
  open,
  movieId,
  movieLabel,
  aiStatus,
  initialIgnored = false,
  onClose,
  onApplied,
  onOpenSettings,
  onOpenMetadataEditor,
}: {
  open: boolean
  movieId?: number
  movieLabel: string
  aiStatus?: AiProviderStatus
  initialIgnored?: boolean
  onClose: () => void
  onApplied: (result: AiMovieEnrichApplyResult) => void
  onOpenSettings: () => void
  onOpenMetadataEditor?: () => void
}) {
  const [loading, setLoading] = useState(false)
  const [applying, setApplying] = useState(false)
  const [error, setError] = useState('')
  const [preview, setPreview] = useState<AiMovieEnrichPreview>()
  const [selectedFields, setSelectedFields] = useState<Set<string>>(new Set())
  const [editedValues, setEditedValues] = useState<Record<string, string>>({})
  const [selectedActors, setSelectedActors] = useState<Set<string>>(new Set())
  const [selectedTagIds, setSelectedTagIds] = useState<Set<number>>(new Set())
  const [selectedImageKeys, setSelectedImageKeys] = useState<Set<string>>(new Set())
  const [sourcesOpen, setSourcesOpen] = useState(false)
  const [notesExpanded, setNotesExpanded] = useState(false)
  const [emptyFieldsOpen, setEmptyFieldsOpen] = useState(false)
  const [innerTab, setInnerTab] = useState<EnrichInnerTab>('missing')
  const [ignoreChecked, setIgnoreChecked] = useState(Boolean(initialIgnored))

  const configured = Boolean(aiStatus?.configured)

  const hydrateFromPreview = useCallback((res: AiMovieEnrichPreview) => {
    setPreview(res)
    const nextFields = new Set<string>()
    const nextValues: Record<string, string> = {}
    for (const f of res.fields) {
      nextValues[f.key] = f.suggestedValue || f.currentValue || ''
      if (f.defaultSelected && f.suggestedValue.trim()) {
        nextFields.add(f.key)
      }
    }
    setSelectedFields(nextFields)
    setEditedValues(nextValues)
    setSelectedActors(
      res.actors.defaultSelectMissingActors
        ? new Set(res.actors.missingActors)
        : new Set(),
    )
    setSelectedTagIds(new Set())
    setSelectedImageKeys(
      new Set((res.images ?? []).filter(img => img.defaultSelected && !img.isLocked).map(aiImageKey)),
    )
  }, [])

  const runPreview = useCallback(async (force = false) => {
    if (!movieId || !configured) return
    setLoading(true)
    setError('')
    try {
      const res = await bridge.previewMovieAiEnrich(movieId, force)
      hydrateFromPreview(res)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'AI 联网查询失败。')
    } finally {
      setLoading(false)
    }
  }, [configured, hydrateFromPreview, movieId])

  useEffect(() => {
    if (!open) return
    setPreview(undefined)
    setError('')
    setSourcesOpen(false)
    setNotesExpanded(false)
    setEmptyFieldsOpen(false)
    setInnerTab('missing')
    setIgnoreChecked(Boolean(initialIgnored))
    if (configured && movieId) {
      void runPreview(false)
    }
  }, [configured, initialIgnored, movieId, open, runPreview])

  const toggleField = (key: string) => {
    setSelectedFields(prev => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }

  const toggleActor = (name: string) => {
    setSelectedActors(prev => {
      const next = new Set(prev)
      if (next.has(name)) next.delete(name)
      else next.add(name)
      return next
    })
  }

  const toggleTag = (tagId: number) => {
    setSelectedTagIds(prev => {
      const next = new Set(prev)
      if (next.has(tagId)) next.delete(tagId)
      else next.add(tagId)
      return next
    })
  }

  const toggleImage = (img: AiImageCandidate) => {
    if (img.isLocked) return
    const key = aiImageKey(img)
    setSelectedImageKeys(prev => {
      const next = new Set(prev)
      if (next.has(key)) {
        next.delete(key)
        return next
      }
      if (img.type === 'Poster' || img.type === 'Fanart') {
        for (const existing of [...next]) {
          if (existing.startsWith(`${img.type}|`)) next.delete(existing)
        }
      }
      next.add(key)
      return next
    })
  }

  const selectedImagesPayload: AiImageApplyItem[] = useMemo(() => {
    if (!preview?.images?.length || selectedImageKeys.size === 0) return []
    return preview.images
      .filter(img => !img.isLocked && selectedImageKeys.has(aiImageKey(img)))
      .map(img => ({ type: img.type, url: img.url, sourceUrl: img.sourceUrl }))
  }, [preview?.images, selectedImageKeys])

  const hasContentSelection = selectedFields.size > 0
    || selectedActors.size > 0
    || selectedTagIds.size > 0
    || selectedImagesPayload.length > 0
  const ignoreChanged = ignoreChecked !== Boolean(initialIgnored)
  const hasSelection = hasContentSelection || ignoreChanged

  const selectedCount = selectedFields.size
    + selectedActors.size
    + selectedTagIds.size
    + selectedImagesPayload.length

  const submitApply = async () => {
    if (!movieId || !hasSelection || applying) return
    setApplying(true)
    setError('')
    try {
      let applyRes: AiMovieEnrichApplyResult | undefined
      if (hasContentSelection) {
        const fieldsPayload = [...selectedFields]
        if (selectedActors.size > 0 && !fieldsPayload.includes('actors')) {
          fieldsPayload.push('actors')
        }
        const valuesPayload: Record<string, string> = {}
        for (const key of selectedFields) {
          if (key in editedValues) valuesPayload[key] = editedValues[key]
        }
        applyRes = await bridge.applyMovieAiEnrich(movieId, {
          selectedFields: fieldsPayload,
          values: valuesPayload,
          actors: selectedActors.size > 0 ? [...selectedActors] : undefined,
          addTagIds: selectedTagIds.size > 0 ? [...selectedTagIds] : undefined,
          downloadImages: selectedImagesPayload.length > 0 ? selectedImagesPayload : undefined,
        })
      }
      if (ignoreChanged) {
        if (ignoreChecked) await bridge.ignoreMetadataIssues([movieId])
        else await bridge.unignoreMetadataIssues([movieId])
      }
      const fallbackMsg = ignoreChecked ? '已将该影片加入忽略名单。' : '已将该影片移出忽略名单。'
      const combinedRes: AiMovieEnrichApplyResult = applyRes
        ? (ignoreChanged
          ? { ...applyRes, changed: true, message: `${applyRes.message}（${ignoreChecked ? '已加入忽略名单' : '已取消忽略'}）` }
          : applyRes)
        : { changed: true, appliedFields: [], addedTags: 0, message: fallbackMsg }
      onApplied(combinedRes)
      onClose()
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '应用 AI 补全结果失败。')
    } finally {
      setApplying(false)
    }
  }

  return (
    <Dialog open={open} onClose={() => !applying && onClose()} fullWidth maxWidth="md">
      <DialogTitle>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center', minWidth: 0 }}>
            <AutoAwesomeRoundedIcon color="primary"/>
            <Typography variant="h6" sx={{ fontWeight: 800 }} noWrap>
              {`AI 智能补全与翻译 · ${movieLabel}`}
            </Typography>
          </Stack>
          {configured && (
            <Button
              size="small"
              variant="outlined"
              startIcon={<RefreshRoundedIcon/>}
              disabled={loading || applying}
              onClick={() => void runPreview(true)}
            >
              重新联网查询
            </Button>
          )}
        </Stack>
      </DialogTitle>
      <DialogContent dividers>
        {!configured ? (
          <Alert
            severity="warning"
            action={
              <Button color="inherit" size="small" startIcon={<SettingsRoundedIcon/>} onClick={() => { onClose(); onOpenSettings() }}>
                前往配置 AI
              </Button>
            }
          >
            AI Provider 尚未启用或缺少 Base URL / API Key / 模型名称。请先前往「AI 智能助手 → 配置 AI 服务」完成配置。
          </Alert>
        ) : (
          <Stack spacing={1.75}>
            {loading && (
              <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center', py: 3, justifyContent: 'center' }}>
                <CircularProgress size={22}/>
                <Typography variant="body2" color="text.secondary">
                  正在调用 {aiStatus?.model || 'AI'} 检索并生成补全与中文翻译预览…
                </Typography>
              </Stack>
            )}
            {error && <Alert severity="error">{error}</Alert>}
            {preview && !loading && (() => {
              const missingFields = preview.fields.filter(f => f.isMissing)
              const suggestedMissingFields = missingFields.filter(f => Boolean(f.suggestedValue?.trim()) || selectedFields.has(f.key))
              const emptyMissingFields = missingFields.filter(f => !suggestedMissingFields.includes(f))
              const unassignedTags = preview.tags.filter(t => !t.alreadyAssigned)
              const missingImageCandidates = (preview.images ?? []).filter(img => img.isMissing && !img.isLocked)
              const missingTabEmpty = missingFields.length === 0
                && preview.actors.missingActors.length === 0
                && unassignedTags.length === 0
                && missingImageCandidates.length === 0
              const missingTotalCount = missingFields.length
                + preview.actors.missingActors.length
                + unassignedTags.length
                + missingImageCandidates.length
              const longNotes = Boolean(preview.notes && (preview.notes.length > 96 || preview.notes.includes('\n')))
              const fieldByKey = new Map(preview.fields.map(f => [f.key, f]))

              const renderFieldRow = (field: typeof preview.fields[number]) => {
                const checked = selectedFields.has(field.key)
                const currentVal = editedValues[field.key] ?? ''
                return (
                  <Paper key={field.key} variant="outlined" sx={{ p: 1, borderRadius: 1.75 }}>
                    <Stack spacing={0.6}>
                      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
                        <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', minWidth: 140, flexShrink: 0 }}>
                          <FormControlLabel
                            control={<Checkbox size="small" checked={checked} onChange={() => toggleField(field.key)}/>}
                            label={<Typography variant="body2" sx={{ fontWeight: 750 }}>{field.label}</Typography>}
                            sx={{ m: 0 }}
                          />
                          <Chip
                            size="small"
                            label={field.isMissing ? '缺失' : '已有'}
                            color={field.isMissing ? 'warning' : 'default'}
                            variant="outlined"
                            sx={{ height: 20, fontSize: '0.68rem' }}
                          />
                        </Stack>
                        {field.key !== 'description' && (
                          <TextField
                            size="small"
                            fullWidth
                            value={currentVal}
                            placeholder="可手工输入后勾选"
                            onChange={event => {
                              const nextVal = event.target.value
                              setEditedValues(prev => ({ ...prev, [field.key]: nextVal }))
                              if (nextVal.trim() && !selectedFields.has(field.key)) {
                                setSelectedFields(prev => new Set(prev).add(field.key))
                              }
                            }}
                          />
                        )}
                      </Stack>
                      {!field.isMissing && field.currentValue && (
                        <Typography variant="caption" color="text.secondary" noWrap title={field.currentValue}>
                          {`现值：${field.currentValue}`}
                        </Typography>
                      )}
                      {field.key === 'description' && (
                        <TextField
                          size="small"
                          fullWidth
                          multiline
                          minRows={2}
                          maxRows={4}
                          value={currentVal}
                          placeholder="可手工输入简介后勾选"
                          onChange={event => {
                            const nextVal = event.target.value
                            setEditedValues(prev => ({ ...prev, [field.key]: nextVal }))
                            if (nextVal.trim() && !selectedFields.has(field.key)) {
                              setSelectedFields(prev => new Set(prev).add(field.key))
                            }
                          }}
                        />
                      )}
                    </Stack>
                  </Paper>
                )
              }

              const renderNfoFieldCell = (key: string, placeholder = '可选') => {
                const field = fieldByKey.get(key)
                if (!field) return null
                const checked = selectedFields.has(field.key)
                const currentVal = editedValues[field.key] ?? ''
                return (
                  <Box key={field.key}>
                    <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 0.35 }}>
                      <FormControlLabel
                        sx={{ m: 0 }}
                        control={<Checkbox size="small" sx={{ p: 0.25, mr: 0.5 }} checked={checked} onChange={() => toggleField(field.key)}/>}
                        label={<Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>{field.label}</Typography>}
                      />
                      <Chip
                        size="small"
                        label={field.isMissing ? '缺失' : '已有'}
                        color={field.isMissing ? 'warning' : 'default'}
                        variant="outlined"
                        sx={{ height: 18, fontSize: '0.65rem' }}
                      />
                    </Stack>
                    <TextField
                      size="small"
                      fullWidth
                      multiline={key === 'description'}
                      minRows={key === 'description' ? 3 : undefined}
                      maxRows={key === 'description' ? 5 : undefined}
                      placeholder={placeholder}
                      value={currentVal}
                      onChange={event => {
                        const nextVal = event.target.value
                        setEditedValues(prev => ({ ...prev, [field.key]: nextVal }))
                        if (nextVal.trim() && !selectedFields.has(field.key)) {
                          setSelectedFields(prev => new Set(prev).add(field.key))
                        }
                      }}
                    />
                    {!field.isMissing && field.currentValue && (
                      <Typography variant="caption" color="text.secondary" noWrap title={field.currentValue} sx={{ display: 'block', mt: 0.25 }}>
                        {`现值：${field.currentValue}`}
                      </Typography>
                    )}
                  </Box>
                )
              }

              const visibleTags = innerTab === 'missing' ? unassignedTags : preview.tags
              const visibleImages = innerTab === 'missing' ? missingImageCandidates : (preview.images ?? [])

              return (
                <>
                  {/* Compact Metadata Strip + Collapsible Sources */}
                  <Paper variant="outlined" sx={{ p: 1.25, borderRadius: 2, bgcolor: 'action.hover' }}>
                    <Stack spacing={1}>
                      <Stack direction="row" spacing={0.75} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                        <Stack direction="row" spacing={0.65} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                          <Chip size="small" label={preview.model} variant="outlined" sx={{ fontFamily: 'monospace', fontWeight: 700, height: 22 }}/>
                          <StatusBadge label={preview.fromCache ? '缓存命中' : '实时查询'} tone={preview.fromCache ? 'neutral' : 'success'}/>
                          <Chip size="small" label={`置信度 ${Math.round(preview.confidence * 100)}%`} color="primary" variant="outlined" sx={{ height: 22 }}/>
                          <Chip size="small" label={`${(preview.elapsedMs / 1000).toFixed(1)}s`} variant="outlined" sx={{ height: 22 }}/>
                        </Stack>
                        {preview.sources.length > 0 && (
                          <Button
                            size="small"
                            variant="outlined"
                            sx={{ minHeight: 24, px: 1, fontSize: '0.74rem' }}
                            onClick={() => setSourcesOpen(v => !v)}
                          >
                            {`参考来源 (${preview.sources.length}) ${sourcesOpen ? '▴' : '▾'}`}
                          </Button>
                        )}
                      </Stack>

                      <Collapse in={sourcesOpen} unmountOnExit>
                        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0, 1fr))' }, gap: 0.75, pt: 0.5 }}>
                          {preview.sources.map((src, idx) => {
                            const safeUrl = isSafeHttpUrl(src.url)
                            if (!safeUrl) return null
                            let hostText = src.title || safeUrl
                            let pathText = ''
                            try {
                              const parsed = new URL(safeUrl)
                              hostText = parsed.hostname
                              pathText = parsed.pathname + parsed.search
                            } catch { /* fallback to title/url */ }
                            return (
                              <Link
                                key={`${safeUrl}-${idx}`}
                                href={safeUrl}
                                target="_blank"
                                rel="noopener noreferrer"
                                underline="none"
                                sx={{
                                  display: 'flex',
                                  alignItems: 'center',
                                  justifyContent: 'space-between',
                                  gap: 1,
                                  px: 1,
                                  py: 0.5,
                                  borderRadius: 1.25,
                                  border: 1,
                                  borderColor: 'divider',
                                  bgcolor: 'background.paper',
                                  color: 'text.primary',
                                  minWidth: 0,
                                  '&:hover': { borderColor: 'primary.main' },
                                }}
                              >
                                <Typography variant="caption" noWrap sx={{ fontWeight: 700, minWidth: 0 }}>{hostText}</Typography>
                                <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', minWidth: 0 }}>
                                  {pathText && <Typography variant="caption" color="text.secondary" noWrap sx={{ maxWidth: 140 }}>{pathText}</Typography>}
                                  <OpenInNewRoundedIcon sx={{ fontSize: 12, color: 'text.secondary', flexShrink: 0 }}/>
                                </Stack>
                              </Link>
                            )
                          })}
                        </Box>
                      </Collapse>

                      {preview.notes && (
                        <Box sx={{ display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', gap: 1, px: 1.25, py: 0.75, borderRadius: 1.5, border: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>
                          <Typography
                            variant="caption"
                            color="text.secondary"
                            sx={notesExpanded ? { flex: 1, lineHeight: 1.5 } : {
                              flex: 1,
                              lineHeight: 1.5,
                              display: '-webkit-box',
                              WebkitLineClamp: 2,
                              WebkitBoxOrient: 'vertical',
                              overflow: 'hidden',
                            }}
                          >
                            {preview.notes}
                          </Typography>
                          {longNotes && (
                            <Button size="small" variant="text" sx={{ minWidth: 0, p: 0, fontSize: '0.74rem', flexShrink: 0 }} onClick={() => setNotesExpanded(v => !v)}>
                              {notesExpanded ? '收起' : '展开'}
                            </Button>
                          )}
                        </Box>
                      )}
                    </Stack>
                  </Paper>

                  {/* Two Filter Tabs: 缺项 (default) / 全部 (NFO layout reuse) */}
                  <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between' }}>
                    <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                      {([
                        { key: 'missing', label: `缺项 (${missingTotalCount})` },
                        { key: 'all', label: '全部（NFO 视图）' },
                      ] as Array<{ key: EnrichInnerTab; label: string }>).map(tab => (
                        <Chip
                          key={tab.key}
                          clickable
                          size="small"
                          label={tab.label}
                          color={innerTab === tab.key ? 'primary' : 'default'}
                          variant={innerTab === tab.key ? 'filled' : 'outlined'}
                          onClick={() => setInnerTab(tab.key)}
                        />
                      ))}
                    </Stack>
                    {innerTab === 'all' && onOpenMetadataEditor && (
                      <Button
                        size="small"
                        variant="text"
                        onClick={() => { onClose(); onOpenMetadataEditor() }}
                        sx={{ minHeight: 24, px: 1, fontSize: '0.74rem' }}
                      >
                        打开完整 NFO / 高级编辑…
                      </Button>
                    )}
                  </Stack>

                  {innerTab === 'missing' ? (
                    missingTabEmpty ? (
                      <Alert severity="success">
                        当前影片核心资料与图片均已齐全，可切换到「全部（NFO 视图）」查看或覆盖编辑完整元数据。
                      </Alert>
                    ) : (
                      <Stack spacing={1.25}>
                        {missingFields.length > 0 && (
                          <Stack spacing={0.75}>
                            <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>缺失资料建议</Typography>
                            {suggestedMissingFields.map(renderFieldRow)}
                            {emptyMissingFields.length > 0 && (
                              <Paper variant="outlined" sx={{ p: 1, borderRadius: 1.75, borderStyle: 'dashed' }}>
                                <Button
                                  size="small"
                                  fullWidth
                                  sx={{ justifyContent: 'space-between', color: 'text.secondary', fontSize: '0.75rem' }}
                                  onClick={() => setEmptyFieldsOpen(v => !v)}
                                >
                                  <span>{`${emptyFieldsOpen ? '▾' : '▸'} 展开 ${emptyMissingFields.length} 个 AI 未给出建议的缺失项（${emptyMissingFields.map(f => f.label).join('、')}）`}</span>
                                  <span>{emptyFieldsOpen ? '收起' : '点此手动填'}</span>
                                </Button>
                                <Collapse in={emptyFieldsOpen} unmountOnExit>
                                  <Stack spacing={0.75} sx={{ pt: 1 }}>
                                    {emptyMissingFields.map(renderFieldRow)}
                                  </Stack>
                                </Collapse>
                              </Paper>
                            )}
                          </Stack>
                        )}

                        {(preview.actors.missingActors.length > 0 || unassignedTags.length > 0) && (
                          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: preview.actors.missingActors.length > 0 && unassignedTags.length > 0 ? '1fr 1fr' : '1fr' }, gap: 1.25 }}>
                            {preview.actors.missingActors.length > 0 && (
                              <Paper variant="outlined" sx={{ p: 1.15, borderRadius: 2 }}>
                                <Stack spacing={0.75}>
                                  <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>演员补充</Typography>
                                  <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
                                    {preview.actors.missingActors.map(actorName => {
                                      const active = selectedActors.has(actorName)
                                      return (
                                        <Chip
                                          key={actorName}
                                          size="small"
                                          clickable
                                          label={actorName}
                                          color={active ? 'primary' : 'default'}
                                          variant={active ? 'filled' : 'outlined'}
                                          onClick={() => toggleActor(actorName)}
                                        />
                                      )
                                    })}
                                  </Box>
                                </Stack>
                              </Paper>
                            )}

                            {unassignedTags.length > 0 && (
                              <Paper variant="outlined" sx={{ p: 1.15, borderRadius: 2 }}>
                                <Stack spacing={0.75}>
                                  <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
                                    <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>现有库标签匹配（默认不勾选）</Typography>
                                    <Typography variant="caption" color="text.secondary">悬停查看大类</Typography>
                                  </Stack>
                                  <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
                                    {unassignedTags.map(tag => {
                                      const active = selectedTagIds.has(tag.id)
                                      const tagChip = (
                                        <Chip
                                          size="small"
                                          clickable
                                          label={tag.name}
                                          color={active ? 'primary' : 'default'}
                                          variant={active ? 'filled' : 'outlined'}
                                          onClick={() => toggleTag(tag.id)}
                                        />
                                      )
                                      return tag.categoryName ? (
                                        <Tooltip key={tag.id} title={`所属大类：${tag.categoryName}`}>
                                          <span>{tagChip}</span>
                                        </Tooltip>
                                      ) : (
                                        <Box key={tag.id} component="span">{tagChip}</Box>
                                      )
                                    })}
                                  </Box>
                                </Stack>
                              </Paper>
                            )}
                          </Box>
                        )}

                        {visibleImages.length > 0 && (
                          <Paper variant="outlined" sx={{ p: 1.15, borderRadius: 2 }}>
                            <Stack spacing={1}>
                              <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>
                                {`缺失图片候选（来自来源网页 / 公开站 · 已选 ${selectedImagesPayload.length}）`}
                              </Typography>
                              <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(150px, 1fr))', gap: 1 }}>
                                {visibleImages.map(img => {
                                  const key = aiImageKey(img)
                                  const checked = selectedImageKeys.has(key)
                                  return (
                                    <Box
                                      key={key}
                                      onClick={() => toggleImage(img)}
                                      sx={{
                                        position: 'relative',
                                        aspectRatio: '16 / 10',
                                        borderRadius: 1.5,
                                        overflow: 'hidden',
                                        cursor: 'pointer',
                                        border: 2,
                                        borderColor: checked ? 'primary.main' : 'divider',
                                      }}
                                    >
                                      <AiImageCandidateThumb candidate={img}/>
                                      <Chip
                                        size="small"
                                        label={checked ? `✓ ${img.label}` : img.label}
                                        color={checked ? 'primary' : 'default'}
                                        sx={{ position: 'absolute', top: 6, left: 6, height: 22, fontSize: '0.7rem', fontWeight: 700 }}
                                      />
                                      <Chip
                                        size="small"
                                        label="缺失"
                                        color="warning"
                                        sx={{ position: 'absolute', bottom: 6, right: 6, height: 20, fontSize: '0.68rem', fontWeight: 700 }}
                                      />
                                    </Box>
                                  )
                                })}
                              </Box>
                            </Stack>
                          </Paper>
                        )}
                      </Stack>
                    )
                  ) : (
                    <Stack spacing={1.5}>
                      <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                        <Stack spacing={1.5}>
                          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '180px minmax(0,1fr)' }, gap: 1.5 }}>
                            {renderNfoFieldCell('code', '可选')}
                            {renderNfoFieldCell('title', '影片标题')}
                          </Box>
                          {renderNfoFieldCell('originalTitle', '外语原名')}
                          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0,1fr))', md: 'repeat(4, minmax(0,1fr))' }, gap: 1.5 }}>
                            {renderNfoFieldCell('releaseDate', 'YYYY-MM-DD')}
                            {renderNfoFieldCell('studio', '厂商 / 卖家')}
                            {renderNfoFieldCell('director', '导演')}
                            {renderNfoFieldCell('series', '系列')}
                          </Box>
                          {renderNfoFieldCell('description', '剧情简介')}
                        </Stack>
                      </Paper>

                      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: '1fr 1fr' }, gap: 1.25 }}>
                        <Paper variant="outlined" sx={{ p: 1.15, borderRadius: 2 }}>
                          <Stack spacing={0.75}>
                            <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>演员补充（保留原有演员）</Typography>
                            {preview.actors.currentActors.length > 0 && (
                              <Typography variant="caption" color="text.secondary">
                                {`已有演员：${preview.actors.currentActors.join('、')}`}
                              </Typography>
                            )}
                            {preview.actors.missingActors.length === 0 ? (
                              <Typography variant="caption" color="text.secondary">无额外缺失演员建议。</Typography>
                            ) : (
                              <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
                                {preview.actors.missingActors.map(actorName => {
                                  const active = selectedActors.has(actorName)
                                  return (
                                    <Chip
                                      key={actorName}
                                      size="small"
                                      clickable
                                      label={actorName}
                                      color={active ? 'primary' : 'default'}
                                      variant={active ? 'filled' : 'outlined'}
                                      onClick={() => toggleActor(actorName)}
                                    />
                                  )
                                })}
                              </Box>
                            )}
                          </Stack>
                        </Paper>

                        <Paper variant="outlined" sx={{ p: 1.15, borderRadius: 2 }}>
                          <Stack spacing={0.75}>
                            <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
                              <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>现有库标签匹配（默认不勾选）</Typography>
                              {visibleTags.length > 0 && (
                                <Typography variant="caption" color="text.secondary">悬停查看大类</Typography>
                              )}
                            </Stack>
                            {visibleTags.length === 0 ? (
                              <Typography variant="caption" color="text.secondary">未匹配到影片库现有自定义标签。</Typography>
                            ) : (
                              <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
                                {visibleTags.map(tag => {
                                  const active = selectedTagIds.has(tag.id)
                                  const tagChip = (
                                    <Chip
                                      size="small"
                                      clickable={!tag.alreadyAssigned}
                                      disabled={tag.alreadyAssigned}
                                      icon={tag.alreadyAssigned ? <CheckCircleRoundedIcon/> : undefined}
                                      label={`${tag.name}${tag.alreadyAssigned ? '（已有）' : ''}`}
                                      color={tag.alreadyAssigned ? 'default' : active ? 'primary' : 'default'}
                                      variant={active || tag.alreadyAssigned ? 'filled' : 'outlined'}
                                      onClick={() => !tag.alreadyAssigned && toggleTag(tag.id)}
                                    />
                                  )
                                  return tag.categoryName ? (
                                    <Tooltip key={tag.id} title={`所属大类：${tag.categoryName}`}>
                                      <span>{tagChip}</span>
                                    </Tooltip>
                                  ) : (
                                    <Box key={tag.id} component="span">{tagChip}</Box>
                                  )
                                })}
                              </Box>
                            )}
                          </Stack>
                        </Paper>
                      </Box>

                      <Paper variant="outlined" sx={{ p: 1.15, borderRadius: 2 }}>
                        <Stack spacing={1}>
                          <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>
                            {`图片补缺候选（来自来源网页 / 公开站，不覆盖锁定图 · 已选 ${selectedImagesPayload.length}）`}
                          </Typography>
                          {visibleImages.length === 0 ? (
                            <Typography variant="caption" color="text.secondary">
                              暂未从来源网页或公开官方站提取到可用候选图片。
                            </Typography>
                          ) : (
                            <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(150px, 1fr))', gap: 1 }}>
                              {visibleImages.map(img => {
                                const key = aiImageKey(img)
                                const checked = selectedImageKeys.has(key)
                                return (
                                  <Box
                                    key={key}
                                    onClick={() => toggleImage(img)}
                                    sx={{
                                      position: 'relative',
                                      aspectRatio: '16 / 10',
                                      borderRadius: 1.5,
                                      overflow: 'hidden',
                                      cursor: img.isLocked ? 'not-allowed' : 'pointer',
                                      border: 2,
                                      borderColor: checked ? 'primary.main' : 'divider',
                                      opacity: img.isLocked ? 0.55 : 1,
                                    }}
                                  >
                                    <AiImageCandidateThumb candidate={img}/>
                                    <Chip
                                      size="small"
                                      label={checked ? `✓ ${img.label}` : img.label}
                                      color={checked ? 'primary' : 'default'}
                                      sx={{ position: 'absolute', top: 6, left: 6, height: 22, fontSize: '0.7rem', fontWeight: 700 }}
                                    />
                                    <Chip
                                      size="small"
                                      label={img.isLocked ? '已锁定保护' : img.isMissing ? '缺失' : '已有'}
                                      color={img.isLocked ? 'default' : img.isMissing ? 'warning' : 'default'}
                                      sx={{ position: 'absolute', bottom: 6, right: 6, height: 20, fontSize: '0.68rem', fontWeight: 700 }}
                                    />
                                  </Box>
                                )
                              })}
                            </Box>
                          )}
                        </Stack>
                      </Paper>
                    </Stack>
                  )}
                </>
              )
            })()}
          </Stack>
        )}
      </DialogContent>
      <DialogActions sx={{ justifyContent: 'space-between', px: 2.5, py: 1.25, flexWrap: 'wrap', gap: 1 }}>
        <FormControlLabel
          sx={{ m: 0, mr: 'auto' }}
          control={<Switch size="small" color="warning" checked={ignoreChecked} disabled={loading || applying} onChange={(_, checked) => setIgnoreChecked(checked)}/>}
          label={
            <Box>
              <Typography variant="body2" sx={{ fontWeight: 700, fontSize: '0.82rem' }}>加入忽略名单</Typography>
              <Typography variant="caption" color="text.secondary" sx={{ display: 'block', lineHeight: 1.2 }}>
                无法补全时打开，问题中心不再计入缺项
              </Typography>
            </Box>
          }
        />
        <Stack direction="row" spacing={1}>
          <Button onClick={onClose} disabled={applying}>关闭</Button>
          {configured && (
            <Button
              variant="contained"
              disabled={loading || applying || !hasSelection}
              onClick={() => void submitApply()}
            >
              {applying
                ? '保存中…'
                : selectedCount > 0
                  ? `应用 ${selectedCount} 项更改`
                  : ignoreChanged
                    ? '保存忽略设置'
                    : '应用所选更改'}
            </Button>
          )}
        </Stack>
      </DialogActions>
    </Dialog>
  )
}

export function AiVisionLookupDialog({
  open,
  movieId,
  imageAssets,
  aiStatus,
  onClose,
  onAdoptCode,
  onOpenSettings,
}: {
  open: boolean
  movieId?: number
  imageAssets: ImageAsset[]
  aiStatus?: AiProviderStatus
  onClose: () => void
  onAdoptCode: (code: string, alsoSync: boolean) => Promise<void> | void
  onOpenSettings: () => void
}) {
  const [selectedIds, setSelectedIds] = useState<number[]>([])
  const [loading, setLoading] = useState(false)
  const [adoptingCode, setAdoptingCode] = useState('')
  const [error, setError] = useState('')
  const [result, setResult] = useState<AiVisionLookupResult>()

  const selectableImages = useMemo(() => {
    return imageAssets
      .filter(asset => asset.id > 0 && Boolean(asset.thumbnailUrl || asset.url))
      .sort((a, b) => (imageTypeOrder.get(a.type) ?? 99) - (imageTypeOrder.get(b.type) ?? 99))
  }, [imageAssets])

  useEffect(() => {
    if (!open) return
    setResult(undefined)
    setError('')
    setAdoptingCode('')
    const defaults = selectableImages
      .filter(a => a.type === 'Screenshot' || a.type === 'Preview')
      .slice(0, 2)
      .map(a => a.id)
    setSelectedIds(defaults.length > 0 ? defaults : selectableImages.slice(0, 1).map(a => a.id))
  }, [open, selectableImages])

  const configured = Boolean(aiStatus?.configured)
  const visionAllowed = Boolean(aiStatus?.allowVisionLookup)

  const toggleImage = (id: number) => {
    setSelectedIds(prev => {
      if (prev.includes(id)) return prev.filter(item => item !== id)
      if (prev.length >= 3) return [...prev.slice(1), id]
      return [...prev, id]
    })
  }

  const runLookup = async () => {
    if (!movieId || !configured || !visionAllowed || selectedIds.length === 0 || loading) return
    setLoading(true)
    setError('')
    try {
      const res = await bridge.visionLookupMovieCode(movieId, selectedIds)
      setResult(res)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'AI 视觉识图查番号失败。')
    } finally {
      setLoading(false)
    }
  }

  const handleAdopt = async (code: string, alsoSync: boolean) => {
    if (!code.trim() || adoptingCode) return
    setAdoptingCode(code)
    setError('')
    try {
      await onAdoptCode(code.trim(), alsoSync)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '采纳番号失败。')
    } finally {
      setAdoptingCode('')
    }
  }

  return (
    <Dialog open={open} onClose={() => !loading && !adoptingCode && onClose()} fullWidth maxWidth="md">
      <DialogTitle>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <ImageSearchRoundedIcon color="primary"/>
          <Typography variant="h6" sx={{ fontWeight: 800 }}>AI 视觉识图查番号</Typography>
        </Stack>
      </DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.75}>
          <Alert severity="info">
            仅会上传你下方手动勾选的 1–3 张本地截图/封面（后端自动等比压缩至 ≤1024px JPEG），返回结果仅作候选预览，不会自动改写数据库番号或文件名。
          </Alert>

          {(!configured || !visionAllowed) && (
            <Alert
              severity="warning"
              action={
                <Button color="inherit" size="small" startIcon={<SettingsRoundedIcon/>} onClick={() => { onClose(); onOpenSettings() }}>
                  前往开启
                </Button>
              }
            >
              {!configured
                ? 'AI Provider 尚未启用或配置完整。'
                : '当前「允许视觉查番号（发送本地图片给 AI）」开关处于关闭状态，请先到「AI 智能助手 → 配置 AI 服务」开启后再使用。'}
            </Alert>
          )}

          {selectableImages.length === 0 ? (
            <Alert severity="warning">当前影片还没有可用截图或封面图片，请先点击详情页「生成截图」后再尝试视觉查番号。</Alert>
          ) : (
            <Stack spacing={1}>
              <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>
                {`选择 1–3 张图片用于识别（已选 ${selectedIds.length} / 3）`}
              </Typography>
              <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(136px, 1fr))', gap: 1 }}>
                {selectableImages.slice(0, 18).map(asset => {
                  const selectedIndex = selectedIds.indexOf(asset.id)
                  const selected = selectedIndex >= 0
                  return (
                    <Box
                      key={asset.id}
                      onClick={() => toggleImage(asset.id)}
                      sx={{
                        position: 'relative',
                        aspectRatio: '16 / 10',
                        borderRadius: 1.5,
                        overflow: 'hidden',
                        cursor: 'pointer',
                        border: 2,
                        borderColor: selected ? 'primary.main' : 'divider',
                        opacity: selected || selectedIds.length < 3 ? 1 : 0.7,
                      }}
                    >
                      <SmartImage src={asset.thumbnailUrl || asset.url} alt={asset.type} fit="cover"/>
                      <Chip
                        size="small"
                        label={selected ? `#${selectedIndex + 1} ${imageTypeLabels[asset.type] ?? asset.type}` : (imageTypeLabels[asset.type] ?? asset.type)}
                        color={selected ? 'primary' : 'default'}
                        sx={{ position: 'absolute', top: 6, left: 6, height: 22, fontSize: '0.7rem', fontWeight: 700 }}
                      />
                    </Box>
                  )
                })}
              </Box>
            </Stack>
          )}

          {error && <Alert severity="error">{error}</Alert>}

          {loading && (
            <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center', py: 2, justifyContent: 'center' }}>
              <CircularProgress size={22}/>
              <Typography variant="body2" color="text.secondary">
                正在上传所选图片并请求 {aiStatus?.model || 'AI'} 识别可能番号…
              </Typography>
            </Stack>
          )}

          {result && !loading && (
            <Stack spacing={1.25}>
              <Divider/>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>识别候选结果</Typography>
                <StatusBadge label={result.model} tone="info"/>
                <Chip size="small" label={`${result.elapsedMs} ms`} variant="outlined"/>
              </Stack>
              {result.notes && <Alert severity="info">{result.notes}</Alert>}
              {result.candidates.length === 0 ? (
                <Alert severity="warning">AI 未能给出可信的候选番号，建议更换更清晰包含片头、字幕或正脸特征的截图重试。</Alert>
              ) : (
                <Stack spacing={1}>
                  {result.candidates.map((cand, idx) => {
                    const safeUrl = isSafeHttpUrl(cand.sourceUrl)
                    return (
                      <Paper key={`${cand.code}-${idx}`} variant="outlined" sx={{ p: 1.25, borderRadius: 2 }}>
                        <Stack spacing={0.75}>
                          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
                            <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                              <Typography variant="subtitle1" sx={{ fontWeight: 850 }}>{cand.code}</Typography>
                              <StatusBadge
                                label={`置信度 ${Math.round(cand.confidence * 100)}%`}
                                tone={cand.confidence >= 0.7 ? 'success' : 'warning'}
                              />
                              {safeUrl && (
                                <Link href={safeUrl} target="_blank" rel="noopener noreferrer" underline="hover" variant="caption" sx={{ display: 'inline-flex', alignItems: 'center', gap: 0.25 }}>
                                  来源核对 <OpenInNewRoundedIcon sx={{ fontSize: 12 }}/>
                                </Link>
                              )}
                            </Stack>
                            <Stack direction="row" spacing={0.75}>
                              <Button
                                size="small"
                                variant="outlined"
                                disabled={Boolean(adoptingCode)}
                                onClick={() => void handleAdopt(cand.code, false)}
                              >
                                采纳此番号
                              </Button>
                              <Button
                                size="small"
                                variant="contained"
                                disabled={Boolean(adoptingCode)}
                                onClick={() => void handleAdopt(cand.code, true)}
                              >
                                采纳并同步资料
                              </Button>
                            </Stack>
                          </Stack>
                          {cand.title && <Typography variant="body2" sx={{ fontWeight: 700 }}>{cand.title}</Typography>}
                          {cand.actors.length > 0 && (
                            <Stack direction="row" spacing={0.5} useFlexGap sx={{ flexWrap: 'wrap' }}>
                              {cand.actors.map(actor => <Chip key={actor} size="small" label={actor} variant="outlined"/>)}
                            </Stack>
                          )}
                          {cand.evidence && (
                            <Typography variant="caption" color="text.secondary">{`识别依据：${cand.evidence}`}</Typography>
                          )}
                        </Stack>
                      </Paper>
                    )
                  })}
                </Stack>
              )}
            </Stack>
          )}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} disabled={loading || Boolean(adoptingCode)}>关闭</Button>
        <Button
          variant="contained"
          startIcon={<ImageSearchRoundedIcon/>}
          disabled={!configured || !visionAllowed || selectedIds.length === 0 || loading || Boolean(adoptingCode)}
          onClick={() => void runLookup()}
        >
          {loading ? '识别中…' : `开始识图查番号 (${selectedIds.length})`}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
