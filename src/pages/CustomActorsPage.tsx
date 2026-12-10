import AddRoundedIcon from '@mui/icons-material/AddRounded'
import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import DeleteOutlineRoundedIcon from '@mui/icons-material/DeleteOutlineRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import LinkRoundedIcon from '@mui/icons-material/LinkRounded'
import StarBorderRoundedIcon from '@mui/icons-material/StarBorderRounded'
import StarRoundedIcon from '@mui/icons-material/StarRounded'
import {
  Alert,
  Box,
  Button,
  Card,
  CardActionArea,
  Checkbox,
  CircularProgress,
  Collapse,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControlLabel,
  IconButton,
  MenuItem,
  Paper,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { forwardRef, useCallback, useEffect, useImperativeHandle, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { ResourceAvatar } from '@/components/ResourceAvatar'
import { UnifiedSearchField } from '@/components/UnifiedSearchField'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import { actorAvatarUrl, prefetchActorImageTickets } from '@/services/imageResources'
import { showToast } from '@/services/toast'
import { getMainScrollTop, scrollMainTo } from '@/utils/mainScroll'
import type { ActorRecommendation, AiActorRecommendationDecision, CustomActorOption } from '@/types/media'
import type { AiProviderStatus } from '@/types/settings'

const CUSTOM_ACTORS_BROWSE_KEY = 'lmm:custom-actors-browse-state'
type CustomActorsBrowseState = { input?: string; query?: string; sort?: 'count' | 'name'; scrollY?: number; restoreScroll?: boolean }
const readCustomActorsBrowseState = (): CustomActorsBrowseState => {
  try { return JSON.parse(window.sessionStorage.getItem(CUSTOM_ACTORS_BROWSE_KEY) ?? '{}') as CustomActorsBrowseState }
  catch { return {} }
}

const readable = (value: string) => value && !value.includes('\uFFFD') ? value : '名称待修复'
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
const recKey = (item: ActorRecommendation) => item.existingActorId ? `existing:${item.existingActorId}` : `cand:${item.name}`

export interface CustomActorsBoardHandle {
  openCreate: () => void
  openRecommendations: () => void
  linkAll: () => void
  openMerge: () => void
  toggleMergeMode: () => void
  refresh: () => void
}

export interface CustomActorsBoardState {
  linkingAll: boolean
  actorsCount: number
  mergeMode: boolean
  selectedCount: number
  loading: boolean
  error: string
}

export type ActorCardStyle = 'below' | 'overlay'

export interface CustomActorsBoardProps {
  query: string
  sort: 'count' | 'name'
  cardStyle?: ActorCardStyle
  onTotalChange?: (count: number) => void
  onStateChange?: (state: CustomActorsBoardState) => void
  autoOpenRecommendations?: boolean
  onAutoOpenHandled?: () => void
  onBeforeOpenActor?: () => void
}

export const CustomActorsBoard = forwardRef<CustomActorsBoardHandle, CustomActorsBoardProps>(function CustomActorsBoard(
  { query, sort, cardStyle = 'below', onTotalChange, onStateChange, autoOpenRecommendations, onAutoOpenHandled, onBeforeOpenActor },
  ref,
) {
  const navigate = useNavigate()
  const [actors, setActors] = useState<CustomActorOption[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const setNotice = useCallback((msg: string) => { if (msg) showToast({ message: msg, severity: 'success' }) }, [])

  // Multi-select for manual merge (opt-in via mergeMode so default view stays clean)
  const [mergeMode, setMergeMode] = useState(false)
  const [batchActorIds, setBatchActorIds] = useState<number[]>([])
  const [linkingAll, setLinkingAll] = useState(false)

  // Create / edit custom actor dialog state
  const [editActor, setEditActor] = useState<CustomActorOption | null>(null)
  const [creating, setCreating] = useState(false)
  const [actorName, setActorName] = useState('')
  const [actorAlias, setActorAlias] = useState('')
  const [actorGender, setActorGender] = useState('')
  const [actorDescription, setActorDescription] = useState('')
  const [autoLinkOnSave, setAutoLinkOnSave] = useState(true)
  const [savingEditor, setSavingEditor] = useState(false)

  // Manual merge dialog state
  const [mergeOpen, setMergeOpen] = useState(false)
  const [mergeTargetName, setMergeTargetName] = useState('')
  const [mergeBusy, setMergeBusy] = useState(false)
  const [aiStatus, setAiStatus] = useState<AiProviderStatus>()

  // Safe delete dialog state
  const [deletePreview, setDeletePreview] = useState<{ actor: CustomActorOption; token: string; count: number } | null>(null)
  const [deleteUnlinkChecked, setDeleteUnlinkChecked] = useState(false)
  const [deleteFeedback, setDeleteFeedback] = useState<{ title: string; message: string } | null>(null)
  const [deletePending, setDeletePending] = useState(false)

  // In-DB Recommendations dialog state
  const [recOpen, setRecOpen] = useState(false)
  const [recLoading, setRecLoading] = useState(false)
  const [recommendations, setRecommendations] = useState<ActorRecommendation[]>([])
  const [recSearch, setRecSearch] = useState('')
  const [recSourceFilter, setRecSourceFilter] = useState<'all' | 'existing_match' | 'folder' | 'title_bracket' | 'western_pattern'>('all')
  const [recSelected, setRecSelected] = useState<Set<string>>(new Set())
  const [recNameByKey, setRecNameByKey] = useState<Record<string, string>>({})
  const [recAliasByKey, setRecAliasByKey] = useState<Record<string, string>>({})
  const [recLinkMovies, setRecLinkMovies] = useState(true)
  const [recBusy, setRecBusy] = useState(false)
  const [recAiBusy, setRecAiBusy] = useState(false)
  const [recAiProgress, setRecAiProgress] = useState<{ done: number; total: number } | null>(null)
  const [recAiError, setRecAiError] = useState('')
  const [recAiDecisions, setRecAiDecisions] = useState<Record<string, AiActorRecommendationDecision>>({})
  const [recAiMeta, setRecAiMeta] = useState<{ model: string; keptCount: number; excludedCount: number; elapsedMs: number } | null>(null)
  const [recAiShowExcluded, setRecAiShowExcluded] = useState(false)
  const recAiAbortRef = useRef<AbortController | null>(null)

  const loadSeqRef = useRef(0)
  const load = useCallback((showLoading = true) => {
    const seq = ++loadSeqRef.current
    if (showLoading) setLoading(true)
    setError('')
    bridge.actorGroups()
      .then((groups) => {
        if (seq !== loadSeqRef.current) return
        const byId = new Map<number, CustomActorOption>()
        for (const group of groups) {
          for (const actor of group.actors) {
            if (!byId.has(actor.id)) byId.set(actor.id, actor)
          }
        }
        const list = Array.from(byId.values())
        setActors(list)
        const ids = list.map(a => a.id)
        if (ids.length) void prefetchActorImageTickets(ids)
      })
      .catch((reason: Error) => { if (seq === loadSeqRef.current) setError(reason.message) })
      .finally(() => { if (seq === loadSeqRef.current) setLoading(false) })
  }, [])

  useEffect(() => {
    load(true)
    return () => {
      loadSeqRef.current += 1
      recAiAbortRef.current?.abort()
    }
  }, [load])

  const filteredActors = useMemo(() => {
    const q = query.trim().toLocaleLowerCase()
    const list = actors.filter((a) => {
      if (!q) return true
      const alias = cleanAliasesForDisplay(a.name, a.alias)
      return a.name.toLocaleLowerCase().includes(q) || alias.toLocaleLowerCase().includes(q)
    })
    return list.sort((a, b) => sort === 'name'
      ? a.name.localeCompare(b.name, 'zh-Hans-CN') || b.movieCount - a.movieCount
      : b.movieCount - a.movieCount || a.name.localeCompare(b.name, 'zh-Hans-CN'))
  }, [actors, query, sort])

  useEffect(() => {
    onTotalChange?.(filteredActors.length)
  }, [filteredActors.length, onTotalChange])

  useEffect(() => {
    onStateChange?.({
      linkingAll,
      actorsCount: actors.length,
      mergeMode,
      selectedCount: batchActorIds.length,
      loading,
      error,
    })
  }, [actors.length, batchActorIds.length, error, linkingAll, loading, mergeMode, onStateChange])

  const openActorDetail = (actorId: number) => {
    onBeforeOpenActor?.()
    navigate(`/actors/${actorId}`)
  }

  const toggleFavorite = (actor: CustomActorOption) => {
    const nextFavorite = !actor.isFavorite
    const prevActors = actors
    setActors(current => current.map(item => item.id === actor.id ? { ...item, isFavorite: nextFavorite } : item))
    bridge.setEntityFavorite('actor', actor.id, nextFavorite)
      .then((res) => {
        setActors(current => current.map(item => item.id === actor.id ? { ...item, isFavorite: res.favorite } : item))
        showToast({ message: nextFavorite ? `已收藏演员「${actor.name}」` : `已取消收藏演员「${actor.name}」`, severity: 'success' })
      })
      .catch((reason: Error) => {
        setActors(prevActors)
        showToast({ message: reason.message, severity: 'error' })
      })
  }

  const openCreate = () => {
    setCreating(true)
    setEditActor({ id: 0, name: '', movieCount: 0, categoryId: 0 })
    setActorName('')
    setActorAlias('')
    setActorGender('')
    setActorDescription('')
    setAutoLinkOnSave(true)
  }

  const openEdit = (actor: CustomActorOption) => {
    setCreating(false)
    setEditActor(actor)
    setActorName(readable(actor.name))
    setActorAlias(cleanAliasesForDisplay(actor.name, actor.alias))
    setActorGender('')
    setActorDescription('')
    setAutoLinkOnSave(false)
    bridge.actor(actor.id)
      .then((detail) => {
        setActorName(detail.name)
        setActorAlias(cleanAliasesForDisplay(detail.name, detail.alias))
        setActorGender(detail.gender === undefined || detail.gender === null ? '' : String(detail.gender))
        setActorDescription(detail.description ?? '')
      })
      .catch((reason: Error) => setError(reason.message))
  }

  const closeEditor = () => {
    if (savingEditor) return
    setEditActor(null)
    setCreating(false)
  }

  const saveEditor = async () => {
    const trimmedName = actorName.trim()
    if (!trimmedName || savingEditor) return
    setSavingEditor(true)
    try {
      const cleanedAlias = cleanAliasesForDisplay(trimmedName, actorAlias)
      if (creating) {
        const res = await bridge.createActor({
          name: trimmedName,
          alias: cleanedAlias || undefined,
          gender: actorGender === '' ? undefined : Number(actorGender),
          description: actorDescription.trim() || undefined,
          autoLinkMatchedMovies: autoLinkOnSave,
        })
        setNotice(res.message)
      } else if (editActor) {
        const res = await bridge.updateActor(editActor.id, {
          name: trimmedName,
          alias: cleanedAlias,
          gender: actorGender === '' ? undefined : Number(actorGender),
          description: actorDescription.trim(),
        })
        if (autoLinkOnSave) {
          const linkRes = await bridge.linkActorMatchedMovies(editActor.id)
          setNotice(`${res.message} ${linkRes.message}`)
        } else {
          setNotice(res.message)
        }
      }
      setEditActor(null)
      setCreating(false)
      load(false)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '保存失败。')
    } finally {
      setSavingEditor(false)
    }
  }

  const linkAllActorsMatched = async () => {
    if (linkingAll) return
    setLinkingAll(true)
    try {
      const result = await bridge.linkAllCustomActorsMatchedMovies()
      setNotice(result.message)
      if (result.linkedRelations > 0) load(false)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '批量关联失败。')
    } finally {
      setLinkingAll(false)
    }
  }

  const requestDeleteActor = (actor: CustomActorOption) => {
    setDeleteFeedback(null)
    setDeleteUnlinkChecked(false)
    bridge.previewDeleteActor(actor.id)
      .then((preview) => setDeletePreview({ actor, token: preview.confirmationToken, count: preview.affectedMovies }))
      .catch((reason: Error) => setDeleteFeedback({ title: '无法删除演员', message: reason.message }))
  }

  const confirmDeleteActor = () => {
    if (!deletePreview || deletePending) return
    const unlinkMovies = deletePreview.count > 0 && deleteUnlinkChecked
    if (deletePreview.count > 0 && !unlinkMovies) return
    setDeletePending(true)
    const target = deletePreview
    bridge.deleteActor(target.actor.id, target.token, unlinkMovies)
      .then((result) => {
        setNotice(result.message)
        setDeletePreview(null)
        setDeleteUnlinkChecked(false)
        setBatchActorIds(ids => ids.filter(id => id !== target.actor.id))
        setActors(prev => prev.filter(a => a.id !== target.actor.id))
      })
      .catch((reason: Error) => {
        setDeletePreview(null)
        setDeleteFeedback({ title: '无法删除演员', message: reason.message })
      })
      .finally(() => setDeletePending(false))
  }

  const openMerge = () => {
    const selectedActors = actors.filter(a => batchActorIds.includes(a.id))
    const sorted = [...selectedActors].sort((a, b) => b.movieCount - a.movieCount || a.name.length - b.name.length)
    setMergeTargetName(sorted[0]?.name ?? '')
    setMergeOpen(true)
  }

  const confirmMerge = async () => {
    if (batchActorIds.length < 2 || !mergeTargetName.trim() || mergeBusy) return
    setMergeBusy(true)
    try {
      const result = await bridge.mergeActors(batchActorIds, mergeTargetName.trim())
      setNotice(result.message)
      setMergeOpen(false)
      setBatchActorIds([])
      load(false)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '合并失败。')
    } finally {
      setMergeBusy(false)
    }
  }

  const initRecEditorMaps = (list: ActorRecommendation[]) => {
    const nameMap: Record<string, string> = {}
    const aliasMap: Record<string, string> = {}
    for (const item of list) {
      const key = recKey(item)
      nameMap[key] = item.name
      aliasMap[key] = (item.suggestedAliases ?? []).join(', ')
    }
    setRecNameByKey(nameMap)
    setRecAliasByKey(aliasMap)
  }

  const openRecommendations = useCallback(() => {
    recAiAbortRef.current?.abort()
    recAiAbortRef.current = null
    setRecOpen(true)
    setRecLoading(true)
    setRecAiBusy(false)
    setRecAiError('')
    setRecAiDecisions({})
    setRecAiMeta(null)
    setRecAiShowExcluded(false)
    setRecSelected(new Set())
    bridge.aiProviderStatus().then(setAiStatus).catch(() => undefined)
    bridge.actorRecommendations(undefined, 120)
      .then((list) => {
        setRecommendations(list)
        initRecEditorMaps(list)
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setRecLoading(false))
  }, [])

  useEffect(() => {
    if (!autoOpenRecommendations) return
    openRecommendations()
    onAutoOpenHandled?.()
  }, [autoOpenRecommendations, onAutoOpenHandled, openRecommendations])

  const runRecAiFilter = async () => {
    if (recAiBusy || recommendations.length === 0) return
    recAiAbortRef.current?.abort()
    const controller = new AbortController()
    recAiAbortRef.current = controller
    setRecAiBusy(true)
    setRecAiError('')
    setRecAiShowExcluded(false)
    setRecAiProgress({ done: 0, total: recommendations.length })

    const CHUNK_SIZE = 25
    const decisionMap: Record<string, AiActorRecommendationDecision> = {}
    const byKey = new Map(recommendations.map(item => [recKey(item), item]))
    let lastModel = ''
    let totalElapsed = 0
    let processedCount = 0

    try {
      for (let offset = 0; offset < recommendations.length; offset += CHUNK_SIZE) {
        if (controller.signal.aborted) break
        const slice = recommendations.slice(offset, offset + CHUNK_SIZE)
        const payload = slice.map((item) => ({
          key: recKey(item),
          name: item.name,
          source: item.source,
          movieCount: item.movieCount,
          sampleTitles: item.sampleTitles.slice(0, 2),
          existingActorId: item.existingActorId,
        }))
        const res = await bridge.aiFilterActorRecommendations(payload, controller.signal)
        if (controller.signal.aborted) break

        for (const decision of res.decisions) {
          decisionMap[decision.key] = decision
        }
        lastModel = res.model || lastModel
        totalElapsed += res.elapsedMs
        processedCount += slice.length

        const keptCount = Object.values(decisionMap).filter(d => d.keep).length
        const excludedCount = Object.values(decisionMap).filter(d => !d.keep).length
        setRecAiDecisions({ ...decisionMap })
        setRecAiMeta({
          model: lastModel,
          keptCount,
          excludedCount,
          elapsedMs: totalElapsed,
        })
        setRecAiProgress({ done: processedCount, total: recommendations.length })

        const batchKeys = new Set(res.decisions.map(d => d.key))
        setRecNameByKey((prev) => {
          const next = { ...prev }
          for (const key of batchKeys) {
            const item = byKey.get(key)
            if (!item || item.existingActorId) continue
            const decision = decisionMap[key]
            if (!decision?.keep || !decision.suggestedName?.trim()) continue
            const currentVal = (prev[key] ?? item.name).trim()
            if (currentVal === item.name.trim()) {
              next[key] = decision.suggestedName.trim()
            }
          }
          return next
        })

        setRecAliasByKey((prev) => {
          const next = { ...prev }
          for (const key of batchKeys) {
            const item = byKey.get(key)
            if (!item) continue
            const decision = decisionMap[key]
            if (!decision?.keep || !decision.suggestedAliases?.length) continue
            const existingParts = (prev[key] ?? '')
              .split(/[,，/／]/)
              .map(s => s.trim())
              .filter(Boolean)
            const targetNameLower = (decision.suggestedName?.trim() || item.name).toLocaleLowerCase()
            const merged = [...existingParts]
            const seen = new Set(merged.map(s => s.toLocaleLowerCase()))
            for (const alias of decision.suggestedAliases) {
              const clean = alias.trim()
              if (!clean || clean.toLocaleLowerCase() === targetNameLower || seen.has(clean.toLocaleLowerCase())) continue
              seen.add(clean.toLocaleLowerCase())
              merged.push(clean)
            }
            if (merged.length > existingParts.length) {
              next[key] = merged.join(', ')
            }
          }
          return next
        })

        setRecSelected((prev) => {
          const next = new Set(prev)
          for (const key of batchKeys) {
            if (decisionMap[key] && !decisionMap[key].keep) next.delete(key)
          }
          return next
        })
      }
    } catch (reason) {
      if (!controller.signal.aborted) {
        const msg = reason instanceof Error ? reason.message : 'AI 识别去噪失败。'
        setRecAiError(processedCount > 0 ? `${msg}（已保留前 ${processedCount} 条识别结果）` : msg)
      }
    } finally {
      if (recAiAbortRef.current === controller) recAiAbortRef.current = null
      setRecAiBusy(false)
      setRecAiProgress(null)
    }
  }

  const ignoreExcludedRecommendations = async (targets: ActorRecommendation[]) => {
    if (!targets.length || recBusy) return
    setRecBusy(true)
    try {
      await bridge.ignoreActorRecommendations(targets.map(t => t.name))
      const targetKeys = new Set(targets.map(recKey))
      setRecommendations(prev => prev.filter(item => !targetKeys.has(recKey(item))))
      setRecSelected((prev) => {
        const next = new Set(prev)
        for (const k of targetKeys) next.delete(k)
        return next
      })
      setNotice(`已批量忽略 ${targets.length} 条 AI 排除的无用线索。`)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '批量忽略失败。')
    } finally {
      setRecBusy(false)
    }
  }

  const restoreExcludedRecommendation = (key: string) => {
    setRecAiDecisions((prev) => {
      const current = prev[key]
      if (!current) return prev
      return {
        ...prev,
        [key]: { ...current, keep: true, reason: '已手动恢复到候选列表' },
      }
    })
  }

  const filteredRecommendations = useMemo(() => {
    const q = recSearch.trim().toLocaleLowerCase()
    return recommendations.filter((item) => {
      if (recSourceFilter !== 'all' && item.source !== recSourceFilter) return false
      if (!q) return true
      const key = recKey(item)
      const editedName = (recNameByKey[key] ?? item.name).toLocaleLowerCase()
      return editedName.includes(q)
        || item.name.toLocaleLowerCase().includes(q)
        || (item.suggestedAliases ?? []).some(a => a.toLocaleLowerCase().includes(q))
        || item.sampleTitles.some(t => t.toLocaleLowerCase().includes(q))
    })
  }, [recNameByKey, recSearch, recSourceFilter, recommendations])

  const { keptRecommendations, excludedRecommendations } = useMemo(() => {
    const kept: ActorRecommendation[] = []
    const excluded: ActorRecommendation[] = []
    for (const item of filteredRecommendations) {
      const decision = recAiDecisions[recKey(item)]
      if (decision && !decision.keep) excluded.push(item)
      else kept.push(item)
    }
    return { keptRecommendations: kept, excludedRecommendations: excluded }
  }, [filteredRecommendations, recAiDecisions])

  const adoptItems = async (targets: ActorRecommendation[]) => {
    if (!targets.length || recBusy) return
    setRecBusy(true)
    try {
      const payload = targets.map((item) => {
        const key = recKey(item)
        const targetName = (recNameByKey[key] ?? item.name).trim() || item.name
        const aliasVal = (recAliasByKey[key] ?? '').trim()
        return {
          name: targetName,
          alias: aliasVal || undefined,
          originalName: item.name,
          linkMatchedMovies: recLinkMovies,
          movieIds: recLinkMovies ? item.movieIds : undefined,
        }
      })
      const result = await bridge.adoptActorRecommendations(payload)
      setNotice(result.message)
      const adoptedKeys = new Set(targets.map(recKey))
      setRecommendations(prev => prev.filter(item => !adoptedKeys.has(recKey(item))))
      setRecSelected(prev => {
        const next = new Set(prev)
        for (const k of adoptedKeys) next.delete(k)
        return next
      })
      load(false)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '添加失败。')
    } finally {
      setRecBusy(false)
    }
  }

  const ignoreRecommendation = async (item: ActorRecommendation) => {
    const key = recKey(item)
    try {
      await bridge.ignoreActorRecommendations([item.name])
      setRecommendations(prev => prev.filter(r => recKey(r) !== key))
      setRecSelected(prev => {
        const next = new Set(prev)
        next.delete(key)
        return next
      })
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : '忽略失败。')
    }
  }

  const clearIgnoredRecommendations = () => {
    recAiAbortRef.current?.abort()
    recAiAbortRef.current = null
    setRecBusy(true)
    setRecAiDecisions({})
    setRecAiMeta(null)
    setRecAiError('')
    bridge.clearIgnoredActorRecommendations()
      .then(() => bridge.actorRecommendations(undefined, 120))
      .then((list) => {
        setRecommendations(list)
        initRecEditorMaps(list)
        setNotice('已恢复全部已忽略的候选演员。')
      })
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setRecBusy(false))
  }

  const toggleMergeMode = () => {
    if (!mergeMode) {
      setMergeMode(true)
      return
    }
    if (batchActorIds.length >= 2) {
      openMerge()
      return
    }
    setMergeMode(false)
    setBatchActorIds([])
  }

  useImperativeHandle(ref, () => ({
    openCreate,
    openRecommendations,
    linkAll: () => void linkAllActorsMatched(),
    openMerge,
    toggleMergeMode,
    refresh: () => load(true),
  }))

  if (loading && actors.length === 0) {
    return <Box sx={{ minHeight: 280, display: 'grid', placeItems: 'center' }}><CircularProgress /></Box>
  }

  return (
    <>
      {mergeMode && (
        <Alert
          severity="info"
          sx={{ mb: 2 }}
          action={
            <Stack direction="row" spacing={0.75}>
              {batchActorIds.length >= 2 && (
                <Button color="primary" variant="contained" size="small" onClick={openMerge}>
                  合并已选 ({batchActorIds.length})
                </Button>
              )}
              <Button color="inherit" size="small" onClick={() => { setMergeMode(false); setBatchActorIds([]) }}>
                退出合并
              </Button>
            </Stack>
          }
        >
          {batchActorIds.length > 0
            ? `已勾选 ${batchActorIds.length} 位演员（至少勾选 2 位即可合并，保留全部别名与关联影片）。`
            : '请点击卡片左上角勾选至少 2 位要合并的自定义演员。'}
        </Alert>
      )}

      {filteredActors.length > 0 ? (
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(3,minmax(0,1fr))', sm: 'repeat(4,minmax(0,1fr))', md: 'repeat(auto-fill,minmax(min(100%,150px),1fr))' }, gap: { xs: 0.75, md: 1.25 } }}>
          {filteredActors.map((actor) => {
            const selected = batchActorIds.includes(actor.id)
            return (
              <Card
                key={actor.id}
                sx={{
                  position: 'relative',
                  aspectRatio: '156 / 196',
                  overflow: 'hidden',
                  borderColor: selected ? 'primary.main' : undefined,
                  boxShadow: selected ? (theme) => `0 0 0 2px ${theme.palette.primary.main}` : undefined,
                  '&:hover .custom-actor-actions, &:focus-within .custom-actor-actions, &:hover .card-fav-btn, &:focus-within .card-fav-btn': { opacity: 1, pointerEvents: 'auto' },
                }}
              >
                {mergeMode && (
                  <Checkbox
                    size="small"
                    checked={selected}
                    onClick={(e) => e.stopPropagation()}
                    onChange={() => setBatchActorIds(curr => curr.includes(actor.id) ? curr.filter(id => id !== actor.id) : [...curr, actor.id])}
                    sx={{
                      position: 'absolute',
                      top: 6,
                      left: 6,
                      zIndex: 2,
                      p: 0.25,
                      bgcolor: 'rgba(15,23,42,0.52)',
                      backdropFilter: 'blur(4px)',
                      borderRadius: 1,
                      color: 'rgba(255,255,255,0.9)',
                      '&.Mui-checked': { color: 'primary.light' },
                      '&:hover': { bgcolor: 'rgba(15,23,42,0.78)' },
                    }}
                  />
                )}
                <Stack
                  className="custom-actor-actions"
                  direction="row"
                  spacing={0.5}
                  sx={theme => ({
                    position: 'absolute',
                    bottom: 6,
                    right: 6,
                    zIndex: 2,
                    opacity: { xs: 0.9, md: 0 },
                    pointerEvents: { xs: 'auto', md: 'none' },
                    transition: theme.transitions.create(['opacity'], { duration: theme.transitions.duration.shortest }),
                  })}
                >
                  <Tooltip title="编辑">
                    <IconButton
                      size="small"
                      onClick={(e) => { e.stopPropagation(); openEdit(actor) }}
                      sx={{ width: 26, height: 26, p: 0, bgcolor: 'rgba(15,23,42,0.56)', backdropFilter: 'blur(4px)', color: '#fff', '&:hover': { bgcolor: 'rgba(15,23,42,0.82)' } }}
                    >
                      <EditRoundedIcon sx={{ fontSize: 15 }} />
                    </IconButton>
                  </Tooltip>
                  <Tooltip title="删除">
                    <IconButton
                      size="small"
                      onClick={(e) => { e.stopPropagation(); requestDeleteActor(actor) }}
                      sx={{ width: 26, height: 26, p: 0, bgcolor: 'rgba(15,23,42,0.56)', backdropFilter: 'blur(4px)', color: '#fda4af', '&:hover': { bgcolor: 'rgba(15,23,42,0.82)' } }}
                    >
                      <DeleteOutlineRoundedIcon sx={{ fontSize: 15 }} />
                    </IconButton>
                  </Tooltip>
                </Stack>
                <Tooltip title={actor.isFavorite ? '取消收藏' : '加入收藏'}>
                  <IconButton
                    className="card-fav-btn"
                    size="small"
                    aria-label={actor.isFavorite ? `取消收藏${actor.name}` : `收藏${actor.name}`}
                    onClick={(e) => { e.stopPropagation(); toggleFavorite(actor) }}
                    sx={theme => ({
                      position: 'absolute',
                      top: 6,
                      right: 6,
                      zIndex: 2,
                      width: 26,
                      height: 26,
                      p: 0,
                      bgcolor: 'rgba(15,23,42,0.56)',
                      backdropFilter: 'blur(4px)',
                      color: actor.isFavorite ? 'warning.main' : '#fff',
                      opacity: actor.isFavorite ? 1 : { xs: 0.72, md: 0 },
                      pointerEvents: actor.isFavorite ? 'auto' : { xs: 'auto', md: 'none' },
                      transition: theme.transitions.create(['opacity', 'background-color'], { duration: theme.transitions.duration.shortest }),
                      '&:hover': { opacity: 1, pointerEvents: 'auto', color: 'warning.main', bgcolor: 'rgba(15,23,42,0.82)' },
                    })}
                  >
                    {actor.isFavorite ? <StarRoundedIcon sx={{ fontSize: 16 }} /> : <StarBorderRoundedIcon sx={{ fontSize: 16 }} />}
                  </IconButton>
                </Tooltip>
                <CardActionArea
                  onClick={() => {
                    if (mergeMode) {
                      setBatchActorIds(curr => curr.includes(actor.id) ? curr.filter(id => id !== actor.id) : [...curr, actor.id])
                    } else {
                      openActorDetail(actor.id)
                    }
                  }}
                  sx={{ position: 'relative', width: '100%', height: '100%', display: 'block' }}
                >
                  {cardStyle === 'overlay' ? (
                    <>
                      <ResourceAvatar
                        variant="square"
                        src={actorAvatarUrl(actor.id)}
                        alt={readable(actor.name)}
                        sx={{
                          width: '100%',
                          height: '100%',
                          bgcolor: 'action.selected',
                          color: 'text.secondary',
                          fontSize: { xs: 24, md: 36 },
                          fontWeight: 800,
                          '& .MuiAvatar-img': { objectFit: 'cover', objectPosition: 'center 20%' },
                        }}
                      >
                        {readable(actor.name).slice(0, 1)}
                      </ResourceAvatar>
                      <Box
                        sx={{
                          position: 'absolute',
                          left: 0,
                          right: 0,
                          bottom: 0,
                          px: { xs: 0.75, md: 1.05 },
                          py: { xs: 0.45, md: 0.6 },
                          pr: { xs: 0.75, md: 7.5 },
                          background: 'linear-gradient(to right, rgba(15,23,42,0.62) 0%, rgba(15,23,42,0.34) 55%, rgba(15,23,42,0) 92%)',
                          textAlign: 'left',
                          pointerEvents: 'none',
                        }}
                      >
                        <Typography
                          noWrap
                          title={readable(actor.name)}
                          sx={{
                            fontWeight: 800,
                            fontSize: { xs: '0.76rem', md: '0.88rem' },
                            lineHeight: 1.25,
                            color: '#fff',
                            textShadow: '0 1px 2px rgba(0,0,0,0.65)',
                          }}
                        >
                          {readable(actor.name)}
                        </Typography>
                        <Typography
                          variant="caption"
                          noWrap
                          sx={{
                            display: 'block',
                            fontSize: { xs: '0.62rem', md: '0.7rem' },
                            lineHeight: 1.25,
                            mt: 0.1,
                            color: 'rgba(255,255,255,0.88)',
                            textShadow: '0 1px 2px rgba(0,0,0,0.6)',
                          }}
                        >
                          {actor.movieCount} 部影片
                        </Typography>
                      </Box>
                    </>
                  ) : (
                    <Box sx={{ width: '100%', height: '100%', display: 'flex', flexDirection: 'column' }}>
                      <Box sx={{ position: 'relative', width: '100%', flex: '1 1 0%', minHeight: 0, overflow: 'hidden' }}>
                        <ResourceAvatar
                          variant="square"
                          src={actorAvatarUrl(actor.id)}
                          alt={readable(actor.name)}
                          sx={{
                            width: '100%',
                            height: '100%',
                            bgcolor: 'action.selected',
                            color: 'text.secondary',
                            fontSize: { xs: 24, md: 34 },
                            fontWeight: 800,
                            '& .MuiAvatar-img': { objectFit: 'cover', objectPosition: 'center 20%' },
                          }}
                        >
                          {readable(actor.name).slice(0, 1)}
                        </ResourceAvatar>
                      </Box>
                      <Box sx={{ px: { xs: 0.65, md: 1 }, py: { xs: 0.55, md: 0.85 }, textAlign: 'center', flexShrink: 0, minWidth: 0 }}>
                        <Typography noWrap title={readable(actor.name)} sx={{ fontWeight: 800, fontSize: { xs: '0.74rem', md: '0.88rem' }, lineHeight: 1.25 }}>
                          {readable(actor.name)}
                        </Typography>
                        <Typography variant="caption" color="text.secondary" noWrap sx={{ display: 'block', fontSize: { xs: '0.63rem', md: '0.72rem' }, lineHeight: 1.25, mt: 0.15 }}>
                          {actor.movieCount} 部影片
                        </Typography>
                      </Box>
                    </Box>
                  )}
                </CardActionArea>
              </Card>
            )
          })}
        </Box>
      ) : (
        <EmptyState
          title="暂无自定义演员"
          description={query ? '尝试清除搜索条件，或新建演员。' : '点击上方“新建演员”或“库内识别推荐”开始建档。'}
        />
      )}

      {/* Create / Edit Custom Actor Dialog */}
      <Dialog open={Boolean(editActor)} onClose={closeEditor} fullWidth maxWidth="sm">
        <DialogTitle>{creating ? '新建自定义演员' : '编辑自定义演员'}</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5} sx={{ pt: 0.5 }}>
            <TextField
              autoFocus
              fullWidth
              label="主名称"
              value={actorName}
              onChange={(e) => setActorName(e.target.value)}
              slotProps={{ htmlInput: { maxLength: 100 } }}
              helperText="重命名无番号影片时将以此主名称前置，例如「玩偶姐姐」「热带鱼」。"
            />
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField
                fullWidth
                label="别名 / 原站名（多个用逗号或斜杠分隔）"
                value={actorAlias}
                onChange={(e) => setActorAlias(e.target.value)}
                placeholder="例如：HongKongDoll, 玩偶姐姐系列"
                helperText="重命名、搜索与去重匹配会自动归并这些别名（不会重复保存主名）。"
              />
              <TextField
                select
                label="性别"
                value={actorGender}
                onChange={(e) => setActorGender(e.target.value)}
                sx={{ width: { xs: '100%', sm: 150 }, flexShrink: 0 }}
              >
                <MenuItem value="">未设置</MenuItem>
                <MenuItem value="0">未知</MenuItem>
                <MenuItem value="1">男</MenuItem>
                <MenuItem value="2">女</MenuItem>
              </TextField>
            </Stack>
            <TextField
              fullWidth
              label="备注 / 简介"
              multiline
              minRows={2}
              value={actorDescription}
              onChange={(e) => setActorDescription(e.target.value)}
            />
            <FormControlLabel
              control={<Checkbox size="small" checked={autoLinkOnSave} onChange={(e) => setAutoLinkOnSave(e.target.checked)} />}
              label={<Typography variant="body2">{creating ? '创建后自动扫描并关联库内匹配影片' : '保存后自动扫描并关联库内匹配影片'}</Typography>}
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button disabled={savingEditor} onClick={closeEditor}>取消</Button>
          <Button variant="contained" disabled={!actorName.trim() || savingEditor} onClick={() => void saveEditor()}>
            {savingEditor ? '保存中…' : '保存'}
          </Button>
        </DialogActions>
      </Dialog>

      {/* Manual Merge Actors Dialog */}
      <Dialog open={mergeOpen} onClose={() => !mergeBusy && setMergeOpen(false)} fullWidth maxWidth="xs">
        <DialogTitle>合并自定义演员</DialogTitle>
        <DialogContent dividers>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 0.75 }}>已选择 {batchActorIds.length} 位演员</Typography>
          <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.75, mb: 1.5 }}>
            {batchActorIds.map((id) => {
              const actor = actors.find(a => a.id === id)
              return actor ? <Box key={actor.id} sx={{ px: 1, py: 0.4, border: 1, borderColor: 'divider', borderRadius: 1.5, bgcolor: 'action.hover' }}>{actor.name}</Box> : null
            })}
          </Box>
          <TextField autoFocus fullWidth size="small" label="合并后的主名称" value={mergeTargetName} onChange={(e) => setMergeTargetName(e.target.value)} />
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 1 }}>
            原演员名称会自动保留为别名，全部关联影片关系合并并去重。
          </Typography>
        </DialogContent>
        <DialogActions>
          <Button disabled={mergeBusy} onClick={() => setMergeOpen(false)}>取消</Button>
          <Button variant="contained" disabled={batchActorIds.length < 2 || !mergeTargetName.trim() || mergeBusy} onClick={() => void confirmMerge()}>
            {mergeBusy ? '合并中…' : '确认合并'}
          </Button>
        </DialogActions>
      </Dialog>

      {/* Safe Delete Dialog */}
      <Dialog open={Boolean(deletePreview || deleteFeedback)} onClose={() => { if (deletePending) return; setDeletePreview(null); setDeleteFeedback(null) }} fullWidth maxWidth="xs">
        <DialogTitle>{deleteFeedback?.title ?? (deletePreview && deletePreview.count > 0 ? '删除自定义演员' : '确认删除自定义演员')}</DialogTitle>
        <DialogContent dividers>
          <DialogContentText>
            {deletePending
              ? '正在处理，请稍候…'
              : deleteFeedback?.message ?? (deletePreview && deletePreview.count > 0
                ? `演员“${deletePreview.actor.name}”当前关联 ${deletePreview.count} 部影片。如需直接删除，可勾选下方选项同时解除关联（仅移除演员标签关系，不会删除影片或磁盘文件）。`
                : `确定删除自定义演员“${deletePreview?.actor.name ?? ''}”吗？当前没有关联影片。`)}
          </DialogContentText>
          {!deletePending && !deleteFeedback && deletePreview && deletePreview.count > 0 && (
            <FormControlLabel
              sx={{ mt: 1.5, alignItems: 'flex-start' }}
              control={<Checkbox size="small" checked={deleteUnlinkChecked} onChange={(e) => setDeleteUnlinkChecked(e.target.checked)} sx={{ pt: 0.25 }} />}
              label={<Typography variant="body2">同时解除这 {deletePreview.count} 部影片的演员关联并删除</Typography>}
            />
          )}
        </DialogContent>
        <DialogActions>
          {deleteFeedback ? (
            <Button onClick={() => { setDeletePreview(null); setDeleteFeedback(null) }}>关闭</Button>
          ) : (
            <>
              <Button disabled={deletePending} onClick={() => setDeletePreview(null)}>取消</Button>
              {deletePreview && deletePreview.count > 0 && (
                <Button variant="outlined" disabled={deletePending} onClick={() => { const id = deletePreview.actor.id; setDeletePreview(null); openActorDetail(id) }}>查看关联影片</Button>
              )}
              <Button
                color="error"
                variant="contained"
                disabled={deletePending || Boolean(deletePreview && deletePreview.count > 0 && !deleteUnlinkChecked)}
                onClick={confirmDeleteActor}
              >
                {deletePending ? '删除中…' : (deletePreview && deletePreview.count > 0 ? '解除关联并删除' : '确认删除')}
              </Button>
            </>
          )}
        </DialogActions>
      </Dialog>

      {/* In-DB Smart Recommendations Dialog */}
      <Dialog
        open={recOpen}
        onClose={() => {
          if (recBusy) return
          recAiAbortRef.current?.abort()
          recAiAbortRef.current = null
          setRecAiBusy(false)
          setRecOpen(false)
        }}
        fullWidth
        maxWidth="md"
      >
        <DialogTitle>库内识别推荐演员（支持直接改主名与别名防重归并）</DialogTitle>
        <DialogContent dividers>
          <Stack spacing={1.5}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
              <TextField
                size="small"
                fullWidth
                placeholder="筛选候选名称或示例片名…"
                value={recSearch}
                onChange={(e) => setRecSearch(e.target.value)}
              />
              <TextField
                select
                size="small"
                label="识别来源"
                value={recSourceFilter}
                onChange={(e) => setRecSourceFilter(e.target.value as typeof recSourceFilter)}
                sx={{ width: { xs: '100%', sm: 170 }, flexShrink: 0 }}
              >
                <MenuItem value="all">全部来源</MenuItem>
                <MenuItem value="existing_match">匹配已有演员</MenuItem>
                <MenuItem value="folder">文件夹名识别</MenuItem>
                <MenuItem value="title_bracket">标题主角识别</MenuItem>
                <MenuItem value="western_pattern">欧美片名识别</MenuItem>
              </TextField>
              <Button size="small" variant="outlined" onClick={() => setRecSelected(new Set(keptRecommendations.map(recKey)))} sx={{ flexShrink: 0 }}>
                全选当前
              </Button>
              <Button size="small" variant="text" disabled={recBusy} onClick={clearIgnoredRecommendations} sx={{ flexShrink: 0 }}>
                恢复已忽略
              </Button>
            </Stack>

            <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                <Button
                  size="small"
                  variant="outlined"
                  startIcon={recAiBusy ? <CircularProgress size={14}/> : <AutoAwesomeRoundedIcon/>}
                  disabled={recLoading || recBusy || recAiBusy || recommendations.length === 0 || !aiStatus?.configured}
                  onClick={() => void runRecAiFilter()}
                >
                  {recAiBusy ? (recAiProgress ? `AI 识别去噪中 (${recAiProgress.done}/${recAiProgress.total})…` : 'AI 识别去噪中…') : 'AI 识别去噪'}
                </Button>
                {recAiBusy && (
                  <Button
                    size="small"
                    color="inherit"
                    variant="text"
                    onClick={() => {
                      recAiAbortRef.current?.abort()
                      recAiAbortRef.current = null
                      setRecAiBusy(false)
                    }}
                  >
                    停止
                  </Button>
                )}
                {!aiStatus?.configured && (
                  <Button size="small" variant="text" onClick={() => { setRecOpen(false); navigate('/ai-providers?configure=1') }}>
                    前往配置 AI
                  </Button>
                )}
                {recAiMeta && (
                  <Typography variant="caption" color="text.secondary">
                    {recAiMeta.model} · 保留 {keptRecommendations.length} 条 · 已过滤 {excludedRecommendations.length} 条无用线索 · {recAiMeta.elapsedMs} ms
                  </Typography>
                )}
              </Stack>
              <Typography variant="caption" color="text.secondary">
                可排除剧情标题、画质/字幕标签与无意义编号，并尝试从示例片名提取真实演员名
              </Typography>
            </Stack>
            {recAiError && <Alert severity="error">{recAiError}</Alert>}

            {recLoading ? (
              <Typography variant="body2" color="text.secondary" sx={{ py: 3, textAlign: 'center' }}>正在从本地数据库扫描无番号影片线索…</Typography>
            ) : keptRecommendations.length === 0 && excludedRecommendations.length === 0 ? (
              <Alert severity="info">没有更多匹配的未建档候选演员。</Alert>
            ) : (
              <Stack spacing={1} sx={{ maxHeight: '52vh', overflowY: 'auto', pr: 0.5, pt: 1 }}>
                {keptRecommendations.length === 0 && (
                  <Alert severity="info">当前筛选下已无保留候选（下方可展开查看或恢复 AI 已排除的线索）。</Alert>
                )}
                {keptRecommendations.map((item) => {
                  const key = recKey(item)
                  const checked = recSelected.has(key)
                  const nameValue = recNameByKey[key] ?? item.name
                  const aliasValue = recAliasByKey[key] ?? ''
                  const aiDecision = recAiDecisions[key]
                  const aiExtracted = Boolean(aiDecision?.suggestedName && aiDecision.suggestedName.trim() !== item.name.trim())
                  return (
                    <Paper key={key} variant="outlined" sx={{ p: 1.25, borderRadius: 2 }}>
                      <Stack spacing={0.75}>
                        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
                          <FormControlLabel
                            control={
                              <Checkbox
                                size="small"
                                checked={checked}
                                onChange={(e) => setRecSelected((prev) => {
                                  const next = new Set(prev)
                                  if (e.target.checked) next.add(key)
                                  else next.delete(key)
                                  return next
                                })}
                              />
                            }
                            label={
                              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                                <StatusBadge tone={item.existingActorId ? 'success' : 'info'} label={item.existingActorId ? '归并到已有演员' : item.sourceLabel} />
                                <StatusBadge tone="neutral" label={`${item.movieCount} 部待关联`} />
                                {aiExtracted && aiDecision && (
                                  <Tooltip title={aiDecision.reason}>
                                    <span>
                                      <StatusBadge tone="info" label="AI 提取自示例" />
                                    </span>
                                  </Tooltip>
                                )}
                              </Stack>
                            }
                            sx={{ flex: 1, m: 0 }}
                          />
                          <TextField
                            size="small"
                            label="主名称（可修改）"
                            value={nameValue}
                            disabled={Boolean(item.existingActorId)}
                            onChange={(e) => setRecNameByKey(prev => ({ ...prev, [key]: e.target.value }))}
                            sx={{ width: { xs: '100%', sm: 175 } }}
                          />
                          <TextField
                            size="small"
                            label="补充别名(可选)"
                            value={aliasValue}
                            onChange={(e) => setRecAliasByKey(prev => ({ ...prev, [key]: e.target.value }))}
                            sx={{ width: { xs: '100%', sm: 175 } }}
                          />
                          <Stack direction="row" spacing={0.5} sx={{ flexShrink: 0 }}>
                            <Button
                              size="small"
                              variant="contained"
                              disabled={recBusy || !nameValue.trim()}
                              onClick={() => void adoptItems([item])}
                            >
                              {item.existingActorId ? '归并关联' : '添加'}
                            </Button>
                            <Button size="small" color="inherit" disabled={recBusy} onClick={() => void ignoreRecommendation(item)}>忽略</Button>
                          </Stack>
                        </Stack>
                        {item.sampleTitles.length > 0 && (
                          <Typography variant="caption" color="text.secondary" noWrap title={item.sampleTitles.join('\n')}>
                            示例：{item.sampleTitles.slice(0, 2).join(' ｜ ')}
                          </Typography>
                        )}
                      </Stack>
                    </Paper>
                  )
                })}

                {excludedRecommendations.length > 0 && (
                  <Paper variant="outlined" sx={{ p: 1.25, borderRadius: 2, bgcolor: 'action.hover' }}>
                    <Stack spacing={1}>
                      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
                        <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 600 }}>
                          AI 已排除 {excludedRecommendations.length} 条无用线索（剧情片名 / 标签 / 无意义编号）
                        </Typography>
                        <Stack direction="row" spacing={0.75}>
                          <Button size="small" variant="text" onClick={() => setRecAiShowExcluded(v => !v)}>
                            {recAiShowExcluded ? '收起查看' : '展开查看'}
                          </Button>
                          <Button
                            size="small"
                            color="warning"
                            variant="outlined"
                            disabled={recBusy}
                            onClick={() => void ignoreExcludedRecommendations(excludedRecommendations)}
                          >
                            一键忽略已排除项
                          </Button>
                        </Stack>
                      </Stack>
                      <Collapse in={recAiShowExcluded}>
                        <Stack spacing={0.75}>
                          {excludedRecommendations.map((item) => {
                            const key = recKey(item)
                            const decision = recAiDecisions[key]
                            return (
                              <Paper key={key} variant="outlined" sx={{ p: 1, borderRadius: 1.5, bgcolor: 'background.paper' }}>
                                <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
                                  <Box sx={{ minWidth: 0, flex: 1 }}>
                                    <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                                      <Typography variant="body2" sx={{ fontWeight: 600 }}>{item.name}</Typography>
                                      <StatusBadge tone="warning" label={`${item.movieCount} 部`} />
                                      {decision?.reason && (
                                        <Typography variant="caption" color="text.secondary">{decision.reason}</Typography>
                                      )}
                                    </Stack>
                                    {item.sampleTitles.length > 0 && (
                                      <Typography variant="caption" color="text.secondary" noWrap title={item.sampleTitles.join('\n')}>
                                        示例：{item.sampleTitles.slice(0, 2).join(' ｜ ')}
                                      </Typography>
                                    )}
                                  </Box>
                                  <Button size="small" variant="text" onClick={() => restoreExcludedRecommendation(key)} sx={{ flexShrink: 0 }}>
                                    恢复到候选
                                  </Button>
                                </Stack>
                              </Paper>
                            )
                          })}
                        </Stack>
                      </Collapse>
                    </Stack>
                  </Paper>
                )}
              </Stack>
            )}

            <FormControlLabel
              control={<Checkbox size="small" checked={recLinkMovies} onChange={(e) => setRecLinkMovies(e.target.checked)} />}
              label={<Typography variant="body2">添加或归并时自动关联全部匹配到的影片</Typography>}
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button
            disabled={recBusy}
            onClick={() => {
              recAiAbortRef.current?.abort()
              recAiAbortRef.current = null
              setRecAiBusy(false)
              setRecOpen(false)
            }}
          >
            关闭
          </Button>
          <Button
            variant="contained"
            disabled={recBusy || recSelected.size === 0}
            onClick={() => void adoptItems(recommendations.filter(r => recSelected.has(recKey(r))))}
          >
            {recBusy ? '处理中…' : `批量添加/归并已选 (${recSelected.size})`}
          </Button>
        </DialogActions>
      </Dialog>
    </>
  )
})

export default function CustomActorsPage() {
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()
  const savedBrowse = useMemo(() => readCustomActorsBrowseState(), [])
  const shouldRestoreScroll = useRef(Boolean(savedBrowse.restoreScroll && (savedBrowse.scrollY ?? 0) > 0))
  const savedScrollY = useRef(savedBrowse.scrollY ?? 0)
  const [input, setInput] = useState(savedBrowse.input ?? '')
  const [query, setQuery] = useState(savedBrowse.query ?? '')
  const [sort, setSort] = useState<'count' | 'name'>(savedBrowse.sort === 'name' ? 'name' : 'count')
  const [total, setTotal] = useState(0)
  const [boardState, setBoardState] = useState<CustomActorsBoardState>({
    linkingAll: false,
    actorsCount: 0,
    mergeMode: false,
    selectedCount: 0,
    loading: true,
    error: '',
  })
  const boardRef = useRef<CustomActorsBoardHandle>(null)
  const recAction = searchParams.get('action') === 'recommendations'

  useEffect(() => {
    window.sessionStorage.setItem(CUSTOM_ACTORS_BROWSE_KEY, JSON.stringify({
      input,
      query,
      sort,
      ...(shouldRestoreScroll.current ? { scrollY: savedScrollY.current, restoreScroll: true } : {}),
    }))
  }, [input, query, sort])

  useLayoutEffect(() => {
    if (boardState.loading || !total || !shouldRestoreScroll.current) return
    shouldRestoreScroll.current = false
    const target = savedScrollY.current
    savedScrollY.current = 0
    scrollMainTo(target, 'auto')
    window.sessionStorage.setItem(CUSTOM_ACTORS_BROWSE_KEY, JSON.stringify({ input, query, sort }))
  }, [boardState.loading, input, query, sort, total])

  const handleAutoOpenHandled = useCallback(() => {
    const next = new URLSearchParams(searchParams)
    next.delete('action')
    setSearchParams(next, { replace: true })
  }, [searchParams, setSearchParams])

  const handleBeforeOpenActor = useCallback(() => {
    window.sessionStorage.setItem(CUSTOM_ACTORS_BROWSE_KEY, JSON.stringify({
      input,
      query,
      sort,
      scrollY: getMainScrollTop(),
      restoreScroll: true,
    }))
  }, [input, query, sort])

  return (
    <WorkspacePage
      listToolbar
      title="自定义演员"
      description={`共 ${total} 位自定义演员 · 支持别名识别、去重合并与无番号影片自动前置`}
      headerSearch={
        <UnifiedSearchField
          value={input}
          onChange={setInput}
          onSubmit={() => setQuery(input.trim())}
          onClear={() => { setInput(''); setQuery('') }}
          placeholder="搜索自定义演员名称或别名"
          sx={{ width: 'min(600px, 100%)', maxWidth: '100%' }}
        />
      }
      filters={
        <TextField
          select
          size="small"
          label="排序"
          value={sort}
          onChange={(e) => setSort(e.target.value as 'count' | 'name')}
          sx={{ width: 132, flex: '0 0 auto', '& .MuiInputBase-root': { height: 40 } }}
        >
          <MenuItem value="count">作品数量</MenuItem>
          <MenuItem value="name">名称排序</MenuItem>
        </TextField>
      }
      activeFilterCount={(query ? 1 : 0) + (sort !== 'count' ? 1 : 0)}
      onClearFilters={() => { setInput(''); setQuery(''); setSort('count') }}
      loading={false}
      error={boardState.error}
      primaryActions={[
        { key: 'create', label: '新建演员', icon: <AddRoundedIcon />, variant: 'outlined', onClick: () => boardRef.current?.openCreate() },
        { key: 'recommend', label: '库内识别推荐', icon: <AutoAwesomeRoundedIcon />, variant: 'outlined', onClick: () => boardRef.current?.openRecommendations() },
        { key: 'link-all', label: boardState.linkingAll ? '批量关联中…' : '补全关联', icon: <LinkRoundedIcon />, variant: 'outlined', disabled: boardState.linkingAll || boardState.actorsCount === 0, onClick: () => boardRef.current?.linkAll() },
        { key: 'merge', label: boardState.mergeMode ? (boardState.selectedCount >= 2 ? `合并已选 (${boardState.selectedCount})` : '退出合并') : '合并演员', icon: <GroupsRoundedIcon />, variant: boardState.mergeMode && boardState.selectedCount >= 2 ? 'contained' : 'outlined', disabled: !boardState.mergeMode && boardState.actorsCount < 2, onClick: () => boardRef.current?.toggleMergeMode() },
      ]}
      secondaryActions={[
        { key: 'all-actors', label: '返回全部演员', variant: 'outlined', onClick: () => navigate('/actors') },
        refreshAction(() => boardRef.current?.refresh()),
      ]}
    >
      <CustomActorsBoard
        ref={boardRef}
        query={query}
        sort={sort}
        onTotalChange={setTotal}
        onStateChange={setBoardState}
        autoOpenRecommendations={recAction}
        onAutoOpenHandled={handleAutoOpenHandled}
        onBeforeOpenActor={handleBeforeOpenActor}
      />
    </WorkspacePage>
  )
}
