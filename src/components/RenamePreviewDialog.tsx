import FolderOpenRoundedIcon from '@mui/icons-material/FolderOpenRounded'
import RestartAltRoundedIcon from '@mui/icons-material/RestartAltRounded'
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
  Paper,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useEffect, useMemo, useRef, useState } from 'react'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge, invalidateBridgeCache } from '@/services/bridge'
import { formatVisibleDir, formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'
import { pathBaseName } from '@/utils/format'
import { suggestLearnRules } from '@/utils/renameLearning'
import type { OrganizerLaunchResult, OrganizerLearnRule, OrganizerPreview } from '@/types/media'
import type { RenameSettings } from '@/types/settings'

export interface RenamePreviewDialogProps {
  open: boolean
  mode: 'single' | 'batch'
  kind?: 'rename' | 'move'
  movieIds: number[]
  preview?: OrganizerPreview
  renameSettings?: RenameSettings
  loading?: boolean
  busy?: boolean
  error?: string
  skipUncodedOverride?: boolean
  template?: string
  uncodedTemplate?: string
  destination?: string
  onTemplateChange?: (value: string) => void
  onUncodedTemplateChange?: (value: string) => void
  onChooseDestination?: () => void
  onGeneratePreview?: () => void
  onPreviewUpdate: (next: OrganizerPreview) => void
  onExecuted: (result: OrganizerLaunchResult) => void
  onClose: () => void
}

function learnRuleKey(rule: OrganizerLearnRule): string {
  return rule.kind === 'noise'
    ? `noise:${rule.from.toLowerCase()}`
    : `alias:${rule.from.toLowerCase()}->${(rule.to ?? '').toLowerCase()}`
}

export function RenamePreviewDialog({
  open,
  mode,
  kind = 'rename',
  movieIds,
  preview,
  renameSettings,
  loading = false,
  busy = false,
  error = '',
  skipUncodedOverride,
  template,
  uncodedTemplate,
  destination,
  onTemplateChange,
  onUncodedTemplateChange,
  onChooseDestination,
  onGeneratePreview,
  onPreviewUpdate,
  onExecuted,
  onClose,
}: RenamePreviewDialogProps) {
  const [editedNames, setEditedNames] = useState<Record<number, string>>({})
  const [initialDrafts, setInitialDrafts] = useState<Record<number, string>>({})
  const [syncCleanTitles, setSyncCleanTitles] = useState(true)
  const [linkDetectedActors, setLinkDetectedActors] = useState(true)
  const [selectedLearnKeys, setSelectedLearnKeys] = useState<Set<string>>(new Set())
  const [localError, setLocalError] = useState('')
  useVisiblePathMappings()
  const [submitting, setSubmitting] = useState(false)
  const sessionInitializedRef = useRef(false)

  useEffect(() => {
    if (!open) {
      sessionInitializedRef.current = false
      setEditedNames({})
      setInitialDrafts({})
      setSelectedLearnKeys(new Set())
      setLocalError('')
      setSubmitting(false)
      return
    }
    setSyncCleanTitles(renameSettings?.syncEditedTitleOnRename ?? true)
    setLinkDetectedActors(renameSettings?.autoLinkDetectedActorsOnRename ?? true)
  }, [open, renameSettings?.autoLinkDetectedActorsOnRename, renameSettings?.syncEditedTitleOnRename])

  useEffect(() => {
    if (!open || !preview) return
    const nextEdited: Record<number, string> = {}
    for (const item of preview.items) {
      nextEdited[item.mediaFileId] = pathBaseName(item.destinationPath)
    }
    setEditedNames(nextEdited)
    if (!sessionInitializedRef.current || Object.keys(initialDrafts).length === 0) {
      setInitialDrafts(nextEdited)
      sessionInitializedRef.current = true
    } else {
      setInitialDrafts((prev) => {
        const merged = { ...prev }
        for (const item of preview.items) {
          if (!(item.mediaFileId in merged)) {
            merged[item.mediaFileId] = pathBaseName(item.destinationPath)
          }
        }
        return merged
      })
    }
    setLocalError('')
  }, [open, preview?.taskId])

  const effectiveCodedTemplate = (template ?? renameSettings?.template ?? '{VID}+{Label}+{ActorNames}').trim()
  const effectiveUncodedTemplate = (uncodedTemplate ?? renameSettings?.uncodedTemplate ?? '{Title}+{Label}').trim()
  const effectiveSkipUncoded = skipUncodedOverride ?? renameSettings?.skipUncodedMovies ?? false

  const isDirty = useMemo(() => {
    if (!preview) return false
    return preview.items.some((item) => {
      const current = (editedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim()
      return current !== pathBaseName(item.destinationPath)
    })
  }, [editedNames, preview])

  const hasCustomOverrideVsDraft = (mediaFileId: number) => {
    const initial = initialDrafts[mediaFileId]
    const current = editedNames[mediaFileId]
    return initial !== undefined && current !== undefined && current.trim() !== initial
  }

  const detectedActorCount = useMemo(
    () => (preview?.items ?? []).filter((item) => Boolean(item.detectedActorId)).length,
    [preview],
  )
  const hasUncodedOrEdited = useMemo(
    () => (preview?.items ?? []).some((item) => item.ruleKind === 'Uncoded' || hasCustomOverrideVsDraft(item.mediaFileId)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [preview, editedNames, initialDrafts],
  )

  const learnSuggestions = useMemo(() => {
    if (!preview) return []
    const edits = preview.items
      .map((item) => ({
        rawSourceName: pathBaseName(item.sourcePath),
        draftName: initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath),
        editedName: (editedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim(),
      }))
      .filter((entry) => entry.editedName && entry.editedName !== entry.draftName)
    if (!edits.length) return []
    return suggestLearnRules(edits, renameSettings?.customNoiseWords, renameSettings?.customAliasRules)
  }, [editedNames, initialDrafts, preview, renameSettings?.customAliasRules, renameSettings?.customNoiseWords])

  const toggleLearnRule = (rule: OrganizerLearnRule) => {
    const key = learnRuleKey(rule)
    setSelectedLearnKeys((prev) => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }

  const buildCustomOverrides = (sourcePreview: OrganizerPreview): Record<number, string> | undefined => {
    const map: Record<number, string> = {}
    for (const item of sourcePreview.items) {
      const edited = (editedNames[item.mediaFileId] ?? '').trim()
      const baseline = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
      if (edited && edited !== baseline) {
        map[item.mediaFileId] = edited
      }
    }
    return Object.keys(map).length > 0 ? map : undefined
  }

  const runValidation = async (sourcePreview?: OrganizerPreview): Promise<OrganizerPreview> => {
    const overrides = sourcePreview ? buildCustomOverrides(sourcePreview) : undefined
    const dest = mode === 'batch' && kind === 'move' ? destination : undefined
    const next = await bridge.organizerDryRun(
      movieIds,
      effectiveCodedTemplate,
      dest,
      renameSettings,
      {
        useRenameSettings: true,
        customFileNames: overrides,
        uncodedTemplate: effectiveUncodedTemplate,
        skipUncodedMovies: effectiveSkipUncoded,
      },
    )
    onPreviewUpdate(next)
    return next
  }

  const handleRevalidate = () => {
    if (!preview || submitting || loading || busy) return
    setSubmitting(true)
    setLocalError('')
    void runValidation(preview)
      .catch((reason: Error) => setLocalError(reason.message))
      .finally(() => setSubmitting(false))
  }

  const handleConfirm = async () => {
    if (submitting || loading || busy) return
    setSubmitting(true)
    setLocalError('')
    try {
      let activePreview = preview
      if (!activePreview || isDirty) {
        activePreview = await runValidation(activePreview)
        if (activePreview.conflictItems > 0 || activePreview.validItems === 0) {
          setLocalError('已完成重新校验，但仍存在冲突或无可重命名项目，请修正后再确认。')
          return
        }
      }
      if (activePreview.validItems === 0 || activePreview.conflictItems > 0) {
        setLocalError('存在冲突或无可执行项目，请先修改。')
        return
      }
      const chosenLearnRules = learnSuggestions.filter((rule) => selectedLearnKeys.has(learnRuleKey(rule)))
      const result = await bridge.executeOrganizer(activePreview.taskId, activePreview.confirmationToken, {
        syncCleanTitles: hasUncodedOrEdited && syncCleanTitles,
        linkDetectedActors: detectedActorCount > 0 && linkDetectedActors,
        learnRules: chosenLearnRules.length > 0 ? chosenLearnRules : undefined,
      })
      if (chosenLearnRules.length > 0) {
        invalidateBridgeCache('/api/settings')
      }
      onExecuted(result)
    } catch (reason) {
      setLocalError(reason instanceof Error ? reason.message : '执行重命名失败。')
    } finally {
      setSubmitting(false)
    }
  }

  const working = loading || busy || submitting
  const displayError = localError || error
  const canConfirm = Boolean(preview) && (isDirty || (preview!.validItems > 0 && preview!.conflictItems === 0))

  return (
    <Dialog open={open} onClose={working ? undefined : onClose} maxWidth="md" fullWidth>
      <DialogTitle>{kind === 'move' ? '批量移动与重命名预览' : mode === 'batch' ? '批量重命名预览' : '按规则重命名确认'}</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          {mode === 'single' && renameSettings && (
            <Alert severity="info">
              有番号规则：<strong>{effectiveCodedTemplate}</strong> ｜ 无番号规则：<strong>{effectiveUncodedTemplate}</strong>（可在下方直接修改新文件名，不改扩展名）
            </Alert>
          )}
          {mode === 'batch' && (
            <Stack spacing={1.25}>
              <Typography variant="body2" color="text.secondary">
                已选择 {movieIds.length} 部影片。有番号与无番号影片将分别按对应规则生成初稿，你可以逐条直接修改新文件名。
              </Typography>
              <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 1fr' }, gap: 1.25 }}>
                <TextField
                  size="small"
                  label="有番号模板"
                  value={template ?? ''}
                  onChange={(event) => onTemplateChange?.(event.target.value)}
                  helperText="支持 {VID}、{Label}、{ActorNames}、{Title}、{Year}"
                />
                <TextField
                  size="small"
                  label="无番号模板"
                  value={uncodedTemplate ?? ''}
                  onChange={(event) => onUncodedTemplateChange?.(event.target.value)}
                  helperText="支持 {Title}、{Label}、{ActorNames}、{Folder}"
                />
              </Box>
              {kind === 'move' && (
                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                  <TextField
                    fullWidth
                    size="small"
                    label="目标文件夹"
                    value={destination ? formatVisiblePath(destination) : '尚未选择'}
                    slotProps={{ input: { readOnly: true } }}
                    helperText="选择已授权的目标文件夹；不存在的末级目录会在执行时创建。"
                  />
                  <Button variant="outlined" startIcon={<FolderOpenRoundedIcon />} onClick={() => void onChooseDestination?.()} sx={{ flexShrink: 0, height: 40 }}>
                    选择文件夹
                  </Button>
                </Stack>
              )}
            </Stack>
          )}

          {loading && (
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.25, py: 2 }}>
              <CircularProgress size={20} />
              <Typography variant="body2" color="text.secondary">正在按规则生成预览并校验目标冲突…</Typography>
            </Box>
          )}

          {displayError && <Alert severity="error">{displayError}</Alert>}

          {preview && !loading && (
            <>
              <Alert severity={preview.conflictItems > 0 ? 'error' : preview.validItems === 0 ? 'warning' : 'success'}>
                预演结果：{preview.validItems} 项可执行，{preview.conflictItems} 项冲突。尚未修改任何磁盘文件。
              </Alert>
              {preview.warnings
                .filter((w) => !w.startsWith('执行前会再次校验'))
                .map((warning) => (
                  <Alert key={warning} severity="warning">{warning}</Alert>
                ))}
              {preview.items.map((item) => {
                const currentValue = editedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)
                const initialValue = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
                const modified = currentValue !== initialValue
                const itemDirty = currentValue.trim() !== pathBaseName(item.destinationPath)
                return (
                  <Paper
                    key={item.mediaFileId}
                    variant="outlined"
                    sx={{
                      p: 1.5,
                      borderRadius: 2,
                      borderColor: item.conflict ? 'error.main' : item.needsManualAttention ? 'warning.main' : modified ? 'primary.main' : 'divider',
                    }}
                  >
                    <Stack spacing={1}>
                      <Stack direction="row" spacing={0.75} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                        <StatusBadge tone={item.ruleKind === 'Uncoded' ? 'info' : 'neutral'} label={item.ruleKind === 'Uncoded' ? '无番号规则' : '有番号规则'} />
                        {item.detectedActorName && <StatusBadge tone="success" label={`识别演员：${item.detectedActorName}`} />}
                        {item.needsManualAttention && <StatusBadge tone="warning" label="建议手动微调" />}
                        {modified && <StatusBadge tone="info" label={itemDirty ? '已修改（待校验）' : '已手动定制'} />}
                      </Stack>
                      <Tooltip title={formatVisiblePath(item.sourcePath)}>
                        <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>
                          <strong>原文件名：</strong>{pathBaseName(item.sourcePath)}
                        </Typography>
                      </Tooltip>
                      <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.75 }}>
                        <TextField
                          fullWidth
                          size="small"
                          label="新文件名（可直接编辑）"
                          value={currentValue}
                          disabled={working}
                          error={Boolean(item.conflict)}
                          onChange={(event) => {
                            const val = event.target.value
                            setEditedNames((prev) => ({ ...prev, [item.mediaFileId]: val }))
                            if (localError) setLocalError('')
                          }}
                        />
                        {modified && (
                          <Tooltip title="恢复规则建议文件名">
                            <IconButton
                              size="small"
                              disabled={working}
                              onClick={() => setEditedNames((prev) => ({ ...prev, [item.mediaFileId]: initialValue }))}
                            >
                              <RestartAltRoundedIcon fontSize="small" />
                            </IconButton>
                          </Tooltip>
                        )}
                      </Box>
                      <Stack direction="row" spacing={1} useFlexGap sx={{ justifyContent: 'space-between', flexWrap: 'wrap' }}>
                        <Typography variant="caption" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>
                          {item.reason ? `规则：${item.reason}` : '按当前模板生成'}
                        </Typography>
                        <Typography variant="caption" color="text.disabled" sx={{ overflowWrap: 'anywhere' }}>
                          目录：{formatVisibleDir(item.destinationPath)}
                        </Typography>
                      </Stack>
                      {item.conflict && <Alert severity="error">{item.conflict}</Alert>}
                    </Stack>
                  </Paper>
                )
              })}

              {(hasUncodedOrEdited || detectedActorCount > 0) && (
                <Paper variant="outlined" sx={{ p: 1.25, borderRadius: 2, bgcolor: 'action.hover' }}>
                  <Stack spacing={0.5}>
                    {hasUncodedOrEdited && (
                      <FormControlLabel
                        control={<Checkbox size="small" checked={syncCleanTitles} onChange={(event) => setSyncCleanTitles(event.target.checked)} />}
                        label={<Typography variant="body2">同步清理后的干净标题回影片资料（下次加标签重命名不再变回长原标题）</Typography>}
                      />
                    )}
                    {detectedActorCount > 0 && (
                      <FormControlLabel
                        control={<Checkbox size="small" checked={linkDetectedActors} onChange={(event) => setLinkDetectedActors(event.target.checked)} />}
                        label={<Typography variant="body2">同时将识别到的自定义演员自动关联到影片（共 {detectedActorCount} 项）</Typography>}
                      />
                    )}
                  </Stack>
                </Paper>
              )}

              {learnSuggestions.length > 0 && (
                <Paper variant="outlined" sx={{ p: 1.25, borderRadius: 2, borderColor: 'primary.main' }}>
                  <Typography variant="caption" color="primary.main" sx={{ display: 'block', fontWeight: 800, mb: 0.75 }}>
                    检测到你手工精简了文件名 — 点击勾选即可让软件记住这些规则，以后自动生效：
                  </Typography>
                  <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
                    {learnSuggestions.map((rule) => {
                      const key = learnRuleKey(rule)
                      const selected = selectedLearnKeys.has(key)
                      const label = rule.kind === 'noise'
                        ? `自动去掉「${rule.from}」`
                        : `记住简称：${rule.from} → ${rule.to}`
                      return (
                        <Chip
                          key={key}
                          size="small"
                          clickable
                          color={selected ? 'primary' : 'default'}
                          variant={selected ? 'filled' : 'outlined'}
                          label={selected ? `✓ ${label}` : label}
                          onClick={() => toggleLearnRule(rule)}
                        />
                      )
                    })}
                  </Box>
                </Paper>
              )}

              {preview.items.length > 1 && (
                <Alert severity="info">同一影片包含多个视频文件时，默认规则会自动追加 -part1 / -part2 后缀。</Alert>
              )}
            </>
          )}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button disabled={working} onClick={onClose}>取消</Button>
        {mode === 'batch' && (
          <Button variant="outlined" disabled={working || movieIds.length === 0} onClick={onGeneratePreview}>
            生成预览
          </Button>
        )}
        {preview && isDirty && (
          <Button variant="outlined" disabled={working} onClick={handleRevalidate}>
            重新校验
          </Button>
        )}
        <Button
          variant="contained"
          disabled={working || !canConfirm}
          onClick={() => void handleConfirm()}
        >
          {submitting ? '处理中…' : isDirty ? '校验并确认重命名' : '确认重命名'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
