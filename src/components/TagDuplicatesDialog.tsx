import ArrowForwardRoundedIcon from '@mui/icons-material/ArrowForwardRounded'
import AutoFixHighRoundedIcon from '@mui/icons-material/AutoFixHighRounded'
import CheckCircleOutlineRoundedIcon from '@mui/icons-material/CheckCircleOutlineRounded'
import MergeTypeRoundedIcon from '@mui/icons-material/MergeTypeRounded'
import SwapHorizRoundedIcon from '@mui/icons-material/SwapHorizRounded'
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
  Paper,
  Stack,
  Switch,
  Tab,
  Tabs,
  Typography,
} from '@mui/material'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { bridge } from '@/services/bridge'
import { showToast } from '@/services/toast'
import type { TagDuplicateGroup, TagDuplicateItem, TagDuplicatePreview } from '@/types/media'

type DuplicateScope = 'synced' | 'nfo' | 'cross_source'

function itemKey(item: Pick<TagDuplicateItem, 'kind' | 'id'>): string {
  return `${item.kind}:${item.id}`
}

function sourceBadgeLabel(item: TagDuplicateItem): string {
  if (item.sourceKind === 'custom_tag') return `自定义·${item.categoryName || '已分类'}`
  if (item.sourceKind === 'nfo_tag') return 'NFO 导入'
  if (item.kind === 'genre') return '同步标签'
  return item.categoryName || '标签'
}

export function TagDuplicatesDialog({
  open,
  onClose,
  onMerged,
}: {
  open: boolean
  onClose: () => void
  onMerged: () => void
}) {
  const [loading, setLoading] = useState(false)
  const [applying, setApplying] = useState(false)
  const [error, setError] = useState('')
  const [preview, setPreview] = useState<TagDuplicatePreview | null>(null)
  const [activeTab, setActiveTab] = useState<DuplicateScope>('synced')
  const [includeCustomInCrossSource, setIncludeCustomInCrossSource] = useState(false)
  const [selectedKeys, setSelectedKeys] = useState<Set<string>>(new Set())
  const [targetByGroup, setTargetByGroup] = useState<Record<string, string>>({})

  const loadPreview = useCallback((preserveTab = false, includeCustom = false) => {
    setLoading(true)
    setError('')
    bridge.tagDuplicatesPreview(includeCustom)
      .then((res) => {
        setPreview(res)
        const nextSelected = new Set<string>()
        const nextTargets: Record<string, string> = {}
        for (const group of res.groups) {
          if (group.defaultSelected) nextSelected.add(group.groupKey)
          nextTargets[group.groupKey] = `${group.suggestedTargetKind}:${group.suggestedTargetId}`
        }
        setSelectedKeys(nextSelected)
        setTargetByGroup(nextTargets)
        if (!preserveTab) {
          const syncedCount = res.groups.filter(g => (g.scope ?? 'synced') === 'synced').length
          const nfoCount = res.groups.filter(g => g.scope === 'nfo').length
          const crossCount = res.groups.filter(g => g.scope === 'cross_source').length
          if (syncedCount > 0) setActiveTab('synced')
          else if (nfoCount > 0) setActiveTab('nfo')
          else if (crossCount > 0) setActiveTab('cross_source')
          else setActiveTab('synced')
        }
      })
      .catch((reason: Error) => {
        setError(reason.message || '加载重复标签扫描结果失败。')
      })
      .finally(() => setLoading(false))
  }, [])

  useEffect(() => {
    if (open) {
      setIncludeCustomInCrossSource(false)
      loadPreview(false, false)
    }
  }, [loadPreview, open])

  const allGroups = preview?.groups ?? []
  const groupsByScope = useMemo(() => ({
    synced: allGroups.filter(g => (g.scope ?? 'synced') === 'synced'),
    nfo: allGroups.filter(g => g.scope === 'nfo'),
    cross_source: allGroups.filter(g => g.scope === 'cross_source'),
  }), [allGroups])

  const currentGroups = groupsByScope[activeTab]
  const currentSelectedGroups = currentGroups.filter(g => selectedKeys.has(g.groupKey))
  const allCurrentSelected = currentGroups.length > 0 && currentSelectedGroups.length === currentGroups.length

  const toggleGroup = (key: string) => {
    setSelectedKeys(prev => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }

  const toggleAllInCurrentTab = () => {
    setSelectedKeys(prev => {
      const next = new Set(prev)
      if (allCurrentSelected) {
        for (const g of currentGroups) next.delete(g.groupKey)
      } else {
        for (const g of currentGroups) next.add(g.groupKey)
      }
      return next
    })
  }

  const cycleGroupTarget = (group: TagDuplicateGroup) => {
    if (group.items.length < 2) return
    const currentKey = targetByGroup[group.groupKey] || `${group.suggestedTargetKind}:${group.suggestedTargetId}`
    const idx = group.items.findIndex(item => itemKey(item) === currentKey)
    const nextItem = group.items[(idx + 1) % group.items.length]
    setTargetByGroup(prev => ({ ...prev, [group.groupKey]: itemKey(nextItem) }))
  }

  const applySelectedInTab = async () => {
    if (currentSelectedGroups.length === 0 || applying) return
    setApplying(true)
    setError('')
    try {
      const payload = currentSelectedGroups.map((group: TagDuplicateGroup) => {
        const chosenKey = targetByGroup[group.groupKey]
        const target = group.items.find(i => itemKey(i) === chosenKey) ?? group.items[0]
        return {
          sources: group.items.map(i => ({ kind: i.kind, id: i.id })),
          targetKind: target.kind,
          targetName: target.name,
          targetCategoryId: target.kind === 'tag' ? (target.categoryId ?? null) : null,
        }
      })
      const result = await bridge.applyTagDuplicates(payload)
      showToast({
        message: result.message,
        severity: result.failedGroups > 0 ? 'warning' : 'success',
      })
      onMerged()
      loadPreview(true, includeCustomInCrossSource)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : String(reason))
    } finally {
      setApplying(false)
    }
  }

  const reasonColor = (reason: TagDuplicateGroup['reason']) =>
    reason === 'exact_cross_type' ? 'primary' : reason === 'script_variant' ? 'info' : 'secondary'

  const tabMeta: Record<DuplicateScope, { title: string; emptyTitle: string; emptyDesc: string; severity: 'info' | 'warning'; banner: string }> = {
    synced: {
      title: '同步标签',
      emptyTitle: '同步标签内部暂无重复项',
      emptyDesc: '这里只检测刮削同步来的主标签（Genres）内部简繁/中日同义重复，不会影响您的自定义标签。',
      severity: 'info',
      banner: '仅清理「同步标签」内部的简繁异体与中日同义重复，完全不触碰自定义标签与 NFO 标签；合并后自动写入防复活规则。',
    },
    nfo: {
      title: '导入的 NFO 标签',
      emptyTitle: '导入的 NFO 标签内部暂无重复项',
      emptyDesc: '这里只检测 NFO 导入未分类标签内部的重复，合并后仍保留在 NFO 未分类区域。',
      severity: 'info',
      banner: '仅清理「NFO 导入（未分类）」内部的重复标签，合并结果保留在未分类区，绝不改动您已整理好的自定义标签分类。',
    },
    cross_source: {
      title: '跨源重复',
      emptyTitle: includeCustomInCrossSource ? '没有发现跨源重复标签' : '同步标签与 NFO 标签之间暂无重复',
      emptyDesc: includeCustomInCrossSource
        ? '自定义标签、同步标签与 NFO 导入标签之间暂无同名或同义重叠。'
        : '当前未开启「包含自定义标签」，仅比对同步标签与导入的 NFO 标签；如需一并核对自定义标签，可打开上方开关。',
      severity: 'warning',
      banner: includeCustomInCrossSource
        ? '建议先整理前两页的内部重复，再来核对跨源重复会更清晰。跨源重复默认全部不勾选，默认方向始终「保留自定义标签」（将同步/NFO 标签并入自定义标签）；如需反转可点右侧「切换方向」。'
        : '建议先整理前两页的内部重复，再来核对跨源重复会更清晰。当前仅比对「同步标签」与「导入的 NFO 标签」，完全不触碰您的自定义标签；全部默认不勾选，请按需确认方向后合并。',
    },
  }

  const activeMeta = tabMeta[activeTab]

  return (
    <Dialog open={open} onClose={applying ? undefined : onClose} fullWidth maxWidth="md">
      <DialogTitle sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1, pb: 1 }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <AutoFixHighRoundedIcon color="primary"/>
          <span>整理重复标签</span>
        </Stack>
        {!loading && currentGroups.length > 0 && (
          <Button size="small" variant="text" onClick={toggleAllInCurrentTab} disabled={applying}>
            {allCurrentSelected ? '取消本页全选' : `全选本页 (${currentGroups.length})`}
          </Button>
        )}
      </DialogTitle>
      <Box sx={{ borderBottom: 1, borderColor: 'divider', px: 2 }}>
        <Tabs
          value={activeTab}
          onChange={(_, next: DuplicateScope) => setActiveTab(next)}
          variant="scrollable"
          scrollButtons="auto"
        >
          {(['synced', 'nfo', 'cross_source'] as const).map((scope) => {
            const count = groupsByScope[scope].length
            return (
              <Tab
                key={scope}
                value={scope}
                label={(
                  <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center' }}>
                    <span>{tabMeta[scope].title}</span>
                    <Chip
                      size="small"
                      label={count}
                      color={count > 0 ? (scope === 'cross_source' ? 'warning' : 'primary') : 'default'}
                      variant={activeTab === scope ? 'filled' : 'outlined'}
                      sx={{ height: 20, fontSize: '0.72rem', fontWeight: 700 }}
                    />
                  </Stack>
                )}
              />
            )
          })}
        </Tabs>
      </Box>
      <DialogContent dividers>
        {error && <Alert severity="error" sx={{ mb: 1.5 }}>{error}</Alert>}
        {activeTab === 'cross_source' && (
          <Paper
            variant="outlined"
            sx={{
              mb: 1.25,
              px: 1.5,
              py: 0.9,
              borderRadius: 2,
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'space-between',
              gap: 1.5,
              flexWrap: 'wrap',
              bgcolor: 'action.hover',
            }}
          >
            <FormControlLabel
              sx={{ m: 0 }}
              control={
                <Switch
                  size="small"
                  checked={includeCustomInCrossSource}
                  disabled={loading || applying}
                  onChange={(_, checked) => {
                    setIncludeCustomInCrossSource(checked)
                    loadPreview(true, checked)
                  }}
                />
              }
              label={<Typography variant="body2" sx={{ fontWeight: 700 }}>包含自定义标签</Typography>}
            />
            <Typography variant="caption" color="text.secondary">
              {includeCustomInCrossSource
                ? '已开启：同步 / NFO / 自定义三方跨源比对（默认保护自定义标签）'
                : '默认关闭：仅比对「同步标签」与「导入的 NFO 标签」，不触碰自定义标签'}
            </Typography>
          </Paper>
        )}
        {loading ? (
          <Stack spacing={1.5} sx={{ alignItems: 'center', py: 5 }}>
            <CircularProgress size={28}/>
            <Typography variant="body2" color="text.secondary">正在按来源分组扫描重复标签…</Typography>
          </Stack>
        ) : currentGroups.length === 0 ? (
          <Stack spacing={1} sx={{ alignItems: 'center', py: 4 }}>
            <CheckCircleOutlineRoundedIcon color="success" sx={{ fontSize: 40 }}/>
            <Typography variant="subtitle1" sx={{ fontWeight: 700 }}>{activeMeta.emptyTitle}</Typography>
            <Typography variant="body2" color="text.secondary" sx={{ textAlign: 'center', maxWidth: 460 }}>
              {activeMeta.emptyDesc}
            </Typography>
          </Stack>
        ) : (
          <Stack spacing={1.25}>
            <Alert severity={activeMeta.severity} icon={false} sx={{ py: 0.7 }}>
              {activeMeta.banner}
            </Alert>
            <Stack spacing={1} sx={{ maxHeight: 420, overflowY: 'auto', pr: 0.5 }}>
              {currentGroups.map((group) => {
                const checked = selectedKeys.has(group.groupKey)
                const activeTargetKey = targetByGroup[group.groupKey] || `${group.suggestedTargetKind}:${group.suggestedTargetId}`
                const targetItem = group.items.find(i => itemKey(i) === activeTargetKey) ?? group.items[0]
                const sourceItems = group.items.filter(i => itemKey(i) !== itemKey(targetItem))
                return (
                  <Paper
                    key={group.groupKey}
                    variant="outlined"
                    sx={{
                      p: 1.25,
                      borderRadius: 2,
                      borderColor: checked ? 'primary.main' : 'divider',
                      opacity: checked ? 1 : 0.72,
                      transition: 'border-color .16s ease, opacity .16s ease',
                    }}
                  >
                    <Stack direction="row" spacing={1} sx={{ alignItems: 'flex-start' }}>
                      <Checkbox
                        size="small"
                        checked={checked}
                        disabled={applying}
                        onChange={() => toggleGroup(group.groupKey)}
                        sx={{ p: 0.25, mt: 0.15 }}
                      />
                      <Box sx={{ flex: 1, minWidth: 0 }}>
                        <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', mb: 0.75 }}>
                          <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                            <Chip size="small" color={reasonColor(group.reason)} variant="outlined" label={group.reasonLabel} sx={{ height: 22, fontWeight: 700 }}/>
                            <Typography variant="caption" color="text.secondary">
                              左侧移除项将并入右侧「保留目标」
                            </Typography>
                          </Stack>
                          <Button
                            size="small"
                            variant="text"
                            startIcon={<SwapHorizRoundedIcon fontSize="small"/>}
                            disabled={applying}
                            onClick={() => cycleGroupTarget(group)}
                            sx={{ py: 0, minHeight: 24, fontSize: '0.76rem' }}
                          >
                            切换方向
                          </Button>
                        </Stack>
                        <Stack direction="row" spacing={0.75} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                          {sourceItems.map((item) => (
                            <Chip
                              key={itemKey(item)}
                              clickable
                              size="small"
                              variant="outlined"
                              onClick={() => setTargetByGroup(prev => ({ ...prev, [group.groupKey]: itemKey(item) }))}
                              label={`${item.name}（${sourceBadgeLabel(item)} · ${item.movieCount}部）`}
                              sx={{ fontWeight: 500 }}
                            />
                          ))}
                          <Stack direction="row" spacing={0.25} sx={{ alignItems: 'center', color: 'primary.main', px: 0.25 }}>
                            <ArrowForwardRoundedIcon sx={{ fontSize: 16 }}/>
                            <Typography variant="caption" sx={{ fontWeight: 700 }}>并入保留</Typography>
                          </Stack>
                          <Chip
                            key={itemKey(targetItem)}
                            clickable
                            size="small"
                            color="primary"
                            variant="filled"
                            onClick={() => cycleGroupTarget(group)}
                            label={`✓ ${targetItem.name}（${sourceBadgeLabel(targetItem)} · ${targetItem.movieCount}部）`}
                            sx={{ fontWeight: 750 }}
                          />
                        </Stack>
                      </Box>
                    </Stack>
                  </Paper>
                )
              })}
            </Stack>
          </Stack>
        )}
      </DialogContent>
      <DialogActions sx={{ px: 2, py: 1.25 }}>
        <Button onClick={onClose} disabled={applying}>关闭</Button>
        <Button
          variant="contained"
          disabled={loading || applying || currentSelectedGroups.length === 0}
          startIcon={<MergeTypeRoundedIcon/>}
          onClick={() => void applySelectedInTab()}
        >
          {applying ? '合并中…' : `合并本页已选（${currentSelectedGroups.length} 组）`}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
