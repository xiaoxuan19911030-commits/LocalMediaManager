import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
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
  Paper,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge } from '@/services/bridge'
import type { ActorDuplicateGroup } from '@/types/media'
import type { AiActorDuplicateGroupSuggestion, AiActorDuplicateSuggestionResult, AiProviderStatus } from '@/types/settings'

const normalizeActorKey = (value: string) => value.normalize('NFKC').trim().toLocaleLowerCase().replace(/[\s_.\-·'’]+/g, '')
const cleanAliasesForDisplay = (name?: string, alias?: string) => {
  if (!alias?.trim()) return ''
  const primaryKey = name ? normalizeActorKey(name) : ''
  const seen = new Set<string>()
  const result: string[] = []
  for (const part of alias.split(/[,，/／]/).map(s => s.trim()).filter(Boolean)) {
    const key = normalizeActorKey(part)
    if (!key || (primaryKey && key === primaryKey) || seen.has(key)) continue
    seen.add(key)
    result.push(part)
  }
  return result.join(', ')
}
const aiDupGroupKey = (group: AiActorDuplicateGroupSuggestion) => `${group.recommendedPrimaryId}:${group.actors.map(a => a.actorId).join(',')}`
const aiDupMemberSignature = (group: AiActorDuplicateGroupSuggestion) => [...group.actors].map(a => a.actorId).sort((a, b) => a - b).join(',')

export function ActorDuplicatesDialog({
  open,
  onClose,
  onMerged,
  onNotice,
  onError,
  initialTotalActors = 0,
}: {
  open: boolean
  onClose: () => void
  onMerged: (remainingRuleGroups: number) => void
  onNotice: (message: string) => void
  onError: (message: string) => void
  initialTotalActors?: number
}) {
  const navigate = useNavigate()
  const [dupLoading, setDupLoading] = useState(false)
  const [duplicateGroups, setDuplicateGroups] = useState<ActorDuplicateGroup[]>([])
  const [dupSelectedKeys, setDupSelectedKeys] = useState<Set<string>>(new Set())
  const [dupTargetNames, setDupTargetNames] = useState<Record<string, string>>({})
  const [dupBusy, setDupBusy] = useState(false)
  const [aiStatus, setAiStatus] = useState<AiProviderStatus>()
  const [aiDupBusy, setAiDupBusy] = useState(false)
  const [aiDupError, setAiDupError] = useState('')
  const [aiDupResult, setAiDupResult] = useState<AiActorDuplicateSuggestionResult>()
  const [aiDupTargetNames, setAiDupTargetNames] = useState<Record<string, string>>({})
  const [aiDupProgress, setAiDupProgress] = useState<{ inspected: number; total: number } | null>(null)
  const aiDupAbortRef = useRef<AbortController | null>(null)
  const onErrorRef = useRef(onError)
  onErrorRef.current = onError

  const initDuplicateDialogState = useCallback((list: ActorDuplicateGroup[]) => {
    const selected = new Set<string>()
    const names: Record<string, string> = {}
    for (const group of list) {
      if (group.highConfidence) selected.add(group.groupKey)
      names[group.groupKey] = group.suggestedTargetName
    }
    setDupSelectedKeys(selected)
    setDupTargetNames(names)
  }, [])

  const stopAiDuplicateScan = useCallback(() => {
    aiDupAbortRef.current?.abort()
    aiDupAbortRef.current = null
    setAiDupBusy(false)
  }, [])

  useEffect(() => {
    if (!open) {
      stopAiDuplicateScan()
      return
    }
    setDupLoading(true)
    setAiDupBusy(false)
    setAiDupError('')
    setAiDupResult(undefined)
    setAiDupTargetNames({})
    setAiDupProgress(null)
    bridge.aiProviderStatus().then(setAiStatus).catch(() => undefined)
    bridge.actorDuplicates()
      .then((list) => {
        setDuplicateGroups(list)
        initDuplicateDialogState(list)
      })
      .catch((reason: Error) => onErrorRef.current(reason.message))
      .finally(() => setDupLoading(false))
  }, [initDuplicateDialogState, open, stopAiDuplicateScan])

  const runAiDuplicateScan = async () => {
    if (aiDupBusy) return
    aiDupAbortRef.current?.abort()
    const controller = new AbortController()
    aiDupAbortRef.current = controller
    setAiDupBusy(true)
    setAiDupError('')
    setAiDupResult(undefined)
    setAiDupTargetNames({})
    setAiDupProgress({ inspected: 0, total: initialTotalActors })

    const seenSignatures = new Set<string>()
    const mergedGroups: AiActorDuplicateGroupSuggestion[] = []
    let inspectedTotal = 0
    let totalElapsed = 0
    let modelName = ''
    let totalActors = initialTotalActors
    let offset = 0

    try {
      while (!controller.signal.aborted) {
        const res = await bridge.suggestAiActorDuplicates(undefined, 100, offset, controller.signal)
        if (controller.signal.aborted) break
        modelName = res.model || modelName
        inspectedTotal += res.inspectedActors
        totalElapsed += res.elapsedMs
        totalActors = res.totalActors && res.totalActors > 0 ? res.totalActors : Math.max(totalActors, inspectedTotal)

        for (const group of res.groups) {
          const sig = aiDupMemberSignature(group)
          if (!sig || seenSignatures.has(sig)) continue
          seenSignatures.add(sig)
          mergedGroups.push(group)
        }

        setAiDupProgress({ inspected: inspectedTotal, total: totalActors })
        setAiDupResult({
          model: modelName,
          inspectedActors: inspectedTotal,
          totalActors,
          groups: [...mergedGroups],
          elapsedMs: totalElapsed,
          hasMore: res.hasMore,
        })
        setAiDupTargetNames((prev) => {
          const next = { ...prev }
          for (const group of mergedGroups) {
            const key = aiDupGroupKey(group)
            if (!next[key]) next[key] = group.targetName || group.actors[0]?.name || ''
          }
          return next
        })

        const nextOffset = res.nextOffset ?? (offset + res.inspectedActors)
        if (!res.hasMore || res.inspectedActors === 0 || nextOffset <= offset) break
        offset = nextOffset
      }
    } catch (reason) {
      if (!controller.signal.aborted) {
        setAiDupError(reason instanceof Error ? reason.message : 'AI 识别马甲/别名重复失败。')
      }
    } finally {
      if (aiDupAbortRef.current === controller) aiDupAbortRef.current = null
      setAiDupBusy(false)
    }
  }

  const mergeAiDuplicateGroup = async (group: AiActorDuplicateGroupSuggestion) => {
    if (dupBusy || group.actors.length < 2) return
    const key = aiDupGroupKey(group)
    const targetName = (aiDupTargetNames[key] ?? group.targetName).trim()
    if (!targetName) return
    setDupBusy(true)
    try {
      const mergedIds = new Set(group.actors.map(a => a.actorId))
      await bridge.mergeActors([...mergedIds], targetName)
      onNotice(`已合并 AI 建议分组至「${targetName}」，保留全部别名并去重关联影片。`)
      setAiDupResult(prev => prev ? { ...prev, groups: prev.groups.filter(item => aiDupGroupKey(item) !== key) } : prev)
      const nextRuleGroups = duplicateGroups.filter(item => !item.actors.some(a => mergedIds.has(a.id)))
      setDuplicateGroups(nextRuleGroups)
      setDupSelectedKeys(prev => {
        const next = new Set(prev)
        for (const g of duplicateGroups) {
          if (g.actors.some(a => mergedIds.has(a.id))) next.delete(g.groupKey)
        }
        return next
      })
      onMerged(nextRuleGroups.length)
    } catch (reason) {
      onErrorRef.current(reason instanceof Error ? reason.message : '合并 AI 建议重复演员失败。')
    } finally {
      setDupBusy(false)
    }
  }

  const mergeDuplicateGroups = async (groups: ActorDuplicateGroup[]) => {
    if (!groups.length || dupBusy) return
    setDupBusy(true)
    let mergedGroupsCount = 0
    const mergedKeys = new Set<string>()
    const mergedActorIds = new Set<number>()
    try {
      for (const group of groups) {
        const targetName = (dupTargetNames[group.groupKey] ?? group.suggestedTargetName).trim()
        if (!targetName || group.actors.length < 2) continue
        await bridge.mergeActors(group.actors.map(a => a.id), targetName)
        mergedGroupsCount++
        mergedKeys.add(group.groupKey)
        for (const actor of group.actors) mergedActorIds.add(actor.id)
      }
      onNotice(`已完成 ${mergedGroupsCount} 组重复演员合并，已保留全部别名并去重关联影片。`)
      const remaining = duplicateGroups.filter(item => !mergedKeys.has(item.groupKey) && !item.actors.some(a => mergedActorIds.has(a.id)))
      setDuplicateGroups(remaining)
      setDupSelectedKeys(prev => {
        const next = new Set(prev)
        for (const k of mergedKeys) next.delete(k)
        return next
      })
      setAiDupResult(prev => prev
        ? { ...prev, groups: prev.groups.filter(item => !item.actors.some(a => mergedActorIds.has(a.actorId))) }
        : prev)
      onMerged(remaining.length)
      if (remaining.length === 0 && !(aiDupResult && aiDupResult.groups.some(item => !item.actors.some(a => mergedActorIds.has(a.actorId))))) {
        onClose()
      }
    } catch (reason) {
      onErrorRef.current(reason instanceof Error ? reason.message : '合并重复演员失败。')
    } finally {
      setDupBusy(false)
    }
  }

  return (
    <Dialog
      open={open}
      onClose={() => {
        if (dupBusy) return
        stopAiDuplicateScan()
        onClose()
      }}
      fullWidth
      maxWidth="md"
    >
      <DialogTitle>整理疑似重复演员</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          <Typography variant="body2" color="text.secondary">
            全库扫描全部演员（含刮削演员与自定义演员），按“别名重叠 / 去除数字与系列后缀后核心名相同 / 名称前缀相似”分组检测。高置信度分组已默认勾选；前缀相似项请核对后再勾选合并。
          </Typography>
          {dupLoading ? (
            <Typography variant="body2" color="text.secondary" sx={{ py: 3, textAlign: 'center' }}>正在扫描全库演员列表…</Typography>
          ) : duplicateGroups.length === 0 ? (
            <Alert severity="success">当前没有检测到规则匹配的重复演员。</Alert>
          ) : (
            <Stack spacing={1} sx={{ maxHeight: '55vh', overflowY: 'auto', pr: 0.5 }}>
              {duplicateGroups.map((group) => {
                const checked = dupSelectedKeys.has(group.groupKey)
                const targetName = dupTargetNames[group.groupKey] ?? group.suggestedTargetName
                return (
                  <Paper key={group.groupKey} variant="outlined" sx={{ p: 1.25, borderRadius: 2 }}>
                    <Stack spacing={1}>
                      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
                        <FormControlLabel
                          control={
                            <Checkbox
                              size="small"
                              checked={checked}
                              onChange={(e) => setDupSelectedKeys((prev) => {
                                const next = new Set(prev)
                                if (e.target.checked) next.add(group.groupKey)
                                else next.delete(group.groupKey)
                                return next
                              })}
                            />
                          }
                          label={
                            <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                              <StatusBadge tone={group.highConfidence ? 'warning' : 'info'} label={group.highConfidence ? '高置信度重复' : '前缀相似待确认'} />
                              <Typography variant="caption" color="text.secondary">{group.reason}</Typography>
                            </Stack>
                          }
                          sx={{ flex: 1, m: 0 }}
                        />
                        <TextField
                          size="small"
                          label="合并后主名称"
                          value={targetName}
                          onChange={(e) => setDupTargetNames(prev => ({ ...prev, [group.groupKey]: e.target.value }))}
                          sx={{ width: { xs: '100%', sm: 200 } }}
                        />
                        <Button
                          size="small"
                          variant="outlined"
                          disabled={dupBusy || !targetName.trim()}
                          onClick={() => void mergeDuplicateGroups([group])}
                          sx={{ flexShrink: 0 }}
                        >
                          仅合并此组
                        </Button>
                      </Stack>
                      <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75, pl: { sm: 3.5 } }}>
                        {group.actors.map((member) => {
                          const memberAlias = cleanAliasesForDisplay(member.name, member.alias)
                          return (
                            <Tooltip key={member.id} title={memberAlias ? `别名：${memberAlias}` : '无别名'}>
                              <Box sx={{
                                px: 1,
                                py: 0.35,
                                borderRadius: 1.5,
                                border: 1,
                                borderColor: 'divider',
                                bgcolor: 'action.hover',
                                fontSize: '.82rem',
                                maxWidth: 'min(100%, 360px)',
                                whiteSpace: 'nowrap',
                                overflow: 'hidden',
                                textOverflow: 'ellipsis',
                              }}>
                                <strong>{member.name}</strong> · {member.movieCount} 部
                                {memberAlias ? ` (${memberAlias})` : ''}
                              </Box>
                            </Tooltip>
                          )
                        })}
                      </Box>
                    </Stack>
                  </Paper>
                )
              })}
            </Stack>
          )}
          <Divider/>
          <Stack spacing={1.25}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                <AutoAwesomeRoundedIcon fontSize="small" color="primary"/>
                <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>AI 识别马甲 / 日英译名重复（预览建议）</Typography>
              </Stack>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center' }}>
                {!aiStatus?.configured && (
                  <Button size="small" variant="text" onClick={() => { stopAiDuplicateScan(); onClose(); navigate('/ai-providers?configure=1') }}>
                    前往配置 AI
                  </Button>
                )}
                {aiDupBusy && (
                  <Button size="small" color="inherit" variant="text" onClick={stopAiDuplicateScan}>
                    停止
                  </Button>
                )}
                <Button
                  size="small"
                  variant="outlined"
                  startIcon={aiDupBusy ? <CircularProgress size={14}/> : <AutoAwesomeRoundedIcon/>}
                  disabled={aiDupBusy || dupBusy || !aiStatus?.configured}
                  onClick={() => void runAiDuplicateScan()}
                >
                  {aiDupBusy
                    ? (aiDupProgress && aiDupProgress.total > 0
                      ? `AI 全库分批识别中 (${aiDupProgress.inspected}/${aiDupProgress.total})…`
                      : 'AI 全库识别中…')
                    : 'AI 全库识别马甲/别名重复'}
                </Button>
              </Stack>
            </Stack>
            {aiDupError && <Alert severity="error">{aiDupError}</Alert>}
            {aiDupResult && (
              <Stack spacing={1}>
                <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                  {aiDupResult.model && <StatusBadge tone="info" label={aiDupResult.model}/>}
                  <Chip
                    size="small"
                    variant="outlined"
                    label={aiDupResult.totalActors && aiDupResult.totalActors > aiDupResult.inspectedActors
                      ? `已检视 ${aiDupResult.inspectedActors} / ${aiDupResult.totalActors} 位演员`
                      : `已检视 ${aiDupResult.inspectedActors} 位演员`}
                  />
                  <Chip size="small" variant="outlined" label={`${aiDupResult.elapsedMs} ms`}/>
                </Stack>
                {aiDupResult.groups.length === 0 ? (
                  aiDupBusy ? (
                    <Alert severity="info">正在继续分批检视剩余演员，暂未发现可合并重复组…</Alert>
                  ) : (
                    <Alert severity="success">AI 未发现额外可合并的中/日/英马甲或同人重复组。</Alert>
                  )
                ) : (
                  <Stack spacing={1} sx={{ maxHeight: '35vh', overflowY: 'auto', pr: 0.5 }}>
                    {aiDupResult.groups.map((group) => {
                      const key = aiDupGroupKey(group)
                      const targetName = aiDupTargetNames[key] ?? group.targetName
                      return (
                        <Paper key={key} variant="outlined" sx={{ p: 1.25, borderRadius: 2 }}>
                          <Stack spacing={1}>
                            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
                              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap', flex: 1 }}>
                                <StatusBadge tone={group.confidence >= 0.8 ? 'warning' : 'info'} label={`置信度 ${Math.round(group.confidence * 100)}%`}/>
                                <Typography variant="caption" color="text.secondary">{group.reason}</Typography>
                              </Stack>
                              <TextField
                                size="small"
                                label="合并后主名称"
                                value={targetName}
                                onChange={e => setAiDupTargetNames(prev => ({ ...prev, [key]: e.target.value }))}
                                sx={{ width: { xs: '100%', sm: 200 } }}
                              />
                              <Button
                                size="small"
                                variant="contained"
                                disabled={dupBusy || !targetName.trim() || group.actors.length < 2}
                                onClick={() => void mergeAiDuplicateGroup(group)}
                                sx={{ flexShrink: 0 }}
                              >
                                合并此组
                              </Button>
                            </Stack>
                            <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75 }}>
                              {group.actors.map(member => {
                                const memberAlias = cleanAliasesForDisplay(member.name, member.alias ?? undefined)
                                return (
                                  <Tooltip key={member.actorId} title={memberAlias ? `别名：${memberAlias}` : '无别名'}>
                                    <Box sx={{ px: 1, py: 0.35, borderRadius: 1.5, border: 1, borderColor: 'divider', bgcolor: 'action.hover', fontSize: '.82rem' }}>
                                      <strong>{member.name}</strong> · {member.movieCount} 部
                                      {memberAlias ? ` (${memberAlias})` : ''}
                                    </Box>
                                  </Tooltip>
                                )
                              })}
                            </Box>
                          </Stack>
                        </Paper>
                      )
                    })}
                  </Stack>
                )}
              </Stack>
            )}
          </Stack>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button disabled={dupBusy} onClick={() => { stopAiDuplicateScan(); onClose() }}>关闭</Button>
        <Button
          variant="contained"
          disabled={dupBusy || dupSelectedKeys.size === 0}
          onClick={() => void mergeDuplicateGroups(duplicateGroups.filter(g => dupSelectedKeys.has(g.groupKey)))}
        >
          {dupBusy ? '合并中…' : `合并已选分组 (${dupSelectedKeys.size})`}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
