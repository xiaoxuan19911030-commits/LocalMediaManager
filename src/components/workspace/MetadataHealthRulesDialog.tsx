import CheckBoxOutlineBlankRoundedIcon from '@mui/icons-material/CheckBoxOutlineBlankRounded'
import CheckBoxRoundedIcon from '@mui/icons-material/CheckBoxRounded'
import { Box, Button, Checkbox, Chip, Dialog, DialogActions, DialogContent, DialogTitle, Divider, Stack, Switch, Typography } from '@mui/material'
import { alpha, useTheme } from '@mui/material/styles'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { MetadataHealthField } from '@/types/media'
import { computeShrinkDelta, prefersReducedMotion, SHRINK_ANIMATION_MS, triggerTargetLandingCue } from '@/utils/shrinkLandingCue'

export interface MetadataHealthFieldOption {
  key: string
  label: string
  group: 'core' | 'optional'
  defaultEnabled: boolean
}

export const ALL_METADATA_HEALTH_FIELDS: readonly MetadataHealthFieldOption[] = [
  { key: 'code', label: '标准化番号', group: 'core', defaultEnabled: true },
  { key: 'title', label: '标题', group: 'core', defaultEnabled: true },
  { key: 'releaseDate', label: '发行日期', group: 'core', defaultEnabled: true },
  { key: 'studio', label: '片商', group: 'core', defaultEnabled: true },
  { key: 'actors', label: '演员', group: 'core', defaultEnabled: true },
  { key: 'officialTags', label: '来源标签', group: 'core', defaultEnabled: true },
  { key: 'poster', label: '封面', group: 'core', defaultEnabled: true },
  { key: 'fanart', label: '背景图', group: 'core', defaultEnabled: true },
  { key: 'nfo', label: 'NFO 文件', group: 'core', defaultEnabled: true },
  { key: 'director', label: '导演', group: 'optional', defaultEnabled: false },
  { key: 'series', label: '系列', group: 'optional', defaultEnabled: false },
  { key: 'description', label: '剧情简介', group: 'optional', defaultEnabled: false },
  { key: 'duration', label: '影片时长', group: 'optional', defaultEnabled: false },
  { key: 'userTags', label: '我的标签', group: 'optional', defaultEnabled: false },
  { key: 'preview', label: '剧照 / 预览图', group: 'optional', defaultEnabled: false },
  { key: 'screenshot', label: '视频截图', group: 'optional', defaultEnabled: false },
]

export const DEFAULT_METADATA_HEALTH_FIELDS: string[] = ALL_METADATA_HEALTH_FIELDS
  .filter(item => item.defaultEnabled)
  .map(item => item.key)

const VALID_KEYS_BY_LOWER = new Map(ALL_METADATA_HEALTH_FIELDS.map(item => [item.key.toLowerCase(), item.key]))

export function normalizeMetadataHealthFields(fields?: readonly string[] | null): string[] {
  if (!fields) return [...DEFAULT_METADATA_HEALTH_FIELDS]
  const selected = new Set<string>()
  for (const raw of fields) {
    const canonical = VALID_KEYS_BY_LOWER.get(raw.trim().toLowerCase())
    if (canonical) selected.add(canonical)
  }
  return ALL_METADATA_HEALTH_FIELDS.filter(item => selected.has(item.key)).map(item => item.key)
}

export function resolveMetadataHealthFields(
  enabledFields?: readonly string[] | null,
  fields?: readonly MetadataHealthField[] | null,
): string[] {
  if (enabledFields) return normalizeMetadataHealthFields(enabledFields)
  if (fields && fields.length > 0) {
    return normalizeMetadataHealthFields(fields.filter(item => item.required).map(item => item.key))
  }
  return [...DEFAULT_METADATA_HEALTH_FIELDS]
}

export interface MetadataHealthRulesDialogProps {
  open: boolean
  enabledFields: string[]
  hideRepeatedNoResult?: boolean
  autoSuppressedCount?: number
  fields?: MetadataHealthField[]
  mode?: 'immediate' | 'draft'
  busy?: boolean
  returnTargetEl?: HTMLElement | null
  onClose: () => void
  onApply: (nextFields: string[], nextHideRepeatedNoResult: boolean) => void | Promise<void>
}

export function MetadataHealthRulesDialog({
  open,
  enabledFields,
  hideRepeatedNoResult = false,
  autoSuppressedCount = 0,
  fields,
  mode = 'immediate',
  busy = false,
  returnTargetEl,
  onClose,
  onApply,
}: MetadataHealthRulesDialogProps) {
  const theme = useTheme()
  const [draft, setDraft] = useState<string[]>(() => normalizeMetadataHealthFields(enabledFields))
  const [draftHideNoResult, setDraftHideNoResult] = useState<boolean>(hideRepeatedNoResult)
  const [shrinking, setShrinking] = useState(false)
  const [shrinkDelta, setShrinkDelta] = useState<{ dx: number; dy: number } | null>(null)
  const contentRef = useRef<HTMLDivElement | null>(null)
  const closeTimerRef = useRef<number | null>(null)
  const prevOpenRef = useRef(false)

  useEffect(() => {
    const justOpened = open && !prevOpenRef.current
    prevOpenRef.current = open
    if (justOpened) {
      if (closeTimerRef.current !== null) {
        window.clearTimeout(closeTimerRef.current)
        closeTimerRef.current = null
      }
      setShrinking(false)
      setShrinkDelta(null)
      setDraft(normalizeMetadataHealthFields(enabledFields))
      setDraftHideNoResult(hideRepeatedNoResult)
    }
  }, [enabledFields, hideRepeatedNoResult, open])

  useEffect(() => () => {
    if (closeTimerRef.current !== null) window.clearTimeout(closeTimerRef.current)
  }, [])

  const closeWithShrink = useCallback(() => {
    if (shrinking) return
    const target = returnTargetEl ?? (document.querySelector('[data-guide-target="home-health-rules"]') as HTMLElement | null)
    const paperEl = (contentRef.current?.closest('.MuiDialog-paper') as HTMLElement | null)
      ?? (document.querySelector('.MuiDialog-root .MuiDialog-paper') as HTMLElement | null)
    if (!target) {
      onClose()
      return
    }
    if (prefersReducedMotion()) {
      onClose()
      triggerTargetLandingCue(target, theme.palette.primary.main, '平时点这里即可调整')
      return
    }
    const delta = computeShrinkDelta(paperEl, target)
    if (!delta) {
      onClose()
      triggerTargetLandingCue(target, theme.palette.primary.main, '平时点这里即可调整')
      return
    }
    setShrinkDelta(delta)
    setShrinking(true)
    closeTimerRef.current = window.setTimeout(() => {
      closeTimerRef.current = null
      setShrinking(false)
      setShrinkDelta(null)
      onClose()
      triggerTargetLandingCue(target, theme.palette.primary.main, '平时点这里即可调整')
    }, SHRINK_ANIMATION_MS)
  }, [onClose, returnTargetEl, shrinking, theme.palette.primary.main])

  const handleApplyClick = async () => {
    if (busy || shrinking) return
    try {
      await onApply(draft, draftHideNoResult)
      closeWithShrink()
    } catch {
      // Caller handles error toast; keep dialog open
    }
  }

  const missingByKey = useMemo(() => {
    const map = new Map<string, number>()
    for (const item of fields ?? []) map.set(item.key.toLowerCase(), item.missing)
    return map
  }, [fields])

  const draftSet = useMemo(() => new Set(draft), [draft])
  const toggleField = (key: string) => {
    setDraft(current => {
      const next = new Set(current)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return ALL_METADATA_HEALTH_FIELDS.filter(item => next.has(item.key)).map(item => item.key)
    })
  }

  const enabledOptions = ALL_METADATA_HEALTH_FIELDS.filter(item => draftSet.has(item.key))
  const excludedOptions = ALL_METADATA_HEALTH_FIELDS.filter(item => !draftSet.has(item.key))

  const renderGrid = (items: readonly MetadataHealthFieldOption[]) => (
    <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2, minmax(0, 1fr))', sm: 'repeat(3, minmax(0, 1fr))' }, gap: 1 }}>
      {items.map(item => {
        const checked = draftSet.has(item.key)
        const missingCount = missingByKey.get(item.key.toLowerCase())
        return (
          <Box
            key={item.key}
            component="button"
            type="button"
            disabled={busy}
            onClick={() => toggleField(item.key)}
            sx={{
              appearance: 'none',
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'space-between',
              gap: 0.75,
              px: 1.1,
              py: 0.85,
              borderRadius: 1.5,
              border: 1,
              borderColor: checked ? 'primary.main' : 'divider',
              bgcolor: checked ? alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.14 : 0.06) : 'transparent',
              color: 'text.primary',
              cursor: busy ? 'default' : 'pointer',
              textAlign: 'left',
              font: 'inherit',
              transition: 'border-color 140ms ease, background-color 140ms ease',
              '&:hover': busy ? undefined : {
                borderColor: checked ? 'primary.main' : 'text.secondary',
              },
            }}
          >
            <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', minWidth: 0 }}>
              <Checkbox
                size="small"
                checked={checked}
                tabIndex={-1}
                disableRipple
                icon={<CheckBoxOutlineBlankRoundedIcon fontSize="small" />}
                checkedIcon={<CheckBoxRoundedIcon fontSize="small" />}
                sx={{ p: 0 }}
              />
              <Typography variant="body2" noWrap sx={{ fontWeight: checked ? 650 : 500, fontSize: '0.82rem' }}>
                {item.label}
              </Typography>
            </Stack>
            {missingCount !== undefined && (
              <Typography variant="caption" color="text.secondary" sx={{ flexShrink: 0, fontVariantNumeric: 'tabular-nums' }}>
                {missingCount}
              </Typography>
            )}
          </Box>
        )
      })}
    </Box>
  )

  return (
    <Dialog
      open={open}
      onClose={busy || shrinking ? undefined : closeWithShrink}
      maxWidth="sm"
      fullWidth
      slotProps={{
        backdrop: {
          sx: shrinking
            ? { opacity: '0 !important', transition: 'opacity 360ms ease !important' }
            : undefined,
        },
        paper: {
          sx: shrinking && shrinkDelta
            ? {
                transform: `translate3d(${shrinkDelta.dx.toFixed(1)}px, ${shrinkDelta.dy.toFixed(1)}px, 0) scale(0.055)`,
                opacity: 0.08,
                borderRadius: '36px',
                boxShadow: `0 8px 28px ${alpha(theme.palette.primary.main, 0.36)}`,
                transition: `transform ${SHRINK_ANIMATION_MS}ms cubic-bezier(0.4, 0, 0.2, 1), opacity ${SHRINK_ANIMATION_MS}ms cubic-bezier(0.4, 0, 0.2, 1), border-radius ${SHRINK_ANIMATION_MS}ms cubic-bezier(0.4, 0, 0.2, 1)`,
                pointerEvents: 'none',
                willChange: 'transform, opacity',
              }
            : { willChange: 'transform, opacity' },
        },
      }}
    >
      <DialogTitle sx={{ pb: 0.75 }}>
        缺少信息检查项
        <Typography variant="caption" color="text.secondary" component="div" sx={{ mt: 0.25, fontWeight: 400 }}>
          取消勾选仅忽略缺失提示与统计，不会修改影片已有资料；当前已选 {draft.length} / {ALL_METADATA_HEALTH_FIELDS.length} 项。
        </Typography>
      </DialogTitle>
      <DialogContent dividers ref={contentRef}>
        <Stack spacing={2.25}>
          {enabledOptions.length > 0 && (
            <Stack spacing={1}>
              <Typography variant="caption" sx={{ fontWeight: 750, color: 'text.secondary' }}>
                已启用检查项（{enabledOptions.length} 项）
              </Typography>
              {renderGrid(enabledOptions)}
            </Stack>
          )}
          {excludedOptions.length > 0 && (
            <Stack spacing={1}>
              <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
                <Typography variant="caption" sx={{ fontWeight: 750, color: 'text.secondary' }}>
                  已排除项（{excludedOptions.length} 项）
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  勾选后纳入缺失统计
                </Typography>
              </Stack>
              {renderGrid(excludedOptions)}
            </Stack>
          )}
          <Divider/>
          <Box
            sx={{
              p: 1.4,
              borderRadius: 1.75,
              border: 1,
              borderColor: draftHideNoResult ? 'primary.main' : 'divider',
              bgcolor: draftHideNoResult
                ? alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.12 : 0.05)
                : 'transparent',
              transition: 'border-color 140ms ease, background-color 140ms ease',
            }}
          >
            <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
              <Box sx={{ minWidth: 0 }}>
                <Stack direction="row" spacing={0.85} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                  <Typography variant="body2" sx={{ fontWeight: 750, fontSize: '0.85rem' }}>
                    多次同步无结果不展示问题
                  </Typography>
                  {autoSuppressedCount > 0 && (
                    <Chip
                      size="small"
                      label={`当前符合条件 ${autoSuppressedCount} 部`}
                      color={draftHideNoResult ? 'primary' : 'default'}
                      variant="outlined"
                      sx={{ height: 20, fontSize: '0.7rem', fontWeight: 700 }}
                    />
                  )}
                </Stack>
                <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.4, lineHeight: 1.5 }}>
                  普通同步无结果 ≥ 3 次、深度同步无结果 ≥ 1 次或 AI 补全无结果 ≥ 1 次，任一满足即不再计入「缺少信息 / 资料不完整」（排除网络/代理故障，不改动影片已有资料）。
                </Typography>
              </Box>
              <Switch
                size="small"
                disabled={busy}
                checked={draftHideNoResult}
                onChange={(_, checked) => setDraftHideNoResult(checked)}
              />
            </Stack>
          </Box>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 2.5, py: 1.5, justifyContent: 'space-between' }}>
        <Button size="small" color="inherit" disabled={busy} onClick={() => setDraft([...DEFAULT_METADATA_HEALTH_FIELDS])}>
          恢复默认 (9 项)
        </Button>
        <Stack direction="row" spacing={1}>
          <Button size="small" disabled={busy || shrinking} onClick={closeWithShrink}>取消</Button>
          <Button size="small" variant="contained" disabled={busy || shrinking} onClick={() => void handleApplyClick()}>
            {busy ? '应用中…' : mode === 'draft' ? '确定' : '应用规则'}
          </Button>
        </Stack>
      </DialogActions>
    </Dialog>
  )
}
