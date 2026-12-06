import CheckCircleRoundedIcon from '@mui/icons-material/CheckCircleRounded'
import CleaningServicesRoundedIcon from '@mui/icons-material/CleaningServicesRounded'
import CompareRoundedIcon from '@mui/icons-material/CompareRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import ExpandLessRoundedIcon from '@mui/icons-material/ExpandLessRounded'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'
import LayersRoundedIcon from '@mui/icons-material/LayersRounded'
import OpenInNewRoundedIcon from '@mui/icons-material/OpenInNewRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import StopRoundedIcon from '@mui/icons-material/StopRounded'
import VisibilityRoundedIcon from '@mui/icons-material/VisibilityRounded'
import { Alert, Box, Button, Card, CardContent, Checkbox, Chip, Collapse, Dialog, DialogActions, DialogContent, DialogTitle, LinearProgress, MenuItem, Paper, Radio, Snackbar, Stack, Tab, Tabs, TextField, Tooltip, Typography } from '@mui/material'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { EmptyState, StatCard, SurfaceSection } from '@/components/ProductComponents'
import { SafeDeleteDialog } from '@/components/SafeDeleteDialog'
import { SmartImage } from '@/components/SmartImage'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge, isUserStateOrPlaybackPath, LMM_DATA_CHANGED_EVENT, LMM_DELETION_CHANGED_EVENT } from '@/services/bridge'
import { clientCapabilities } from '@/services/clientPlatform'
import { movieThumbnailUrl, prefetchMovieImageTickets } from '@/services/imageResources'
import { formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'
import { formatBytes, pathBaseName } from '@/utils/format'
import type { DuplicateDeleteGroupCommand, DuplicateDeletePreview, DuplicateGroup, DuplicateMovie, DuplicateResults, MediaLibrary, MultiFileDuplicateFile, MultiFileDuplicateGroup, MultiFileDuplicateResults, MultiFileVisualVerifyMovie, SafeDeletePreviewCommand, VisualDuplicateGroup, VisualDuplicateItem, VisualDuplicateStatus } from '@/types/media'

type DuplicateRule = 'all' | 'code' | 'path' | 'hash'
type DuplicateTabMode = 'rules' | 'multiFile' | 'visual'
type MultiFileBucketFilter = 'all' | 'same_edition_dup' | 'cross_edition' | 'suspect_part' | 'normal_parts'
type MultiFileEditionFilter = 'all' | 'censored' | 'uncensored' | 'cracked' | 'other'
type MultiFileKeepStrategy = 'quality' | 'earliest'

export default function OrganizerPage({ search = '', embedded = false }: { search?: string; embedded?: boolean }) {
  const location = useLocation()
  if (location.pathname === '/organizer') return <Navigate to="/data-center?tab=duplicates" replace/>
  return <DuplicateOrganizerView search={search} embedded={embedded}/>
}

export function DuplicateOrganizerView({ search = '', embedded = false }: { search?: string; embedded?: boolean }) {
  const navigate = useNavigate()
  const [mode, setMode] = useState<DuplicateTabMode>('rules')
  const [rule, setRule] = useState<DuplicateRule>('all')
  const [data, setData] = useState<DuplicateResults>()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState('')
  const [expanded, setExpanded] = useState<Record<string, boolean>>({})
  const [selectedGroups, setSelectedGroups] = useState<string[]>([])
  const [keepByGroup, setKeepByGroup] = useState<Record<string, number>>({})
  const [deletePreview, setDeletePreview] = useState<DuplicateDeletePreview>()
  const [deletePlan, setDeletePlan] = useState<DuplicateDeleteGroupCommand[]>([])
  const [deleteSourceMode, setDeleteSourceMode] = useState<DuplicateTabMode>('rules')

  const [visualScope, setVisualScope] = useState<'uncoded' | 'all'>('uncoded')
  const [visualMode, setVisualMode] = useState<'cross' | 'fast' | 'deep'>('cross')
  const [visualLibraryId, setVisualLibraryId] = useState<number | 'all'>('all')
  const [visualConcurrency, setVisualConcurrency] = useState<number | 'auto'>('auto')
  const [visualMaxDistance, setVisualMaxDistance] = useState<number>(10)
  const [visualStatus, setVisualStatus] = useState<VisualDuplicateStatus>()
  const [visualError, setVisualError] = useState('')
  const [visualExpanded, setVisualExpanded] = useState<Record<string, boolean>>({})
  const [visualSelectedGroups, setVisualSelectedGroups] = useState<string[]>([])
  const [visualKeepByGroup, setVisualKeepByGroup] = useState<Record<string, number>>({})
  const [multiVerifyByMovie, setMultiVerifyByMovie] = useState<Record<number, MultiFileVisualVerifyMovie>>({})
  const [multiVerifyBusyIds, setMultiVerifyBusyIds] = useState<Record<number, boolean>>({})
  const [multiVerifyBatchBusy, setMultiVerifyBatchBusy] = useState(false)

  const [multiBucket, setMultiBucket] = useState<MultiFileBucketFilter>('all')
  const [multiEdition, setMultiEdition] = useState<MultiFileEditionFilter>('all')
  const [multiLibraryId, setMultiLibraryId] = useState<number | 'all'>('all')
  const [multiKeepStrategy, setMultiKeepStrategy] = useState<MultiFileKeepStrategy>('quality')
  const [multiData, setMultiData] = useState<MultiFileDuplicateResults>()
  const [multiError, setMultiError] = useState('')
  const [multiLibraries, setMultiLibraries] = useState<MediaLibrary[]>([])
  const [multiExpanded, setMultiExpanded] = useState<Record<number, boolean>>({})
  const [multiDeleteIdsByMovie, setMultiDeleteIdsByMovie] = useState<Record<number, number[]>>({})
  const [multiDeleteCommand, setMultiDeleteCommand] = useState<SafeDeletePreviewCommand>()
  const [multiClearPartsOpen, setMultiClearPartsOpen] = useState(false)
  const [multiTrackedTaskId, setMultiTrackedTaskId] = useState<number>()
  const [serverDeleteCaps, setServerDeleteCaps] = useState<{ permanentDelete: boolean; recycleBin: boolean }>(() => {
    const caps = clientCapabilities()
    return { permanentDelete: !caps.canRevealLocalFile, recycleBin: caps.canRevealLocalFile }
  })

  const syncVisualGroupDefaults = useCallback((status: VisualDuplicateStatus) => {
    void prefetchMovieImageTickets(status.groups.flatMap((group) => group.items.map((item) => item.movieId)))
    setVisualExpanded((current) => {
      const next = { ...current }
      for (const group of status.groups) next[group.groupKey] ??= true
      return next
    })
    setVisualKeepByGroup((current) => {
      const next = { ...current }
      for (const group of status.groups) {
        if (!next[group.groupKey]) {
          next[group.groupKey] = group.items.find((item) => item.recommendation === '建议保留')?.movieId ?? group.items[0]?.movieId ?? 0
        }
      }
      return next
    })
  }, [])

  const loadVisualStatus = useCallback((signal?: AbortSignal) => {
    setVisualError('')
    return bridge.visualDuplicateStatus(signal).then((status) => {
      if (signal?.aborted) return status
      setVisualStatus(status)
      syncVisualGroupDefaults(status)
      return status
    }).catch((reason: Error) => {
      if (!signal?.aborted) setVisualError(reason.message)
      return undefined
    })
  }, [syncVisualGroupDefaults])

  const loadSeqRef = useRef(0)
  const load = useCallback(() => {
    const seq = ++loadSeqRef.current
    setData(undefined)
    setError('')
    bridge.duplicates(rule).then((result) => {
      if (seq !== loadSeqRef.current) return
      void prefetchMovieImageTickets(result.groups.flatMap((group) => group.items.map((item) => item.movieId)))
      setData(result)
      setExpanded((current) => {
        const next = { ...current }
        for (const group of result.groups) next[groupKey(group)] ??= true
        return next
      })
      setKeepByGroup((current) => {
        const next = { ...current }
        for (const group of result.groups) {
          const key = groupKey(group)
          if (!next[key]) next[key] = group.items.find((item) => item.recommendation === '建议保留')?.movieId ?? group.items[0]?.movieId ?? 0
        }
        return next
      })
    }).catch((reason: Error) => { if (seq === loadSeqRef.current) setError(reason.message) })
  }, [rule])
  useEffect(() => {
    load()
    return () => { loadSeqRef.current += 1 }
  }, [load])
  const multiLoadSeqRef = useRef(0)
  const loadMultiFileDuplicates = useCallback((signal?: AbortSignal) => {
    const seq = ++multiLoadSeqRef.current
    setMultiData(undefined)
    setMultiError('')
    return bridge.multiFileDuplicates({
      bucket: multiBucket,
      edition: multiEdition,
      libraryId: multiLibraryId === 'all' ? undefined : multiLibraryId,
      keepStrategy: multiKeepStrategy,
      limit: 200,
    }, signal).then((result) => {
      if (signal?.aborted || seq !== multiLoadSeqRef.current) return result
      void prefetchMovieImageTickets(result.groups.map((group) => group.movieId))
      setMultiData(result)
      setMultiExpanded((current) => {
        const next = { ...current }
        for (const group of result.groups) next[group.movieId] ??= true
        return next
      })
      const initialDeletes: Record<number, number[]> = {}
      for (const group of result.groups) {
        const autoIds = group.files.filter((file) => file.autoSelectForDelete && !file.isReadOnlyLibrary).map((file) => file.mediaFileId)
        if (autoIds.length > 0 && autoIds.length < group.files.length) {
          initialDeletes[group.movieId] = autoIds
        }
      }
      setMultiDeleteIdsByMovie(initialDeletes)
      return result
    }).catch((reason: Error) => {
      if (!signal?.aborted && seq === multiLoadSeqRef.current) setMultiError(reason.message)
      return undefined
    })
  }, [multiBucket, multiEdition, multiKeepStrategy, multiLibraryId])

  useEffect(() => {
    bridge.serverInfo().then((info) => {
      setServerDeleteCaps({
        permanentDelete: Boolean(info.capabilities?.permanentDelete),
        recycleBin: Boolean(info.capabilities?.recycleBin),
      })
    }).catch(() => undefined)
  }, [])

  useEffect(() => {
    if (mode !== 'multiFile') return
    const controller = new AbortController()
    void loadMultiFileDuplicates(controller.signal)
    if (multiLibraries.length === 0) {
      bridge.libraries().then((items) => {
        if (!controller.signal.aborted) setMultiLibraries(items.filter((lib) => lib.enabled))
      }).catch(() => undefined)
    }
    return () => controller.abort()
  }, [loadMultiFileDuplicates, mode, multiLibraries.length])

  useEffect(() => {
    if (!multiTrackedTaskId) return
    let stopped = false
    const timer = window.setInterval(() => {
      void bridge.deleteTaskState(multiTrackedTaskId).then((state) => {
        if (stopped) return
        if (state && ['Completed', 'Failed', 'Cancelled', 'CompletedWithErrors'].includes(state.status)) {
          stopped = true
          window.clearInterval(timer)
          setMultiTrackedTaskId(undefined)
          setNotice(state.status === 'Completed' ? '多文件清理完成，正在刷新列表…' : `多文件清理结束（${state.status}）`)
          void loadMultiFileDuplicates()
          window.dispatchEvent(new CustomEvent(LMM_DELETION_CHANGED_EVENT, { detail: { taskId: multiTrackedTaskId } }))
        }
      }).catch(() => undefined)
    }, 1200)
    return () => {
      stopped = true
      window.clearInterval(timer)
    }
  }, [loadMultiFileDuplicates, multiTrackedTaskId])

  useEffect(() => {
    if (mode !== 'visual') return
    const controller = new AbortController()
    void loadVisualStatus(controller.signal)
    if (multiLibraries.length === 0) {
      bridge.libraries().then((items) => {
        if (!controller.signal.aborted) setMultiLibraries(items.filter((lib) => lib.enabled))
      }).catch(() => undefined)
    }
    return () => controller.abort()
  }, [loadVisualStatus, mode, multiLibraries.length])
  useEffect(() => {
    if (mode !== 'visual' || visualStatus?.state !== 'Running') return
    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      void loadVisualStatus(controller.signal)
    }, 1200)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [loadVisualStatus, mode, visualStatus?.processed, visualStatus?.state])
  useEffect(() => {
    const refresh = () => {
      load()
      if (mode === 'visual') void loadVisualStatus()
      if (mode === 'multiFile') void loadMultiFileDuplicates()
    }
    const onDataChanged = (event: Event) => {
      const path = (event as CustomEvent<{ path?: string }>).detail?.path ?? ''
      if (isUserStateOrPlaybackPath(path)) return
      refresh()
    }
    window.addEventListener(LMM_DELETION_CHANGED_EVENT, refresh)
    window.addEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    return () => {
      window.removeEventListener(LMM_DELETION_CHANGED_EVENT, refresh)
      window.removeEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    }
  }, [load, loadMultiFileDuplicates, loadVisualStatus, mode])

  const groupsByKey = useMemo(() => new Map((data?.groups ?? []).map((group) => [groupKey(group), group])), [data])
  const visibleGroups = useMemo(() => filterDuplicateGroups(data?.groups ?? [], search), [data, search])
  const visualGroupsByKey = useMemo(() => new Map((visualStatus?.groups ?? []).map((group) => [group.groupKey, group])), [visualStatus])
  const visibleVisualGroups = useMemo(() => filterVisualDuplicateGroups(visualStatus?.groups ?? [], search), [visualStatus, search])
  const visibleMultiGroups = useMemo(() => filterMultiFileGroups(multiData?.groups ?? [], search), [multiData, search])

  const multiCheckedPairs = useMemo(() => {
    const movieIds: number[] = []
    const mediaFileIds: number[] = []
    let bytes = 0
    for (const group of visibleMultiGroups) {
      const ids = multiDeleteIdsByMovie[group.movieId] ?? []
      const writableSet = new Set(group.files.filter((file) => !file.isReadOnlyLibrary).map((file) => file.mediaFileId))
      const validIds = ids.filter((id) => writableSet.has(id))
      if (validIds.length > 0 && validIds.length < group.files.length) {
        movieIds.push(group.movieId)
        for (const id of validIds) {
          mediaFileIds.push(id)
          const match = group.files.find((f) => f.mediaFileId === id)
          if (match) bytes += match.fileSize
        }
      }
    }
    return { movieIds, mediaFileIds, bytes }
  }, [multiDeleteIdsByMovie, visibleMultiGroups])

  const visibleSuspectPartMovieIds = useMemo(
    () => visibleMultiGroups.filter((g) => g.hasSuspectPart && g.files.some((f) => (f.partIndex ?? 0) > 0)).map((g) => g.movieId),
    [visibleMultiGroups],
  )

  const toggleMultiDeleteFile = (group: MultiFileDuplicateGroup, file: MultiFileDuplicateFile, checked: boolean) => {
    if (file.isReadOnlyLibrary) return
    setMultiDeleteIdsByMovie((current) => {
      const existing = current[group.movieId] ?? []
      if (!checked) {
        const nextIds = existing.filter((id) => id !== file.mediaFileId)
        if (nextIds.length === 0) {
          const copy = { ...current }
          delete copy[group.movieId]
          return copy
        }
        return { ...current, [group.movieId]: nextIds }
      }
      const nextIds = [...new Set([...existing, file.mediaFileId])]
      if (nextIds.length >= group.files.length) {
        setNotice('每部影片至少需保留 1 个视频文件，无法同时删除该片所有文件')
        return current
      }
      return { ...current, [group.movieId]: nextIds }
    })
  }

  const previewMultiDelete = (movieIds = multiCheckedPairs.movieIds, mediaFileIds = multiCheckedPairs.mediaFileIds) => {
    if (movieIds.length === 0 || mediaFileIds.length === 0) {
      setNotice('请先勾选需要清理的多余视频文件（每部影片至少保留 1 个）')
      return
    }
    const deleteMode = serverDeleteCaps.permanentDelete || !serverDeleteCaps.recycleBin ? 'permanent' : 'media'
    setMultiDeleteCommand({
      movieIds,
      mode: deleteMode,
      deleteDatabaseInfo: true,
      preserveMovies: true,
      mediaFileIds,
    })
  }

  const selectAndPreviewOldCensoredInCrossEdition = () => {
    const nextMap = { ...multiDeleteIdsByMovie }
    const targetMovieIds: number[] = []
    const targetFileIds: number[] = []
    for (const group of visibleMultiGroups) {
      if (group.bucket !== 'cross_edition') continue
      const hasUncensoredOrCracked = group.files.some((f) => f.editionKey === 'uncensored' || f.editionKey === 'cracked')
      if (!hasUncensoredOrCracked) continue
      const censoredWritable = group.files.filter((f) => f.editionKey === 'censored' && !f.isReadOnlyLibrary).map((f) => f.mediaFileId)
      if (censoredWritable.length === 0 || censoredWritable.length >= group.files.length) continue
      nextMap[group.movieId] = [...new Set([...(nextMap[group.movieId] ?? []), ...censoredWritable])].slice(0, group.files.length - 1)
      targetMovieIds.push(group.movieId)
      for (const id of censoredWritable) targetFileIds.push(id)
    }
    if (targetFileIds.length === 0) {
      setNotice('当前筛选下没有可自动选中的「跨版本共存 · 旧有码」可删文件')
      return
    }
    setMultiDeleteIdsByMovie(nextMap)
    previewMultiDelete(targetMovieIds, targetFileIds)
  }

  const verifyMultiMovies = (movieIds: number[], isBatch = false) => {
    const ids = Array.from(new Set(movieIds.filter((id) => id > 0))).slice(0, 30)
    if (ids.length === 0 || busy || multiVerifyBatchBusy) return
    if (isBatch) setMultiVerifyBatchBusy(true)
    setMultiVerifyBusyIds((current) => {
      const next = { ...current }
      for (const id of ids) next[id] = true
      return next
    })
    bridge.verifyMultiFileDuplicates(ids, 10)
      .then((res) => {
        if (!res.ffmpegAvailable) {
          setNotice('未检测到 FFmpeg，无法执行视觉画面复核。')
          return
        }
        setMultiVerifyByMovie((current) => {
          const next = { ...current }
          for (const item of res.items) next[item.movieId] = item
          return next
        })
        const dupCount = res.items.filter((i) => i.verdict === 'duplicate').length
        const partialCount = res.items.filter((i) => i.verdict === 'partial_overlap').length
        const distinctCount = res.items.filter((i) => i.verdict === 'distinct').length
        if (ids.length === 1 && res.items[0]) {
          setNotice(`视觉复核完成：${res.items[0].label}`)
        } else {
          setNotice(`批量视觉复核完成（共 ${res.verifiedMovies} 部）：确认重复 ${dupCount} 部、疑似片段 ${partialCount} 部、画面独立 ${distinctCount} 部`)
        }
      })
      .catch((reason: Error) => setNotice(reason.message))
      .finally(() => {
        if (isBatch) setMultiVerifyBatchBusy(false)
        setMultiVerifyBusyIds((current) => {
          const next = { ...current }
          for (const id of ids) delete next[id]
          return next
        })
      })
  }

  const confirmClearSuspectPartIndex = () => {
    if (visibleSuspectPartMovieIds.length === 0 || busy) return
    setBusy('multi-clear-parts')
    bridge.clearSuspectPartIndex(visibleSuspectPartMovieIds).then((res) => {
      setMultiClearPartsOpen(false)
      setNotice(res.message)
      void loadMultiFileDuplicates()
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }

  const buildPlan = (keys = selectedGroups) => keys.map((key) => {
    const group = groupsByKey.get(key)
    return group ? { groupKey: key, keepMovieId: keepByGroup[key] ?? 0, candidateMovieIds: group.items.map((item) => item.movieId) } : undefined
  }).filter(Boolean) as DuplicateDeleteGroupCommand[]

  const buildVisualPlan = (keys = visualSelectedGroups) => keys.map((key) => {
    const group = visualGroupsByKey.get(key)
    return group ? { groupKey: key, keepMovieId: visualKeepByGroup[key] ?? 0, candidateMovieIds: group.items.map((item) => item.movieId) } : undefined
  }).filter(Boolean) as DuplicateDeleteGroupCommand[]

  const previewDuplicateDelete = (keys = selectedGroups) => {
    const plan = buildPlan(keys)
    if (!plan.length) { setNotice('请选择至少一个重复组'); return }
    if (plan.some((item) => !item.keepMovieId)) { setNotice('每个重复组必须选择一个保留版本'); return }
    setBusy('duplicate-preview')
    bridge.previewDuplicateDelete(plan, 'permanent', true).then((preview) => {
      setDeleteSourceMode('rules')
      setDeletePlan(plan)
      setDeletePreview(preview)
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }

  const previewVisualDuplicateDelete = (keys = visualSelectedGroups) => {
    const plan = buildVisualPlan(keys)
    if (!plan.length) { setNotice('请选择至少一个视觉相似组'); return }
    if (plan.some((item) => !item.keepMovieId)) { setNotice('每个视觉相似组必须选择一个保留版本'); return }
    setBusy('visual-preview')
    bridge.previewDuplicateDelete(plan, 'permanent', true).then((preview) => {
      setDeleteSourceMode('visual')
      setDeletePlan(plan)
      setDeletePreview(preview)
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }

  const previewAllUnkept = () => {
    const keys = visibleGroups.map(groupKey)
    setSelectedGroups(keys)
    previewDuplicateDelete(keys)
  }

  const previewAllVisualUnkept = () => {
    const keys = visibleVisualGroups.map((group) => group.groupKey)
    setVisualSelectedGroups(keys)
    previewVisualDuplicateDelete(keys)
  }

  const startVisualScan = () => {
    if (busy) return
    setBusy('visual-start')
    setVisualError('')
    bridge.startVisualDuplicateScan({
      scope: visualScope,
      libraryId: visualLibraryId === 'all' ? undefined : visualLibraryId,
      maxDistance: visualMaxDistance,
      mode: visualMode,
      concurrency: visualConcurrency === 'auto' ? undefined : visualConcurrency,
    }).then((status) => {
      setVisualStatus(status)
      setVisualSelectedGroups([])
      syncVisualGroupDefaults(status)
      setNotice('已启动视觉查重扫描')
    }).catch((reason: Error) => {
      setVisualError(reason.message)
      setNotice(reason.message)
    }).finally(() => setBusy(''))
  }

  const cancelVisualScan = () => {
    if (busy) return
    setBusy('visual-cancel')
    bridge.cancelVisualDuplicateScan().then((status) => {
      setVisualStatus(status)
      setNotice('已发送取消视觉扫描请求')
    }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }

  const executeDuplicateDelete = () => {
    if (!deletePreview || busy) return
    setBusy('duplicate-execute')
    bridge.executeDuplicateDelete(deletePlan, 'permanent', true, deletePreview.confirmationToken, true, deletePreview.safeDelete.movieCount)
      .then((result) => {
        const deletedMovieIds = new Set(deletePlan.flatMap((plan) => plan.candidateMovieIds.filter((id) => id !== plan.keepMovieId)))
        setNotice(result.message)
        setDeletePreview(undefined)
        if (deleteSourceMode === 'visual') {
          setVisualSelectedGroups([])
          setVisualStatus((current) => current ? {
            ...current,
            groups: current.groups
              .map((group) => {
                const items = group.items.filter((item) => !deletedMovieIds.has(item.movieId))
                return { ...group, items, count: items.length }
              })
              .filter((group) => group.items.length >= 2),
          } : current)
        } else {
          setSelectedGroups([])
        }
        load()
      }).catch((reason: Error) => setNotice(reason.message)).finally(() => setBusy(''))
  }

  const stats = data && <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.5 }}>
    <StatCard label="重复组" value={data.totalGroups} icon={<ContentCopyRoundedIcon/>} tone={data.totalGroups ? 'warning.main' : 'success.main'}/>
    <StatCard label="涉及影片" value={data.totalMovies} icon={<ContentCopyRoundedIcon/>} tone={data.totalMovies ? 'warning.main' : 'success.main'}/>
    <StatCard label="编号" value={data.codeGroups} icon={<ContentCopyRoundedIcon/>}/>
    <StatCard label="文件" value={data.pathGroups} icon={<ContentCopyRoundedIcon/>}/>
    <StatCard label="Hash" value={data.hashGroups} icon={<ContentCopyRoundedIcon/>}/>
  </Box>
  const filters = <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', sm: 'center' }, flexWrap: 'wrap' }}>
    <TextField select size="small" label="重复规则" value={rule} onChange={event => setRule(event.target.value as DuplicateRule)} sx={{ width: { xs: '100%', sm: 190 } }}>
      <MenuItem value="all">全部真实规则</MenuItem>
      <MenuItem value="code">编号重复</MenuItem>
      <MenuItem value="path">文件重复</MenuItem>
      <MenuItem value="hash">Hash 重复</MenuItem>
    </TextField>
    {selectedGroups.length > 0 && <StatusBadge tone="info" label={`已纳入 ${selectedGroups.length} 组`}/>}
  </Stack>

  const duplicateBody = !data && !error ? <Typography color="text.secondary">正在读取重复影片…</Typography> : error ? <Alert severity="error">{error}</Alert> : data && (data.groups.length === 0 ? <EmptyState title="未发现重复影片" description="当前规则下没有重复编号、重复文件路径或重复 Hash。"/> :
    visibleGroups.length === 0 ? <EmptyState title="没有匹配的重复影片" description="当前搜索条件下没有匹配的番号、标题或路径。"/> :
    <Stack spacing={1.5}>{visibleGroups.map(group => {
      const key = groupKey(group)
      return <DuplicateGroupCard key={key} group={group} expanded={expanded[key] ?? true} keepId={keepByGroup[key] ?? 0} selectedForProcessing={selectedGroups.includes(key)}
        onProcessingChange={(checked) => setSelectedGroups((current) => checked ? uniqueStrings([...current, key]) : current.filter((item) => item !== key))}
        onKeepChange={(movieId) => setKeepByGroup((current) => ({ ...current, [key]: movieId }))}
        onExpandedChange={(open) => setExpanded((current) => ({ ...current, [key]: open }))}
        onOpen={(id) => navigate(`/movies/${id}`)}/>
    })}</Stack>)
  const duplicateActions = <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
    <Button size="small" variant="contained" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={!visibleGroups.length || Boolean(busy)} onClick={previewAllUnkept}>{search.trim() ? '删除当前筛选未保留' : '删除所有未保留影片'}</Button>
    <Button size="small" variant="outlined" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={selectedGroups.length === 0 || Boolean(busy)} onClick={() => previewDuplicateDelete()}>删除所选未保留</Button>
    <Button size="small" variant="outlined" disabled={Boolean(busy)} onClick={load}>重新扫描</Button>
  </Stack>

  const visualRunning = visualStatus?.state === 'Running'
  const visualTotal = visualStatus?.totalCandidates ?? 0
  const visualProcessed = visualStatus?.processed ?? 0
  const visualProgress = visualTotal > 0 ? Math.min(100, Math.round((visualProcessed / visualTotal) * 100)) : 0
  const visualMovieCount = useMemo(() => (visualStatus?.groups ?? []).reduce((sum, group) => sum + group.items.length, 0), [visualStatus])

  const visualStats = visualStatus && <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.5 }}>
    <StatCard label="视觉相似组" value={visualStatus.groups.length} icon={<CompareRoundedIcon/>} tone={visualStatus.groups.length ? 'warning.main' : 'success.main'}/>
    <StatCard label="涉及影片" value={visualMovieCount} icon={<CompareRoundedIcon/>} tone={visualMovieCount ? 'warning.main' : 'success.main'}/>
    <StatCard label="已分析 / 候选" value={`${visualProcessed} / ${visualTotal}`} icon={<CompareRoundedIcon/>}/>
    <StatCard label="缓存命中 / 新提取" value={`${visualStatus.cachedHits} / ${visualStatus.newlyExtracted}`} icon={<CompareRoundedIcon/>}/>
  </Box>

  const visualFilters = <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', sm: 'center' }, flexWrap: 'wrap' }}>
    <TextField select size="small" label="扫描范围" value={visualScope} onChange={event => setVisualScope(event.target.value as 'uncoded' | 'all')} sx={{ width: { xs: '100%', sm: 210 } }} disabled={visualRunning}>
      <MenuItem value="uncoded">仅无番号 / 未识别影片</MenuItem>
      <MenuItem value="all">全部本地可访问影片</MenuItem>
    </TextField>
    <TextField select size="small" label="匹配模式" value={visualMode} onChange={event => setVisualMode(event.target.value as 'cross' | 'fast' | 'deep')} sx={{ width: { xs: '100%', sm: 245 } }} disabled={visualRunning}>
      <MenuItem value="cross">跨时长 / 片段模式（推荐）</MenuItem>
      <MenuItem value="fast">极速同长模式（万片快筛）</MenuItem>
      <MenuItem value="deep">高精度深度模式（64 帧）</MenuItem>
    </TextField>
    <TextField select size="small" label="所属媒体库" value={visualLibraryId === 'all' ? 'all' : String(visualLibraryId)} onChange={event => setVisualLibraryId(event.target.value === 'all' ? 'all' : Number(event.target.value))} sx={{ width: { xs: '100%', sm: 180 } }} disabled={visualRunning}>
      <MenuItem value="all">全部媒体库</MenuItem>
      {multiLibraries.map((lib) => <MenuItem key={lib.id} value={String(lib.id)}>{lib.name}</MenuItem>)}
    </TextField>
    <TextField select size="small" label="视觉严格度" value={visualMaxDistance} onChange={event => setVisualMaxDistance(Number(event.target.value))} sx={{ width: { xs: '100%', sm: 225 } }} disabled={visualRunning}>
      <MenuItem value={6}>严格（汉明距 ≤ 6 / ≥90%）</MenuItem>
      <MenuItem value={10}>标准推荐（汉明距 ≤ 10 / ≥84%）</MenuItem>
      <MenuItem value={14}>宽松（汉明距 ≤ 14 / ≥78%）</MenuItem>
    </TextField>
    <TextField select size="small" label="并行线程" value={visualConcurrency === 'auto' ? 'auto' : String(visualConcurrency)} onChange={event => setVisualConcurrency(event.target.value === 'auto' ? 'auto' : Number(event.target.value))} sx={{ width: { xs: '100%', sm: 120 } }} disabled={visualRunning}>
      <MenuItem value="auto">自动</MenuItem>
      <MenuItem value="2">2 并发</MenuItem>
      <MenuItem value="4">4 并发</MenuItem>
      <MenuItem value="6">6 并发</MenuItem>
      <MenuItem value="8">8 并发</MenuItem>
    </TextField>
    {visualSelectedGroups.length > 0 && <StatusBadge tone="info" label={`已纳入 ${visualSelectedGroups.length} 组`}/>}
  </Stack>

  const visualActions = <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
    {visualRunning
      ? <Button size="small" variant="outlined" color="warning" startIcon={<StopRoundedIcon/>} disabled={Boolean(busy)} onClick={cancelVisualScan}>取消扫描</Button>
      : <Button size="small" variant="contained" startIcon={<PlayArrowRoundedIcon/>} disabled={Boolean(busy)} onClick={startVisualScan}>开始视觉扫描</Button>}
    <Button size="small" variant="contained" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={!visibleVisualGroups.length || Boolean(busy) || visualRunning} onClick={previewAllVisualUnkept}>{search.trim() ? '删除当前筛选未保留' : '删除所有未保留影片'}</Button>
    <Button size="small" variant="outlined" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={visualSelectedGroups.length === 0 || Boolean(busy) || visualRunning} onClick={() => previewVisualDuplicateDelete()}>删除所选未保留</Button>
  </Stack>

  const visualBody = <Stack spacing={1.5}>
    {visualStatus && !visualStatus.ffmpegAvailable && (
      <Alert severity="warning">当前运行环境未检测到 FFmpeg，无法抽取关键帧进行视觉指纹计算；请先安装 FFmpeg 或配置其路径。</Alert>
    )}
    {visualError && <Alert severity="error">{visualError}</Alert>}
    {visualStatus?.error && <Alert severity="error">视觉查重异常：{visualStatus.error}</Alert>}
    {visualRunning && (
      <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
        <Stack spacing={1}>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ justifyContent: 'space-between', alignItems: { sm: 'center' } }}>
            <Typography variant="body2" sx={{ fontWeight: 750 }}>
              {visualStatus?.phase === 'clustering'
                ? '正在通过 LSH 多段索引与时间偏移聚类比对视觉相似组…'
                : `正在提取关键帧视觉指纹：${visualProcessed} / ${visualTotal}（缓存命中 ${visualStatus.cachedHits}，新提取 ${visualStatus.newlyExtracted}${visualStatus.failedCount > 0 ? `，失败 ${visualStatus.failedCount}` : ''}）`}
            </Typography>
            <Stack direction="row" spacing={.75} sx={{ alignItems: 'center' }}>
              {Boolean(visualStatus?.itemsPerSecond && visualStatus.itemsPerSecond > 0) && (
                <Chip size="small" variant="outlined" label={`${visualStatus!.itemsPerSecond!.toFixed(1)} 部/秒`}/>
              )}
              {formatVisualEta(visualStatus?.estimatedRemainingSeconds) && (
                <Chip size="small" variant="outlined" label={formatVisualEta(visualStatus?.estimatedRemainingSeconds)!}/>
              )}
              <StatusBadge tone="info" label={`${visualProgress}%`}/>
            </Stack>
          </Stack>
          <LinearProgress variant={visualTotal > 0 ? 'determinate' : 'indeterminate'} value={visualProgress} sx={{ borderRadius: 999 }}/>
          <Typography variant="caption" color="text.secondary">
            每完成 25 部会自动保存二进制缓存进度，取消后下次重扫可秒级跳过已提取影片。
          </Typography>
        </Stack>
      </Paper>
    )}
    {!visualStatus && !visualError ? (
      <Typography color="text.secondary">正在读取视觉查重状态…</Typography>
    ) : visualStatus && visualStatus.state === 'Idle' && visualStatus.groups.length === 0 ? (
      <EmptyState
        title="尚未执行视觉指纹扫描"
        description="选择扫描范围与严格度后点击「开始视觉扫描」，系统会抽取多点关键帧 pHash/dHash 并缓存结果，同时对比分辨率与估算码率。"
      />
    ) : visualStatus && visualStatus.groups.length === 0 && !visualRunning ? (
      <EmptyState
        title="未发现视觉相似影片"
        description={`已检查 ${visualStatus.totalCandidates} 个候选影片（当前严格度：汉明距 ≤ ${visualStatus.maxDistance}）。`}
      />
    ) : visibleVisualGroups.length === 0 && !visualRunning ? (
      <EmptyState title="没有匹配的视觉相似组" description="当前搜索条件下没有匹配的番号、标题或路径。"/>
    ) : (
      <Stack spacing={1.5}>
        {visibleVisualGroups.map((group) => (
          <VisualDuplicateGroupCard
            key={group.groupKey}
            group={group}
            expanded={visualExpanded[group.groupKey] ?? true}
            keepId={visualKeepByGroup[group.groupKey] ?? 0}
            selectedForProcessing={visualSelectedGroups.includes(group.groupKey)}
            onProcessingChange={(checked) => setVisualSelectedGroups((current) => checked ? uniqueStrings([...current, group.groupKey]) : current.filter((item) => item !== group.groupKey))}
            onKeepChange={(movieId) => setVisualKeepByGroup((current) => ({ ...current, [group.groupKey]: movieId }))}
            onExpandedChange={(open) => setVisualExpanded((current) => ({ ...current, [group.groupKey]: open }))}
            onOpen={(id) => navigate(`/movies/${id}`)}
          />
        ))}
      </Stack>
    )}
  </Stack>

  const multiStats = multiData && <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.5 }}>
    <Box onClick={() => setMultiBucket('all')} sx={{ cursor: 'pointer' }}><StatCard label="多文件影片组" value={multiData.totalGroups} icon={<LayersRoundedIcon/>} tone={multiData.sameEditionGroups ? 'warning.main' : 'primary.main'}/></Box>
    <Box onClick={() => setMultiBucket('same_edition_dup')} sx={{ cursor: 'pointer' }}><StatCard label="同版本疑似重复" value={multiData.sameEditionGroups} icon={<ContentCopyRoundedIcon/>} tone={multiData.sameEditionGroups ? 'warning.main' : 'success.main'}/></Box>
    <Box onClick={() => setMultiBucket('cross_edition')} sx={{ cursor: 'pointer' }}><StatCard label="跨版本共存" value={multiData.crossEditionGroups} icon={<LayersRoundedIcon/>} tone="info.main"/></Box>
    <Box onClick={() => setMultiBucket('suspect_part')} sx={{ cursor: 'pointer' }}><StatCard label="疑似误判分段" value={multiData.suspectPartGroups} icon={<CleaningServicesRoundedIcon/>} tone={multiData.suspectPartGroups ? 'warning.main' : 'success.main'}/></Box>
    <Box onClick={() => setMultiBucket('normal_parts')} sx={{ cursor: 'pointer' }}><StatCard label="正常分集" value={multiData.normalPartGroups} icon={<CheckCircleRoundedIcon/>} tone="success.main"/></Box>
  </Box>

  const multiFilters = <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', sm: 'center' }, flexWrap: 'wrap' }}>
    <TextField select size="small" label="排查分组" value={multiBucket} onChange={e => setMultiBucket(e.target.value as MultiFileBucketFilter)} sx={{ width: { xs: '100%', sm: 215 } }}>
      <MenuItem value="all">全部异常与共存（排除正常分集）</MenuItem>
      <MenuItem value="same_edition_dup">同版本疑似重复</MenuItem>
      <MenuItem value="cross_edition">跨版本共存（无码/破解/有码）</MenuItem>
      <MenuItem value="suspect_part">疑似误判分段（含 part / PartIndex）</MenuItem>
      <MenuItem value="normal_parts">正常上下集 / 分集</MenuItem>
    </TextField>
    <TextField select size="small" label="版本筛选" value={multiEdition} onChange={e => setMultiEdition(e.target.value as MultiFileEditionFilter)} sx={{ width: { xs: '100%', sm: 165 } }}>
      <MenuItem value="all">全部版本</MenuItem>
      <MenuItem value="censored">含 有码</MenuItem>
      <MenuItem value="uncensored">含 无码</MenuItem>
      <MenuItem value="cracked">含 AI-破解</MenuItem>
      <MenuItem value="other">未标注版本</MenuItem>
    </TextField>
    <TextField select size="small" label="所属媒体库" value={multiLibraryId === 'all' ? 'all' : String(multiLibraryId)} onChange={e => setMultiLibraryId(e.target.value === 'all' ? 'all' : Number(e.target.value))} sx={{ width: { xs: '100%', sm: 185 } }}>
      <MenuItem value="all">全部在线媒体库</MenuItem>
      {multiLibraries.map((lib) => <MenuItem key={lib.id} value={String(lib.id)}>{lib.name}</MenuItem>)}
    </TextField>
    <TextField select size="small" label="同版本推荐保留" value={multiKeepStrategy} onChange={e => setMultiKeepStrategy(e.target.value as MultiFileKeepStrategy)} sx={{ width: { xs: '100%', sm: 210 } }}>
      <MenuItem value="quality">高分辨率 / 大体积优先（默认）</MenuItem>
      <MenuItem value="earliest">先入库 / 当前主文件优先</MenuItem>
    </TextField>
    {multiCheckedPairs.mediaFileIds.length > 0 && (
      <StatusBadge tone="warning" label={`已勾选待删 ${multiCheckedPairs.mediaFileIds.length} 个文件（${formatBytes(multiCheckedPairs.bytes, { decimals: 1 })}）`}/>
    )}
  </Stack>

  const multiActions = <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
    <Button size="small" variant="contained" color="error" startIcon={<DeleteOutlineRoundedIcon/>} disabled={multiCheckedPairs.mediaFileIds.length === 0 || Boolean(busy)} onClick={() => previewMultiDelete()}>
      清理所选多余文件 ({multiCheckedPairs.mediaFileIds.length})
    </Button>
    <Button size="small" variant="outlined" color="info" startIcon={<VisibilityRoundedIcon/>} disabled={visibleMultiGroups.length === 0 || Boolean(busy) || multiVerifyBatchBusy} onClick={() => verifyMultiMovies(visibleMultiGroups.map((g) => g.movieId), true)}>
      {multiVerifyBatchBusy ? '视觉复核中…' : `批量视觉复核 (${Math.min(visibleMultiGroups.length, 30)})`}
    </Button>
    <Button size="small" variant="outlined" color="warning" disabled={!visibleMultiGroups.some((g) => g.bucket === 'cross_edition') || Boolean(busy)} onClick={selectAndPreviewOldCensoredInCrossEdition}>
      一键选删旧有码
    </Button>
    <Button size="small" variant="outlined" startIcon={<CleaningServicesRoundedIcon/>} disabled={visibleSuspectPartMovieIds.length === 0 || Boolean(busy)} onClick={() => setMultiClearPartsOpen(true)}>
      清除误判分段标记 ({visibleSuspectPartMovieIds.length})
    </Button>
    <Button size="small" variant="outlined" disabled={Boolean(busy)} onClick={() => void loadMultiFileDuplicates()}>刷新排查</Button>
  </Stack>

  const multiBody = !multiData && !multiError
    ? <Typography color="text.secondary">正在扫描同片多文件记录…</Typography>
    : multiError
      ? <Alert severity="error">{multiError}</Alert>
      : multiData && (multiData.groups.length === 0
        ? <EmptyState title="当前筛选下无同片多文件记录" description="每部影片仅保留 1 个有效视频文件，或正常上下集已单独归入「正常上下集 / 分集」。"/>
        : visibleMultiGroups.length === 0
          ? <EmptyState title="没有匹配的多文件记录" description="当前搜索条件下没有匹配的番号、标题或文件路径。"/>
          : <Stack spacing={1.5}>
            <Alert severity="info">
              同片多文件指扫库时已合并在同一部影片下的多份视频。清理仅删除勾选的多余视频文件记录与文件，每部影片至少保留 1 个视频，影片评分、收藏、标签、封面与 NFO 完整保留；只读资料库禁止删除原文件。对难以按文件名/时长区分的条目，可点击「视觉复核」直接抽帧比对画面。
            </Alert>
            {visibleMultiGroups.map((group) => (
              <MultiFileDuplicateGroupCard
                key={group.movieId}
                group={group}
                expanded={multiExpanded[group.movieId] ?? true}
                checkedDeleteIds={multiDeleteIdsByMovie[group.movieId] ?? []}
                verifyResult={multiVerifyByMovie[group.movieId]}
                verifying={Boolean(multiVerifyBusyIds[group.movieId])}
                onVerify={() => verifyMultiMovies([group.movieId])}
                onToggleFile={(file, checked) => toggleMultiDeleteFile(group, file, checked)}
                onToggleExpand={(open) => setMultiExpanded((current) => ({ ...current, [group.movieId]: open }))}
                onOpen={() => navigate(`/movies/${group.movieId}`)}
              />
            ))}
          </Stack>)

  const modeTabs = (
    <Tabs value={mode} onChange={(_, next: DuplicateTabMode) => setMode(next)} sx={{ borderBottom: 1, borderColor: 'divider' }}>
      <Tab value="rules" label="规则查重（番号 / 路径 / Hash）"/>
      <Tab value="multiFile" label="同片多文件排查"/>
      <Tab value="visual" label="视觉查重（无番号 / 画质对比）"/>
    </Tabs>
  )

  return <>
    {embedded ? <SurfaceSection
      title="重复整理"
      description={mode === 'visual' ? '通过多点关键帧 pHash 指纹比对无番号重复片并对比分辨率与码率。' : mode === 'multiFile' ? '排查已合并到同一部影片下的双有码/双无码、跨版本共存与误判分段文件，支持按策略清理或保留。' : '按真实规则选择保留版本，确认后一次性删除其余候选。'}
      action={mode === 'rules' ? duplicateActions : mode === 'multiFile' ? multiActions : visualActions}
    >
      <Stack spacing={1.5}>
        {modeTabs}
        {mode === 'rules' ? <>{stats}{filters}{duplicateBody}</> : mode === 'multiFile' ? <>{multiStats}{multiFilters}{multiBody}</> : <>{visualStats}{visualFilters}{visualBody}</>}
      </Stack>
    </SurfaceSection> : <WorkspacePage
      title="重复影片"
      description={mode === 'visual' ? '通过多点关键帧 pHash 指纹比对无番号重复片并对比分辨率与码率。' : mode === 'multiFile' ? '排查同片名下合并的多个视频文件（同版本重复、有码+无码共存、误判分段），清理多余文件不删影片资料。' : '按真实规则选择每组保留版本，确认后一次性删除其余候选。'}
      stats={mode === 'rules' ? stats : mode === 'multiFile' ? multiStats : visualStats}
      filters={mode === 'rules' ? filters : mode === 'multiFile' ? multiFilters : visualFilters}
      activeFilterCount={mode === 'rules' ? (rule === 'all' ? 0 : 1) : mode === 'multiFile' ? ((multiBucket !== 'all' ? 1 : 0) + (multiEdition !== 'all' ? 1 : 0) + (multiLibraryId !== 'all' ? 1 : 0)) : 0}
      onClearFilters={() => {
        if (mode === 'rules') setRule('all')
        if (mode === 'multiFile') { setMultiBucket('all'); setMultiEdition('all'); setMultiLibraryId('all') }
      }}
      loading={mode === 'rules' ? (!data && !error) : mode === 'multiFile' ? (!multiData && !multiError) : (!visualStatus && !visualError)}
      error={mode === 'rules' ? error : mode === 'multiFile' ? multiError : visualError}
      primaryActions={mode === 'rules' ? [
        { key: 'delete-all-unkept', label: search.trim() ? '删除当前筛选未保留' : '删除所有未保留影片', icon: <DeleteOutlineRoundedIcon/>, variant: 'contained', color: 'error', disabled: !visibleGroups.length || Boolean(busy), onClick: previewAllUnkept },
        { key: 'preview-delete', label: '删除所选未保留', icon: <DeleteOutlineRoundedIcon/>, variant: 'outlined', color: 'error', disabled: selectedGroups.length === 0 || Boolean(busy), onClick: () => previewDuplicateDelete() },
        refreshAction(load, '重新扫描')
      ] : mode === 'multiFile' ? [
        { key: 'multi-delete-selected', label: `清理所选多余文件 (${multiCheckedPairs.mediaFileIds.length})`, icon: <DeleteOutlineRoundedIcon/>, variant: 'contained', color: 'error', disabled: multiCheckedPairs.mediaFileIds.length === 0 || Boolean(busy), onClick: () => previewMultiDelete() },
        { key: 'multi-verify-batch', label: multiVerifyBatchBusy ? '视觉复核中…' : `批量视觉复核 (${Math.min(visibleMultiGroups.length, 30)})`, icon: <VisibilityRoundedIcon/>, variant: 'outlined', color: 'info', disabled: visibleMultiGroups.length === 0 || Boolean(busy) || multiVerifyBatchBusy, onClick: () => verifyMultiMovies(visibleMultiGroups.map((g) => g.movieId), true) },
        { key: 'multi-select-old-censored', label: '一键选删旧有码', variant: 'outlined', color: 'warning', disabled: !visibleMultiGroups.some((g) => g.bucket === 'cross_edition') || Boolean(busy), onClick: selectAndPreviewOldCensoredInCrossEdition },
        { key: 'multi-clear-parts', label: `清除误判分段 (${visibleSuspectPartMovieIds.length})`, icon: <CleaningServicesRoundedIcon/>, variant: 'outlined', disabled: visibleSuspectPartMovieIds.length === 0 || Boolean(busy), onClick: () => setMultiClearPartsOpen(true) },
        refreshAction(() => void loadMultiFileDuplicates(), '刷新排查')
      ] : [
        visualRunning
          ? { key: 'visual-cancel', label: '取消扫描', icon: <StopRoundedIcon/>, variant: 'outlined', color: 'warning', disabled: Boolean(busy), onClick: cancelVisualScan }
          : { key: 'visual-start', label: '开始视觉扫描', icon: <PlayArrowRoundedIcon/>, variant: 'contained', disabled: Boolean(busy), onClick: startVisualScan },
        { key: 'visual-delete-all', label: search.trim() ? '删除当前筛选未保留' : '删除所有未保留影片', icon: <DeleteOutlineRoundedIcon/>, variant: 'contained', color: 'error', disabled: !visibleVisualGroups.length || Boolean(busy) || visualRunning, onClick: previewAllVisualUnkept },
        { key: 'visual-delete-selected', label: '删除所选未保留', icon: <DeleteOutlineRoundedIcon/>, variant: 'outlined', color: 'error', disabled: visualSelectedGroups.length === 0 || Boolean(busy) || visualRunning, onClick: () => previewVisualDuplicateDelete() },
      ]}
    >
      <Stack spacing={1.5}>
        {modeTabs}
        {mode === 'rules' ? duplicateBody : mode === 'multiFile' ? multiBody : visualBody}
      </Stack>
    </WorkspacePage>}
    <DuplicateDeleteDialog preview={deletePreview} busy={Boolean(busy)} onClose={() => setDeletePreview(undefined)} onExecute={executeDuplicateDelete}/>
    <SafeDeleteDialog
      command={multiDeleteCommand}
      onClose={() => setMultiDeleteCommand(undefined)}
      onLaunched={(result) => {
        setMultiDeleteCommand(undefined)
        setMultiTrackedTaskId(result.taskId)
        setNotice(`${result.message} 完成后将自动刷新多文件列表。`)
      }}
    />
    <Dialog open={multiClearPartsOpen} onClose={busy ? undefined : () => setMultiClearPartsOpen(false)} fullWidth maxWidth="sm">
      <DialogTitle>清除数据库中的误判分段标记？</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1}>
          <Typography>
            将为当前筛选结果中的 {visibleSuspectPartMovieIds.length} 部疑似误判分段影片清空数据库 <code>PartIndex</code> 分段标记。
          </Typography>
          <Alert severity="info">此操作仅更新数据库字段，绝不删除或重命名任何磁盘文件。随后可在详情页「重命名」自动去掉旧名上的 -part 后缀。</Alert>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={() => setMultiClearPartsOpen(false)} disabled={Boolean(busy)}>取消</Button>
        <Button variant="contained" onClick={confirmClearSuspectPartIndex} disabled={Boolean(busy) || visibleSuspectPartMovieIds.length === 0}>确认清除标记</Button>
      </DialogActions>
    </Dialog>
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </>
}

function DuplicateGroupCard({ group, expanded, keepId, selectedForProcessing, onProcessingChange, onKeepChange, onExpandedChange, onOpen }: {
  group: DuplicateGroup
  expanded: boolean
  keepId: number
  selectedForProcessing: boolean
  onProcessingChange: (checked: boolean) => void
  onKeepChange: (movieId: number) => void
  onExpandedChange: (open: boolean) => void
  onOpen: (id: number) => void
}) {
  const recommended = group.items.find((item) => item.recommendation === '建议保留')
  return <Card variant="outlined" sx={{ borderRadius: 2 }}>
    <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap', minWidth: 0 }}>
          <Checkbox checked={selectedForProcessing} onChange={(event) => onProcessingChange(event.target.checked)} slotProps={{ input: { 'aria-label': `纳入处理 ${group.key}` } }}/>
          <StatusBadge label={duplicateReasonLabel(group.rule)} tone={group.rule === 'hash' ? 'warning' : 'info'}/>
          <Typography sx={{ fontWeight: 900, overflowWrap: 'anywhere' }}>{group.key}</Typography>
          <StatusBadge label={`${group.count} 部`} tone="neutral"/>
          {keepId > 0 && <StatusBadge label={`保留 ID ${keepId}`} tone="success"/>}
        </Stack>
        <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
          <Button size="small" variant="outlined" onClick={() => onExpandedChange(!expanded)} startIcon={expanded ? <ExpandLessRoundedIcon/> : <ExpandMoreRoundedIcon/>}>{expanded ? '收起' : '展开'}</Button>
          <Button size="small" variant="outlined" onClick={() => onProcessingChange(true)}>纳入处理</Button>
          <Button size="small" color="inherit" variant="outlined" disabled={!selectedForProcessing} onClick={() => onProcessingChange(false)}>取消</Button>
        </Stack>
      </Stack>
      {recommended && <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', mt: .75 }}>
        <Chip size="small" icon={<CheckCircleRoundedIcon/>} color="info" label={`建议保留：${recommended.code || recommended.title || `ID ${recommended.movieId}`}`}/>
        {recommended.recommendationReasons.map((reason) => <Chip key={reason} size="small" variant="outlined" label={`✓ ${reason}`}/>)}
      </Stack>}
      <Collapse in={expanded} unmountOnExit>
        <Stack spacing={1} sx={{ mt: 1.25 }}>{group.items.map((item) => <DuplicateMovieRow key={item.movieId} item={item} rule={group.rule} keep={keepId === item.movieId}
          onKeep={() => onKeepChange(item.movieId)} onOpen={() => onOpen(item.movieId)}/>)}</Stack>
      </Collapse>
    </CardContent>
  </Card>
}

function editionChipColor(part: string): 'success' | 'secondary' | 'info' | 'default' {
  if (part === '无码') return 'success'
  if (part === 'AI-破解') return 'secondary'
  if (part === '字幕') return 'info'
  return 'default'
}

function DuplicateMovieRow({ item, rule, keep, onKeep, onOpen }: { item: DuplicateMovie; rule: DuplicateGroup['rule']; keep: boolean; onKeep: () => void; onOpen: () => void }) {
  useVisiblePathMappings()
  const editionParts = (item.edition || '').split('·').map((part) => part.trim()).filter(Boolean)
  const visiblePath = item.filePath ? formatVisiblePath(item.filePath) : '无文件路径'
  return <Paper variant="outlined" sx={{ p: 1, borderRadius: 2, bgcolor: keep ? 'action.selected' : 'background.paper' }}>
    <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'auto 76px minmax(0,1fr)', md: 'auto 88px minmax(210px,1.1fr) minmax(220px,1fr) minmax(260px,1.2fr) auto' }, gap: 1.25, alignItems: 'center' }}>
      <Radio checked={keep} onChange={onKeep} slotProps={{ input: { 'aria-label': `保留 ${item.code || item.title || item.movieId}` } }}/>
      <DuplicatePoster movieId={item.movieId} title={item.title || item.code}/>
      <Stack sx={{ minWidth: 0 }} spacing={.35}>
        <Typography sx={{ fontWeight: 900 }} noWrap>{item.title || '未命名影片'}</Typography>
        <Stack direction="row" spacing={.5} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Typography variant="body2" color="text.secondary" noWrap>{item.code || `ID ${item.movieId}`}</Typography>
          {editionParts.map((part) => <Chip key={part} size="small" variant="outlined" color={editionChipColor(part)} label={part}/>)}
        </Stack>
        <Typography variant="caption" color="text.secondary" noWrap>{item.fileName || pathBaseName(item.filePath) || '无文件名'}</Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ display: { xs: 'flex', md: 'none' }, flexWrap: 'wrap' }}>
          <Typography variant="caption" color="text.secondary">{formatBytes(item.fileSize, { decimals: 1 })}</Typography>
          <Typography variant="caption" color="text.secondary">{resolutionText(item.resolutionWidth, item.resolutionHeight)}</Typography>
          <Typography variant="caption" color="text.secondary">{ratingText(item)}</Typography>
          {item.favorite && <Typography variant="caption" color="warning.main">已收藏</Typography>}
          <Typography variant="caption" color="text.secondary" noWrap>{item.libraryName || item.sourceType || '未归属'}</Typography>
        </Stack>
      </Stack>
      <Stack sx={{ minWidth: 0, display: { xs: 'none', md: 'flex' } }}>
        <Typography variant="body2">大小：{formatBytes(item.fileSize, { decimals: 1 })}</Typography>
        <Typography variant="body2">分辨率：{resolutionText(item.resolutionWidth, item.resolutionHeight)}</Typography>
        <Typography variant="body2">评分：{ratingText(item)}</Typography>
        <Typography variant="body2">收藏：{item.favorite ? '是' : '否'}</Typography>
      </Stack>
      <Stack sx={{ minWidth: 0, display: { xs: 'none', md: 'flex' } }}>
        <Typography variant="body2" noWrap>媒体库：{item.libraryName || item.sourceType || '未归属'}</Typography>
        <Tooltip title={visiblePath}><Typography variant="body2" color="text.secondary" noWrap>路径：{visiblePath}</Typography></Tooltip>
        <Typography variant="body2" color="text.secondary">重复原因：{duplicateReasonLabel(rule)}</Typography>
      </Stack>
      <Button size="small" variant="outlined" startIcon={<OpenInNewRoundedIcon/>} onClick={onOpen} sx={{ gridColumn: { xs: '2 / 4', md: 'auto' }, justifySelf: { xs: 'start', md: 'end' } }}>详情</Button>
    </Box>
  </Paper>
}

function DuplicateDeleteDialog({ preview, busy, onClose, onExecute }: {
  preview?: DuplicateDeletePreview
  busy: boolean
  onClose: () => void
  onExecute: () => void
}) {
  const safe = preview?.safeDelete
  const canExecute = Boolean(preview?.canExecute && safe)
  const videoFiles = safe?.items.flatMap((item) => item.files.filter((file) => file.kind === 'Video')) ?? []
  const willDeleteVideoCount = videoFiles.filter((file) => file.willDelete).length
  const sharedVideoCount = videoFiles.filter((file) => !file.willDelete && file.status === 'Shared').length
  const dbOnlySharedMode = sharedVideoCount > 0 && willDeleteVideoCount === 0
  return <Dialog open={Boolean(preview)} onClose={busy ? undefined : onClose} maxWidth="md" fullWidth>
    <DialogTitle>{dbOnlySharedMode ? '确认合并并清理多余重复记录' : '确认删除重复影片'}</DialogTitle>
    <DialogContent dividers>
      {preview && safe && <Stack spacing={1.5}>
        <Alert severity={!preview.canExecute ? 'error' : dbOnlySharedMode ? 'info' : 'warning'}>
          {dbOnlySharedMode
            ? `同路径重复去重（${safe.movieCount} 条多余记录，${sharedVideoCount} 个共享视频路径）：不会删除物理视频文件，仅清理多余资料库记录，并将收藏、评分、标签和播放记录合并到每组保留影片。`
            : sharedVideoCount > 0
              ? `将永久删除 ${willDeleteVideoCount} 个独立视频文件并清理 ${safe.movieCount} 条未保留影片记录；其中 ${sharedVideoCount} 个与保留影片共享路径的视频不会删除物理视频文件，仅清理多余资料库记录。`
              : `将一次性删除 ${safe.movieCount} 部未保留影片及其视频文件。每组保留项不会删除，收藏、评分、标签和播放记录会按现有规则合并。此操作不可恢复。`}
        </Alert>
        {preview.blockers.map((blocker) => <Alert key={blocker} severity="error">{blocker}</Alert>)}
        <Typography variant="body2" color="text.secondary">
          {dbOnlySharedMode
            ? `已检查 ${preview.merges.length} 个重复组。磁盘原视频文件会完整保留；点击确认后在同一事务中合并用户数据并清理多余记录。`
            : `已检查 ${preview.merges.length} 个重复组。点击确认后会在任务中心一次性执行，不需要分批操作。`}
        </Typography>
      </Stack>}
    </DialogContent>
    <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}>
      <Button onClick={onClose} disabled={busy}>取消</Button>
      <Button color={dbOnlySharedMode ? 'primary' : 'error'} variant="contained" disabled={!canExecute || busy} onClick={onExecute}>
        {dbOnlySharedMode ? '确认合并并清理多余记录' : '确认删除全部未保留影片'}
      </Button>
    </DialogActions>
  </Dialog>
}

function DuplicatePoster({ movieId, title, hasCover = true }: { movieId: number; title: string; hasCover?: boolean }) {
  const [failed, setFailed] = useState(false)
  const src = movieThumbnailUrl(movieId)
  return <Box sx={{ width: 64, aspectRatio: '2 / 3', borderRadius: 1.25, overflow: 'hidden', bgcolor: 'action.hover', display: 'grid', placeItems: 'center' }}>
    {!hasCover || failed ? <Typography variant="caption" color="text.disabled">暂无海报</Typography> : <SmartImage src={src} alt={title} onError={() => setFailed(true)}/>}
  </Box>
}

function VisualDuplicateGroupCard({ group, expanded, keepId, selectedForProcessing, onProcessingChange, onKeepChange, onExpandedChange, onOpen }: {
  group: VisualDuplicateGroup
  expanded: boolean
  keepId: number
  selectedForProcessing: boolean
  onProcessingChange: (checked: boolean) => void
  onKeepChange: (movieId: number) => void
  onExpandedChange: (open: boolean) => void
  onOpen: (id: number) => void
}) {
  const recommended = group.items.find((item) => item.recommendation === '建议保留')
  const similarity = Math.max(0, Math.min(100, Math.round(group.similarityPercent)))
  return <Card variant="outlined" sx={{ borderRadius: 2 }}>
    <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap', minWidth: 0 }}>
          <Checkbox checked={selectedForProcessing} onChange={(event) => onProcessingChange(event.target.checked)} slotProps={{ input: { 'aria-label': `纳入视觉处理 ${group.groupKey}` } }}/>
          <StatusBadge label={`视觉相似 ${similarity}%`} tone={similarity >= 90 ? 'warning' : 'info'}/>
          <Chip size="small" variant="outlined" label={`汉明距 ${group.averageHammingDistance.toFixed(1)}`}/>
          {group.matchKind === 'partial_overlap' && <Chip size="small" color="warning" variant="outlined" label="片段包含 / 时长不同"/>}
          {group.matchKind === 'offset_match' && <Chip size="small" color="info" variant="outlined" label={`时间轴偏移 ${Math.round(group.estimatedOffsetSeconds ?? 0) >= 0 ? '+' : ''}${Math.round(group.estimatedOffsetSeconds ?? 0)}s`}/>}
          {Boolean(group.matchedFrames && group.matchedFrames > 0) && <Chip size="small" variant="outlined" label={`重合 ${group.matchedFrames} 帧`}/>}
          <StatusBadge label={`${group.count} 部`} tone="neutral"/>
          {keepId > 0 && <StatusBadge label={`保留 ID ${keepId}`} tone="success"/>}
        </Stack>
        <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
          <Button size="small" variant="outlined" onClick={() => onExpandedChange(!expanded)} startIcon={expanded ? <ExpandLessRoundedIcon/> : <ExpandMoreRoundedIcon/>}>{expanded ? '收起' : '展开'}</Button>
          <Button size="small" variant="outlined" onClick={() => onProcessingChange(true)}>纳入处理</Button>
          <Button size="small" color="inherit" variant="outlined" disabled={!selectedForProcessing} onClick={() => onProcessingChange(false)}>取消</Button>
        </Stack>
      </Stack>
      {recommended && <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', mt: .75 }}>
        <Chip size="small" icon={<CheckCircleRoundedIcon/>} color="info" label={`建议保留：${recommended.code || recommended.title || `ID ${recommended.movieId}`}`}/>
        {recommended.recommendationReasons.map((reason) => <Chip key={reason} size="small" variant="outlined" label={`✓ ${reason}`}/>)}
      </Stack>}
      <Collapse in={expanded} unmountOnExit>
        <Stack spacing={1} sx={{ mt: 1.25 }}>
          {group.items.map((item) => (
            <VisualDuplicateItemRow
              key={item.movieId}
              item={item}
              keep={keepId === item.movieId}
              onKeep={() => onKeepChange(item.movieId)}
              onOpen={() => onOpen(item.movieId)}
            />
          ))}
        </Stack>
      </Collapse>
    </CardContent>
  </Card>
}

function VisualDuplicateItemRow({ item, keep, onKeep, onOpen }: {
  item: VisualDuplicateItem
  keep: boolean
  onKeep: () => void
  onOpen: () => void
}) {
  useVisiblePathMappings()
  const editionParts = (item.edition || '').split('·').map((part) => part.trim()).filter(Boolean)
  const visiblePath = item.filePath ? formatVisiblePath(item.filePath) : '无文件路径'
  const recommended = item.recommendation === '建议保留'
  return <Paper variant="outlined" sx={{ p: 1, borderRadius: 2, bgcolor: keep ? 'action.selected' : 'background.paper' }}>
    <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'auto 76px minmax(0,1fr)', md: 'auto 88px minmax(210px,1.1fr) minmax(220px,1fr) minmax(260px,1.2fr) auto' }, gap: 1.25, alignItems: 'center' }}>
      <Radio checked={keep} onChange={onKeep} slotProps={{ input: { 'aria-label': `保留视觉版本 ${item.title || item.code || item.movieId}` } }}/>
      <DuplicatePoster movieId={item.movieId} title={item.title || item.code} hasCover={item.hasCover ?? true}/>
      <Stack sx={{ minWidth: 0 }} spacing={.35}>
        <Stack direction="row" spacing={.5} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Typography sx={{ fontWeight: 900 }} noWrap>{item.title || '未命名影片'}</Typography>
          {recommended && <Chip size="small" color="info" label="建议保留"/>}
        </Stack>
        <Stack direction="row" spacing={.5} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Typography variant="body2" color="text.secondary" noWrap>{item.code || `无番号 · ID ${item.movieId}`}</Typography>
          {editionParts.map((part) => <Chip key={part} size="small" variant="outlined" color={editionChipColor(part)} label={part}/>)}
        </Stack>
        <Typography variant="caption" color="text.secondary" noWrap>{item.fileName || pathBaseName(item.filePath) || '无文件名'}</Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ display: { xs: 'flex', md: 'none' }, flexWrap: 'wrap' }}>
          <Typography variant="caption" color="text.secondary">{resolutionText(item.resolutionWidth, item.resolutionHeight)}</Typography>
          <Typography variant="caption" color="text.secondary">{formatBitrate(item.estimatedBitrateKbps)}</Typography>
          <Typography variant="caption" color="text.secondary">{formatDurationText(item.durationSeconds)}</Typography>
          <Typography variant="caption" color="text.secondary">{formatBytes(item.fileSize, { decimals: 1 })}</Typography>
          {item.favorite && <Typography variant="caption" color="warning.main">已收藏</Typography>}
        </Stack>
      </Stack>
      <Stack sx={{ minWidth: 0, display: { xs: 'none', md: 'flex' } }}>
        <Typography variant="body2">分辨率：{resolutionText(item.resolutionWidth, item.resolutionHeight)}</Typography>
        <Typography variant="body2">估算码率：{formatBitrate(item.estimatedBitrateKbps)}</Typography>
        <Typography variant="body2">时长：{formatDurationText(item.durationSeconds)}</Typography>
        <Typography variant="body2">大小：{formatBytes(item.fileSize, { decimals: 1 })}</Typography>
      </Stack>
      <Stack sx={{ minWidth: 0, display: { xs: 'none', md: 'flex' } }}>
        <Typography variant="body2" noWrap>媒体库：{item.libraryName || item.sourceType || '未归属'}</Typography>
        <Tooltip title={visiblePath}><Typography variant="body2" color="text.secondary" noWrap>路径：{visiblePath}</Typography></Tooltip>
        <Typography variant="body2" color="text.secondary">评分：{item.rating > 0 ? `${item.rating.toFixed(1)} / 5` : '未评分'}{item.favorite ? ' · 已收藏' : ''}</Typography>
      </Stack>
      <Button size="small" variant="outlined" startIcon={<OpenInNewRoundedIcon/>} onClick={onOpen} sx={{ gridColumn: { xs: '2 / 4', md: 'auto' }, justifySelf: { xs: 'start', md: 'end' } }}>详情</Button>
    </Box>
  </Paper>
}

function duplicateReasonLabel(rule: DuplicateGroup['rule']) {
  if (rule === 'code') return '编号重复'
  if (rule === 'path') return '文件重复'
  if (rule === 'hash') return 'Hash 重复'
  return '数据库重复'
}
function groupKey(group: DuplicateGroup) { return `${group.rule}:${group.key}` }
function filterDuplicateGroups(groups: DuplicateGroup[], search: string) {
  const query = search.trim().toLowerCase()
  if (!query) return groups
  return groups.map((group) => ({
    ...group,
    items: group.items.filter((item) => `${group.key} ${item.code} ${item.title} ${item.fileName} ${item.filePath}`.toLowerCase().includes(query))
  })).filter((group) => group.key.toLowerCase().includes(query) || group.items.length > 0)
}
function filterVisualDuplicateGroups(groups: VisualDuplicateGroup[], search: string) {
  const query = search.trim().toLowerCase()
  if (!query) return groups
  return groups.map((group) => ({
    ...group,
    items: group.items.filter((item) => `${group.groupKey} ${item.code} ${item.title} ${item.fileName} ${item.filePath}`.toLowerCase().includes(query))
  })).filter((group) => group.groupKey.toLowerCase().includes(query) || group.items.length > 0)
}
function filterMultiFileGroups(groups: MultiFileDuplicateGroup[], search: string) {
  const query = search.trim().toLowerCase()
  if (!query) return groups
  return groups.filter((group) => {
    if (`${group.code} ${group.title} ${group.bucketLabel}`.toLowerCase().includes(query)) return true
    return group.files.some((file) => `${file.fileName} ${file.filePath} ${file.edition} ${file.libraryName}`.toLowerCase().includes(query))
  })
}

function formatVisualEta(seconds?: number | null): string | null {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds <= 0) return null
  const rounded = Math.round(seconds)
  if (rounded < 60) return `预计剩余 ${rounded}s`
  const mins = Math.floor(rounded / 60)
  const secs = rounded % 60
  if (mins < 60) return `预计剩余 ${mins} 分 ${secs.toString().padStart(2, '0')} 秒`
  const hours = Math.floor(mins / 60)
  return `预计剩余 ${hours} 小时 ${mins % 60} 分`
}

function MultiFileDuplicateGroupCard({ group, expanded, checkedDeleteIds, verifyResult, verifying, onVerify, onToggleFile, onToggleExpand, onOpen }: {
  group: MultiFileDuplicateGroup
  expanded: boolean
  checkedDeleteIds: number[]
  verifyResult?: MultiFileVisualVerifyMovie
  verifying?: boolean
  onVerify: () => void
  onToggleFile: (file: MultiFileDuplicateFile, checked: boolean) => void
  onToggleExpand: (open: boolean) => void
  onOpen: () => void
}) {
  useVisiblePathMappings()
  const checkedSet = new Set(checkedDeleteIds)
  const bucketTone = group.bucket === 'same_edition_dup' ? 'warning' : group.bucket === 'cross_edition' ? 'info' : 'success'
  const subTypeText = group.sameEditionSubType === 'censored' ? '双有码 / 同有码'
    : group.sameEditionSubType === 'uncensored' ? '双无码 / 同无码'
    : group.sameEditionSubType === 'cracked' ? '双 AI-破解'
    : undefined
  const recommended = group.files.find((f) => f.recommendedKeep)
  const verifyColor = verifyResult?.verdict === 'duplicate' ? 'error'
    : verifyResult?.verdict === 'partial_overlap' ? 'warning'
    : verifyResult?.verdict === 'distinct' ? 'success'
    : 'default'
  return <Card variant="outlined" sx={{ borderRadius: 2 }}>
    <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.25} useFlexGap sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap', minWidth: 0 }}>
          <DuplicatePoster movieId={group.movieId} title={group.title || group.code}/>
          <Stack sx={{ minWidth: 0 }} spacing={.35}>
            <Stack direction="row" spacing={.75} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
              <StatusBadge label={group.bucketLabel} tone={bucketTone}/>
              {subTypeText && <Chip size="small" variant="outlined" color="warning" label={subTypeText}/>}
              {group.hasSuspectPart && <Chip size="small" variant="outlined" color="warning" label="疑似误判分段"/>}
              {verifyResult && <Chip size="small" color={verifyColor} label={verifyResult.label}/>}
              <Typography sx={{ fontWeight: 900, overflowWrap: 'anywhere' }}>{group.code || `ID ${group.movieId}`}</Typography>
              <StatusBadge label={`${group.files.length} 个文件`} tone="neutral"/>
              {checkedDeleteIds.length > 0 && <StatusBadge label={`待删 ${checkedDeleteIds.length} 个`} tone="error"/>}
            </Stack>
            <Typography variant="body2" color="text.secondary" noWrap>{group.title || '未命名影片'}</Typography>
          </Stack>
        </Stack>
        <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
          <Button size="small" variant="outlined" color="info" startIcon={<VisibilityRoundedIcon/>} disabled={verifying} onClick={onVerify}>{verifying ? '复核中…' : '视觉复核'}</Button>
          <Button size="small" variant="outlined" onClick={() => onToggleExpand(!expanded)} startIcon={expanded ? <ExpandLessRoundedIcon/> : <ExpandMoreRoundedIcon/>}>{expanded ? '收起' : '展开'}</Button>
          <Button size="small" variant="outlined" startIcon={<OpenInNewRoundedIcon/>} onClick={onOpen}>详情</Button>
        </Stack>
      </Stack>
      {recommended && <Stack direction="row" spacing={.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', mt: .75 }}>
        <Chip size="small" icon={<CheckCircleRoundedIcon/>} color="info" label={`建议保留：${recommended.fileName}`}/>
        {recommended.keepReasons.map((reason) => <Chip key={reason} size="small" variant="outlined" label={`✓ ${reason}`}/>)}
      </Stack>}
      {verifyResult && (
        <Alert severity={verifyResult.verdict === 'duplicate' ? 'error' : verifyResult.verdict === 'partial_overlap' ? 'warning' : verifyResult.verdict === 'distinct' ? 'success' : 'info'} sx={{ mt: .75, py: .25 }}>
          {verifyResult.summary}
        </Alert>
      )}
      {group.hasSuspectPart && group.suspectPartReason && (
        <Alert severity="warning" sx={{ mt: .75, py: .25 }}>{group.suspectPartReason}</Alert>
      )}
      <Collapse in={expanded} unmountOnExit>
        <Stack spacing={.85} sx={{ mt: 1.25 }}>
          {group.files.map((file) => {
            const markedDelete = checkedSet.has(file.mediaFileId)
            const editionParts = (file.edition || '').split('·').map((part) => part.trim()).filter(Boolean)
            const visiblePath = file.filePath ? formatVisiblePath(file.filePath) : '无文件路径'
            const createdLabel = file.createdAt ? new Date(file.createdAt).toLocaleString() : '未知时间'
            const disableCheck = file.isReadOnlyLibrary || (!markedDelete && checkedDeleteIds.length + 1 >= group.files.length)
            return (
              <Paper key={file.mediaFileId} variant="outlined" sx={{ p: 1, borderRadius: 2, borderColor: markedDelete ? 'error.main' : file.recommendedKeep ? 'info.main' : 'divider', bgcolor: markedDelete ? 'action.hover' : 'background.paper' }}>
                <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'auto minmax(0,1fr)', md: 'auto minmax(240px,1.25fr) minmax(200px,1fr) minmax(240px,1.3fr)' }, gap: 1, alignItems: 'center' }}>
                  <Tooltip title={file.isReadOnlyLibrary ? '只读资料库禁止删除原文件' : markedDelete ? '已纳入删除队列（点击取消）' : disableCheck ? '每部影片至少需保留 1 个视频文件' : '勾选纳入删除'}>
                    <span>
                      <Checkbox
                        color="error"
                        checked={markedDelete}
                        disabled={disableCheck}
                        onChange={(_, checked) => onToggleFile(file, checked)}
                        slotProps={{ input: { 'aria-label': `删除多文件 ${file.fileName}` } }}
                      />
                    </span>
                  </Tooltip>
                  <Stack sx={{ minWidth: 0 }} spacing={.35}>
                    <Stack direction="row" spacing={.5} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                      {file.isPrimary && <Chip size="small" color="primary" label="主文件"/>}
                      {file.recommendedKeep && <Chip size="small" color="info" variant="outlined" label="建议保留"/>}
                      {editionParts.map((part) => <Chip key={part} size="small" variant="outlined" color={editionChipColor(part)} label={part}/>)}
                      {file.partIndex && file.partIndex > 0 && <Chip size="small" variant="outlined" color={file.hasSuspectPart ? 'warning' : 'default'} label={`分段 #${file.partIndex}`}/>}
                      {file.isReadOnlyLibrary && <Chip size="small" variant="outlined" label="只读库"/>}
                    </Stack>
                    <Typography variant="body2" sx={{ fontWeight: 800, overflowWrap: 'anywhere' }}>{file.fileName || pathBaseName(file.filePath)}</Typography>
                  </Stack>
                  <Stack sx={{ minWidth: 0 }}>
                    <Typography variant="body2">大小：{formatBytes(file.fileSize, { decimals: 1 })} · 时长：{formatDurationText(file.durationSeconds)}</Typography>
                    <Typography variant="caption" color="text.secondary">分辨率：{resolutionText(file.resolutionWidth, file.resolutionHeight)} · 入库：{createdLabel}</Typography>
                  </Stack>
                  <Stack sx={{ minWidth: 0 }}>
                    <Typography variant="body2" noWrap>媒体库：{file.libraryName || '未归属'}</Typography>
                    <Tooltip title={visiblePath}><Typography variant="caption" color="text.secondary" noWrap>路径：{visiblePath}</Typography></Tooltip>
                  </Stack>
                </Box>
              </Paper>
            )
          })}
        </Stack>
      </Collapse>
    </CardContent>
  </Card>
}

function uniqueStrings(values: string[]) { return [...new Set(values)] }
function resolutionText(width: number, height: number) { return width > 0 && height > 0 ? `${width}x${height}` : '未知' }
function ratingText(item: DuplicateMovie) { return item.userRatingSet ? `${item.userRating.toFixed(1)} / 5` : '未评分' }
function formatBitrate(kbps: number) {
  if (!kbps || kbps <= 0) return '未知'
  return kbps >= 1000 ? `${(kbps / 1000).toFixed(2)} Mbps` : `${Math.round(kbps)} kbps`
}
function formatDurationText(seconds: number) {
  if (!seconds || !Number.isFinite(seconds) || seconds <= 0) return '未知'
  const total = Math.round(seconds)
  const hrs = Math.floor(total / 3600)
  const mins = Math.floor((total % 3600) / 60)
  const secs = total % 60
  if (hrs > 0) return `${hrs}:${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`
  return `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`
}
