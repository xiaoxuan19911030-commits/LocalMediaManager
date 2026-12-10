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
import type {
  ActorDuplicateGroup,
  AiActorDuplicateGroupSuggestion,
  AiActorDuplicateLatestState,
  AiActorDuplicateSuggestionResult,
  AiActorDuplicateTaskSnapshot,
} from '@/types/media'
import type { AiProviderStatus } from '@/types/settings'

const normalizeActorKey = (value: string) => value.normalize('NFKC').trim().toLocaleLowerCase().replace(/[\s_.\-·'’]+/g, '')
const aiTaskActiveStatuses = new Set(['Pending', 'Preparing', 'Retrying', 'Running', 'Cancelling'])
const isAiTaskActive = (status?: string) => Boolean(status && aiTaskActiveStatuses.has(status))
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
  const [aiTask, setAiTask] = useState<AiActorDuplicateTaskSnapshot>()
  const [aiLastFinishedTask, setAiLastFinishedTask] = useState<AiActorDuplicateTaskSnapshot>()
  const [aiDupRequestBusy, setAiDupRequestBusy] = useState(false)
  const [aiDupError, setAiDupError] = useState('')
  const [aiDupResult, setAiDupResult] = useState<AiActorDuplicateSuggestionResult>()
  const [aiDupTargetNames, setAiDupTargetNames] = useState<Record<string, string>>({})
  const aiDupBusy = isAiTaskActive(aiTask?.status)
  const aiDupTotal = aiTask?.progressTotal || initialTotalActors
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

  const applyAiLatestState = useCallback((state: AiActorDuplicateLatestState) => {
    setAiTask(state.activeTask ?? undefined)
    setAiLastFinishedTask(state.latestFinishedTask ?? undefined)
    const result = state.result
    if (result) {
      setAiDupResult(result)
      setAiDupTargetNames((prev) => {
        const next = { ...prev }
        for (const group of result.groups) {
          const key = aiDupGroupKey(group)
          if (!next[key]) next[key] = group.targetName || group.actors[0]?.name || ''
        }
        return next
      })
    } else {
      setAiDupResult(undefined)
    }
  }, [])

  useEffect(() => {
    if (!open) return
    let cancelled = false
    setDupLoading(true)
    setAiTask(undefined)
    setAiLastFinishedTask(undefined)
    setAiDupRequestBusy(false)
    setAiDupError('')
    setAiDupResult(undefined)
    setAiDupTargetNames({})
    bridge.aiProviderStatus().then(setAiStatus).catch(() => undefined)
    bridge.getLatestAiActorDuplicates()
      .then((state) => { if (!cancelled) applyAiLatestState(state) })
      .catch((reason: Error) => { if (!cancelled) onErrorRef.current(reason.message) })
    bridge.actorDuplicates()
      .then((list) => {
        if (cancelled) return
        setDuplicateGroups(list)
        initDuplicateDialogState(list)
      })
      .catch((reason: Error) => { if (!cancelled) onErrorRef.current(reason.message) })
      .finally(() => { if (!cancelled) setDupLoading(false) })
    return () => { cancelled = true }
  }, [applyAiLatestState, initDuplicateDialogState, open])

  useEffect(() => {
    if (!open || !isAiTaskActive(aiTask?.status)) return
    let cancelled = false
    const tick = async () => {
      try {
        const state = await bridge.getLatestAiActorDuplicates()
        if (cancelled) return
        applyAiLatestState(state)
        setAiDupError('')
      } catch (reason) {
        if (!cancelled) setAiDupError(reason instanceof Error ? reason.message : '读取 AI 演员查重进度失败。')
      }
    }
    const timer = window.setInterval(() => { void tick() }, 2500)
    return () => {
      cancelled = true
      window.clearInterval(timer)
    }
  }, [aiTask?.id, aiTask?.status, applyAiLatestState, open])

  const startAiDuplicateScan = async () => {
    if (aiDupBusy || aiDupRequestBusy) return
    setAiDupRequestBusy(true)
    setAiDupError('')
    setAiLastFinishedTask(undefined)
    setAiDupResult(undefined)
    setAiDupTargetNames({})
    try {
      const started = await bridge.startAiActorDuplicateScan()
      setAiTask(started)
      onNotice('已创建 AI 演员查重后台任务，可关闭窗口在任务中心查看进度')
    } catch (reason) {
      setAiDupError(reason instanceof Error ? reason.message : '创建 AI 演员查重后台任务失败。')
    } finally {
      setAiDupRequestBusy(false)
    }
  }

  const stopAiDuplicateScan = async () => {
    if (!aiTask || !isAiTaskActive(aiTask.status) || aiDupRequestBusy) return
    setAiDupRequestBusy(true)
    try {
      await bridge.cancelTask(aiTask.id)
      setAiTask((current) => current ? { ...current, status: 'Cancelled' } : current)
      onNotice('已请求停止 AI 演员查重后台任务。')
    } catch (reason) {
      setAiDupError(reason instanceof Error ? reason.message : '停止 AI 演员查重任务失败。')
    } finally {
      setAiDupRequestBusy(false)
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
        onClose()
      }}
      fullWidth
      maxWidth="md"
    >
      <DialogTitle>整理疑似重复演员</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.5}>
          <Typography variant="body2" color="text.secondary">
            全库扫描全部演员（含刮削演员与自定义演员），按规范化主名一致、核心名一致、双向别名互指（默认勾选）以及完整名/空别名单向指向（默认不勾选）检测，避免短昵称误合并。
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
                      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, flexWrap: 'wrap' }}>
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
                              <StatusBadge tone={group.highConfidence ? 'warning' : 'info'} label={group.highConfidence ? '高置信度重复' : '单向别名待确认'} />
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
                          sx={{ width: { xs: '100%', sm: 200 }, minWidth: 0 }}
                        />
                        <Button
                          size="small"
                          variant="outlined"
                          disabled={dupBusy || !targetName.trim()}
                          onClick={() => void mergeDuplicateGroups([group])}
                          sx={{ flexShrink: 0, whiteSpace: 'nowrap' }}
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
                <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>AI 识别马甲 / 日英译名重复（支持联网与模型知识复核）</Typography>
              </Stack>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center' }}>
                {!aiStatus?.configured && (
                  <Button size="small" variant="text" onClick={() => { onClose(); navigate('/ai-providers?configure=1') }}>
                    前往配置 AI
                  </Button>
                )}
                {aiDupBusy && (
                  <Button size="small" color="inherit" variant="text" disabled={aiDupRequestBusy} onClick={() => void stopAiDuplicateScan()}>
                    停止
                  </Button>
                )}
                <Button
                  size="small"
                  variant="outlined"
                  startIcon={aiDupBusy || aiDupRequestBusy ? <CircularProgress size={14}/> : <AutoAwesomeRoundedIcon/>}
                  disabled={aiDupBusy || aiDupRequestBusy || dupBusy || !aiStatus?.configured}
                  onClick={() => void startAiDuplicateScan()}
                >
                  {aiDupBusy
                    ? (aiDupTotal > 0
                      ? `AI 全库识别中 (${aiTask?.progressCurrent ?? 0}/${aiDupTotal})…`
                      : 'AI 全库识别中…')
                    : aiDupRequestBusy
                      ? '正在创建 AI 查重任务…'
                      : 'AI 全库识别马甲/别名重复'}
                </Button>
              </Stack>
            </Stack>
            {aiTask?.summary && aiDupBusy && <Alert severity="info">{aiTask.summary}</Alert>}
            {!aiDupBusy && aiLastFinishedTask?.status === 'Failed' && (
              <Alert severity="error">
                上次 AI 查重失败：{aiLastFinishedTask.errorMessage || aiLastFinishedTask.summary || '未知错误'}{aiDupResult?.groups.length ? '（下方保留了中断前已扫出的部分结果）' : ''}
              </Alert>
            )}
            {!aiDupBusy && aiLastFinishedTask?.status === 'Cancelled' && (
              <Alert severity="warning">
                上次 AI 查重已手动停止（已检视 {aiLastFinishedTask.progressCurrent}/{aiLastFinishedTask.progressTotal} 位演员）。
              </Alert>
            )}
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
                  ) : (!aiLastFinishedTask || aiLastFinishedTask.status === 'Completed') ? (
                    <Alert severity="success">AI 未发现额外可合并的中/日/英马甲或同人重复组。</Alert>
                  ) : null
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
        <Button disabled={dupBusy} onClick={onClose}>关闭</Button>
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
