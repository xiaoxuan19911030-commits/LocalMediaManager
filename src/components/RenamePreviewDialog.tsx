import ArrowForwardRoundedIcon from '@mui/icons-material/ArrowForwardRounded'
import EditRoundedIcon from '@mui/icons-material/EditRounded'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'
import FolderOpenRoundedIcon from '@mui/icons-material/FolderOpenRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import RestartAltRoundedIcon from '@mui/icons-material/RestartAltRounded'
import TuneRoundedIcon from '@mui/icons-material/TuneRounded'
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
  IconButton,
  Paper,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { alpha, useTheme } from '@mui/material/styles'
import { useEffect, useMemo, useRef, useState } from 'react'
import { bridge, invalidateBridgeCache } from '@/services/bridge'
import { formatVisibleDir, formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'
import { pathBaseName } from '@/utils/format'
import { suggestLearnRules } from '@/utils/renameLearning'
import { createRenamePreviewTaskTracker } from '@/utils/renamePreviewLifecycle'
import { groupOrganizerPreviewItems } from '@/utils/renamePreviewGrouping'
import { renameTemplateDisplay, renameTemplateValue } from '@/utils/renameTemplate'
import type { OrganizerItem, OrganizerLaunchResult, OrganizerLearnRule, OrganizerPreview } from '@/types/media'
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
  const theme = useTheme()
  const [editedNames, setEditedNames] = useState<Record<number, string>>({})
  const [initialDrafts, setInitialDrafts] = useState<Record<number, string>>({})
  const [syncCleanTitles, setSyncCleanTitles] = useState(true)
  const [linkDetectedActors, setLinkDetectedActors] = useState(true)
  const [selectedLearnKeys, setSelectedLearnKeys] = useState<Set<string>>(new Set())
  const [localError, setLocalError] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [rulesOpen, setRulesOpen] = useState(false)
  const [draftCodedTemplate, setDraftCodedTemplate] = useState('')
  const [draftUncodedTemplate, setDraftUncodedTemplate] = useState('')
  const [filterMode, setFilterMode] = useState<'all' | 'shortVideo' | 'shortened' | 'coded' | 'issue'>('all')
  const [showUnchanged, setShowUnchanged] = useState(false)
  const [uncheckedIds, setUncheckedIds] = useState<Set<number>>(new Set())
  const [shortVideoCollapsed, setShortVideoCollapsed] = useState(false)
  const [shortenedCollapsed, setShortenedCollapsed] = useState(false)
  const [codedCollapsed, setCodedCollapsed] = useState(false)
  const [editingId, setEditingId] = useState<number | null>(null)
  const [editingDraft, setEditingDraft] = useState('')
  const [aiRecommendedIds, setAiRecommendedIds] = useState<Set<number>>(new Set())
  const [aiEnrichProgress, setAiEnrichProgress] = useState<{
    running: boolean
    done: number
    total: number
    applied: number
    stopped: boolean
  }>({ running: false, done: 0, total: 0, applied: 0, stopped: false })
  const editingInputRef = useRef<HTMLInputElement>(null)
  const sessionInitializedRef = useRef(false)
  const editedNamesRef = useRef(editedNames)
  editedNamesRef.current = editedNames
  const initialDraftsRef = useRef(initialDrafts)
  initialDraftsRef.current = initialDrafts
  const editingIdRef = useRef(editingId)
  editingIdRef.current = editingId
  const aiAbortRef = useRef<AbortController | null>(null)
  const previewTrackerRef = useRef(
    createRenamePreviewTaskTracker((taskId) => {
      void bridge.deleteTask(taskId).catch(() => undefined)
    }),
  )
  useVisiblePathMappings()

  const stopAiShorten = () => {
    if (aiAbortRef.current) {
      aiAbortRef.current.abort()
      aiAbortRef.current = null
    }
    setAiEnrichProgress((prev) => (prev.running ? { ...prev, running: false, stopped: true } : prev))
  }

  const activeSeparator = renameSettings?.informationSeparator || '+'
  const effectiveCodedTemplate = (template ?? renameSettings?.template ?? '{VID}+{Label}+{ActorNames}').trim()
  const effectiveUncodedTemplate = (uncodedTemplate ?? renameSettings?.uncodedTemplate ?? '{Title}+{Label}').trim()
  const effectiveSkipUncoded = skipUncodedOverride ?? renameSettings?.skipUncodedMovies ?? false

  useEffect(() => {
    return () => {
      aiAbortRef.current?.abort()
      aiAbortRef.current = null
      previewTrackerRef.current.resetSession()
    }
  }, [])

  useEffect(() => {
    if (!open) {
      aiAbortRef.current?.abort()
      aiAbortRef.current = null
      previewTrackerRef.current.resetSession()
      sessionInitializedRef.current = false
      setEditedNames({})
      setInitialDrafts({})
      setAiRecommendedIds(new Set())
      setAiEnrichProgress({ running: false, done: 0, total: 0, applied: 0, stopped: false })
      setSelectedLearnKeys(new Set())
      setLocalError('')
      setSubmitting(false)
      setRulesOpen(false)
      setFilterMode('all')
      setShowUnchanged(false)
      setUncheckedIds(new Set())
      setShortVideoCollapsed(false)
      setShortenedCollapsed(false)
      setCodedCollapsed(false)
      setEditingId(null)
      setEditingDraft('')
      return
    }
    setSyncCleanTitles(true)
    setLinkDetectedActors(true)
    setRulesOpen(kind === 'move' && !preview)
    setDraftCodedTemplate(effectiveCodedTemplate)
    setDraftUncodedTemplate(effectiveUncodedTemplate)
  }, [open, kind])

  useEffect(() => {
    if (!open) return
    setDraftCodedTemplate(effectiveCodedTemplate)
    setDraftUncodedTemplate(effectiveUncodedTemplate)
  }, [open, effectiveCodedTemplate, effectiveUncodedTemplate])

  useEffect(() => {
    if (!open || !preview) return
    previewTrackerRef.current.track(preview.taskId)
    const nextEdited: Record<number, string> = {}
    for (const item of preview.items) {
      nextEdited[item.mediaFileId] = pathBaseName(item.destinationPath)
    }
    setEditedNames(nextEdited)
    setEditingId(null)
    setEditingDraft('')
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
    setAiRecommendedIds(new Set(preview.items.filter((item) => item.aiRecommended).map((item) => item.mediaFileId)))
  }, [open, preview?.taskId])

  useEffect(() => {
    if (!open || !preview || loading) return
    const eligibleIds = preview.items
      .filter((item) => item.aiShortenEligible && !item.aiRecommended)
      .map((item) => item.mediaFileId)
    if (eligibleIds.length === 0) {
      setAiEnrichProgress((prev) => (prev.running ? { running: false, done: 0, total: 0, applied: 0, stopped: false } : prev))
      return
    }

    aiAbortRef.current?.abort()
    const controller = new AbortController()
    aiAbortRef.current = controller
    const dest = mode === 'batch' && kind === 'move' ? destination : undefined
    const effectiveRename = renameSettings
      ? { ...renameSettings, template: effectiveCodedTemplate, uncodedTemplate: effectiveUncodedTemplate }
      : undefined

    const runAsync = async () => {
      const total = eligibleIds.length
      let done = 0
      let applied = 0
      setAiEnrichProgress({ running: true, done: 0, total, applied: 0, stopped: false })
      for (let i = 0; i < eligibleIds.length; i += 15) {
        if (controller.signal.aborted) break
        const chunkIds = eligibleIds.slice(i, i + 15)
        try {
          const response = await bridge.organizerAiShorten(
            movieIds,
            effectiveCodedTemplate,
            dest,
            effectiveRename,
            {
              useRenameSettings: true,
              uncodedTemplate: effectiveUncodedTemplate,
              skipUncodedMovies: effectiveSkipUncoded,
            },
            chunkIds,
            controller.signal,
          )
          if (controller.signal.aborted) break
          const hits = (response.items ?? []).filter((entry) => entry.aiRecommended && entry.destinationPath)
          if (hits.length > 0) {
            const updates: Record<number, string> = {}
            const hitIds: number[] = []
            for (const entry of hits) {
              const id = entry.mediaFileId
              if (editingIdRef.current === id) continue
              const prevInitial = initialDraftsRef.current[id]
              const prevEdited = editedNamesRef.current[id]
              if (prevInitial !== undefined && prevEdited !== undefined && prevEdited.trim() !== prevInitial.trim()) {
                continue
              }
              const nextBaseName = pathBaseName(entry.destinationPath)
              if (!nextBaseName) continue
              updates[id] = nextBaseName
              hitIds.push(id)
            }
            if (hitIds.length > 0) {
              applied += hitIds.length
              setEditedNames((prev) => ({ ...prev, ...updates }))
              setInitialDrafts((prev) => ({ ...prev, ...updates }))
              setAiRecommendedIds((prev) => {
                const next = new Set(prev)
                for (const id of hitIds) next.add(id)
                return next
              })
            }
          }
          done += chunkIds.length
          setAiEnrichProgress({ running: true, done, total, applied, stopped: false })
        } catch {
          if (controller.signal.aborted) break
          done += chunkIds.length
          setAiEnrichProgress({ running: true, done, total, applied, stopped: false })
        }
      }
      if (!controller.signal.aborted) {
        setAiEnrichProgress({ running: false, done: total, total, applied, stopped: false })
        if (aiAbortRef.current === controller) aiAbortRef.current = null
      }
    }

    void runAsync()
    return () => {
      controller.abort()
      if (aiAbortRef.current === controller) aiAbortRef.current = null
    }
    // Only kick off background AI shortening once per preview task when dialog is open & ready.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, preview?.taskId, loading])

  useEffect(() => {
    if (editingId === null) return
    const input = editingInputRef.current
    if (!input) return
    input.focus()
    const dot = input.value.lastIndexOf('.')
    input.setSelectionRange(0, dot > 0 ? dot : input.value.length)
  }, [editingId])

  const committedNames = useMemo(() => {
    if (editingId === null || !editingDraft.trim()) return editedNames
    return { ...editedNames, [editingId]: editingDraft.trim() }
  }, [editedNames, editingId, editingDraft])

  const isUnchangedRow = (item: OrganizerItem, namesMap = committedNames) => {
    const serverDestName = pathBaseName(item.destinationPath)
    const current = (namesMap[item.mediaFileId] ?? serverDestName).trim()
    if (current !== serverDestName) return false
    return Boolean(item.conflict?.includes('源路径与目标路径相同'))
      || item.sourcePath.trim().toLowerCase() === item.destinationPath.trim().toLowerCase()
  }

  const hasUnresolvedConflict = (item: OrganizerItem, namesMap = committedNames) => {
    if (!item.conflict || isUnchangedRow(item, namesMap)) return false
    const current = (namesMap[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim()
    return current === pathBaseName(item.destinationPath)
  }

  const isDirty = useMemo(() => {
    if (!preview) return false
    return preview.items.some((item) => {
      const current = (committedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim()
      return current !== pathBaseName(item.destinationPath)
    })
  }, [committedNames, preview])

  const modifiedCount = useMemo(() => {
    if (!preview) return 0
    return preview.items.filter((item) => {
      const baseline = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
      const current = (committedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim()
      return current !== baseline
    }).length
  }, [committedNames, initialDrafts, preview])

  const hasCustomOverrideVsDraft = (mediaFileId: number) => {
    const initial = initialDrafts[mediaFileId]
    const current = committedNames[mediaFileId]
    return initial !== undefined && current !== undefined && current.trim() !== initial
  }

  const detectedActorCount = useMemo(
    () => (preview?.items ?? []).filter((item) => Boolean(item.detectedActorId)).length,
    [preview],
  )
  const hasUncodedOrEdited = useMemo(
    () => (preview?.items ?? []).some((item) => item.ruleKind === 'Uncoded' || hasCustomOverrideVsDraft(item.mediaFileId)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [preview, committedNames, initialDrafts],
  )

  const learnSuggestions = useMemo(() => {
    if (!preview) return []
    const edits = preview.items
      .map((item) => ({
        rawSourceName: pathBaseName(item.sourcePath),
        draftName: initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath),
        editedName: (committedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim(),
      }))
      .filter((entry) => entry.editedName && entry.editedName !== entry.draftName)
    if (!edits.length) return []
    return suggestLearnRules(edits, renameSettings?.customNoiseWords, renameSettings?.customAliasRules)
  }, [committedNames, initialDrafts, preview, renameSettings?.customAliasRules, renameSettings?.customNoiseWords])

  const uniqueDirectories = useMemo(() => {
    if (!preview) return []
    const dirs = new Set<string>()
    for (const item of preview.items) {
      const dir = formatVisibleDir(item.destinationPath)
      if (dir) dirs.add(dir)
    }
    return Array.from(dirs)
  }, [preview])

  const toggleLearnRule = (rule: OrganizerLearnRule) => {
    const key = learnRuleKey(rule)
    setSelectedLearnKeys((prev) => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }

  const buildCustomOverrides = (sourcePreview: OrganizerPreview, namesMap: Record<number, string>): Record<number, string> | undefined => {
    const map: Record<number, string> = {}
    for (const item of sourcePreview.items) {
      const edited = (namesMap[item.mediaFileId] ?? '').trim()
      const baseline = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
      if (edited && edited !== baseline) {
        map[item.mediaFileId] = edited
      }
    }
    return Object.keys(map).length > 0 ? map : undefined
  }

  const runValidation = async (
    sourcePreview?: OrganizerPreview,
    overridesCoded?: string,
    overridesUncoded?: string,
    resetRuleDrafts = false,
  ): Promise<OrganizerPreview> => {
    const activeNames = committedNames
    if (editingId !== null && editingDraft.trim()) {
      setEditedNames(activeNames)
      setEditingId(null)
      setEditingDraft('')
    }
    const overrides = sourcePreview && !resetRuleDrafts ? buildCustomOverrides(sourcePreview, activeNames) : undefined
    const dest = mode === 'batch' && kind === 'move' ? destination : undefined
    const coded = (overridesCoded ?? effectiveCodedTemplate).trim() || '{VID}+{Label}+{ActorNames}'
    const uncoded = (overridesUncoded ?? effectiveUncodedTemplate).trim() || '{Title}+{Label}'
    if (resetRuleDrafts) {
      sessionInitializedRef.current = false
      setInitialDrafts({})
      setUncheckedIds(new Set())
    }
    const next = await bridge.organizerDryRun(
      movieIds,
      coded,
      dest,
      renameSettings ? { ...renameSettings, template: coded, uncodedTemplate: uncoded } : undefined,
      {
        useRenameSettings: true,
        customFileNames: overrides,
        uncodedTemplate: uncoded,
        skipUncodedMovies: effectiveSkipUncoded,
      },
    )
    previewTrackerRef.current.supersede(sourcePreview?.taskId ?? preview?.taskId, next.taskId)
    onPreviewUpdate(next)
    return next
  }

  const handleApplyRules = () => {
    if (submitting || loading || busy || movieIds.length === 0) return
    stopAiShorten()
    const nextCoded = draftCodedTemplate.trim() || effectiveCodedTemplate
    const nextUncoded = draftUncodedTemplate.trim() || effectiveUncodedTemplate
    onTemplateChange?.(nextCoded)
    onUncodedTemplateChange?.(nextUncoded)
    if (kind === 'move' && !destination?.trim()) {
      setLocalError('请先选择目标文件夹。')
      return
    }
    setSubmitting(true)
    setLocalError('')
    void runValidation(preview, nextCoded, nextUncoded, true)
      .then(() => { setRulesOpen(false) })
      .catch((reason: Error) => setLocalError(reason.message))
      .finally(() => setSubmitting(false))
  }

  const handleRevalidate = () => {
    if (!preview || submitting || loading || busy) return
    stopAiShorten()
    setSubmitting(true)
    setLocalError('')
    void runValidation(preview)
      .catch((reason: Error) => setLocalError(reason.message))
      .finally(() => setSubmitting(false))
  }

  const handleConfirm = async () => {
    if (submitting || loading || busy) return
    stopAiShorten()
    setSubmitting(true)
    setLocalError('')
    try {
      let activePreview = preview
      if (!activePreview || isDirty) {
        activePreview = await runValidation(activePreview)
        if (activePreview.validItems === 0) {
          setLocalError('当前没有可执行的重命名项目，请修正冲突后再确认。')
          return
        }
      }
      if (activePreview.validItems === 0) {
        setLocalError('当前没有可执行的重命名项目，请修正冲突后再确认。')
        return
      }
      const excludedMediaFileIds = activePreview.items
        .filter((item) => uncheckedIds.has(item.mediaFileId))
        .map((item) => item.mediaFileId)
      const hasCheckedValid = activePreview.items.some((item) => item.valid && !uncheckedIds.has(item.mediaFileId))
      if (!hasCheckedValid) {
        setLocalError('请至少勾选一项可执行的重命名项目。')
        return
      }
      const chosenLearnRules = learnSuggestions.filter((rule) => selectedLearnKeys.has(learnRuleKey(rule)))
      const result = await bridge.executeOrganizer(activePreview.taskId, activePreview.confirmationToken, {
        syncCleanTitles: hasUncodedOrEdited && syncCleanTitles,
        linkDetectedActors: detectedActorCount > 0 && linkDetectedActors,
        learnRules: chosenLearnRules.length > 0 ? chosenLearnRules : undefined,
        skipConflicts: activePreview.conflictItems > 0,
        excludedMediaFileIds: excludedMediaFileIds.length > 0 ? excludedMediaFileIds : undefined,
      })
      previewTrackerRef.current.markExecuted(activePreview.taskId)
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

  const startEditing = (mediaFileId: number, currentValue: string) => {
    if (working) return
    setEditingId(mediaFileId)
    setEditingDraft(currentValue)
  }

  const commitInlineEdit = (item: OrganizerItem) => {
    const trimmed = editingDraft.trim()
    const fallback = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
    setEditedNames((prev) => ({ ...prev, [item.mediaFileId]: trimmed || fallback }))
    setEditingId(null)
    setEditingDraft('')
    if (localError) setLocalError('')
  }

  const cancelInlineEdit = () => {
    setEditingId(null)
    setEditingDraft('')
  }

  const resetAllEdits = () => {
    if (!preview || working) return
    const next: Record<number, string> = {}
    for (const item of preview.items) {
      next[item.mediaFileId] = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
    }
    setEditedNames(next)
    setEditingId(null)
    setEditingDraft('')
    setLocalError('')
  }

  const working = loading || busy || submitting
  const displayError = localError || error

  const allItems = preview?.items ?? []
  const alreadyRenamedCount = preview?.alreadyRenamedCount ?? 0
  const allAlreadyRenamed = Boolean(preview) && allItems.length === 0 && alreadyRenamedCount > 0
  const unchangedCount = allItems.filter((item) => isUnchangedRow(item)).length
  const unresolvedConflictCount = allItems.filter((item) => hasUnresolvedConflict(item)).length
  const effectiveValidCount = allItems.filter((item) => !hasUnresolvedConflict(item) && !isUnchangedRow(item)).length
  const selectedValidCount = allItems.filter((item) => !hasUnresolvedConflict(item) && !isUnchangedRow(item) && !uncheckedIds.has(item.mediaFileId)).length
  const excludedValidCount = Math.max(0, effectiveValidCount - selectedValidCount)
  const issueCount = allItems.filter((item) => hasUnresolvedConflict(item) || (item.needsManualAttention && !isUnchangedRow(item))).length
  const dirtyCount = allItems.filter((item) => (committedNames[item.mediaFileId] ?? pathBaseName(item.destinationPath)).trim() !== pathBaseName(item.destinationPath)).length

  const isItemChecked = (item: OrganizerItem) => !hasUnresolvedConflict(item) && !isUnchangedRow(item) && !uncheckedIds.has(item.mediaFileId)

  const toggleItemChecked = (item: OrganizerItem) => {
    if (working || hasUnresolvedConflict(item) || isUnchangedRow(item)) return
    setUncheckedIds((prev) => {
      const next = new Set(prev)
      if (next.has(item.mediaFileId)) next.delete(item.mediaFileId)
      else next.add(item.mediaFileId)
      return next
    })
  }

  const toggleManyChecked = (items: OrganizerItem[]) => {
    if (working) return
    const selectable = items.filter((item) => !hasUnresolvedConflict(item) && !isUnchangedRow(item))
    if (selectable.length === 0) return
    const allChecked = selectable.every((item) => !uncheckedIds.has(item.mediaFileId))
    setUncheckedIds((prev) => {
      const next = new Set(prev)
      for (const item of selectable) {
        if (allChecked) next.add(item.mediaFileId)
        else next.delete(item.mediaFileId)
      }
      return next
    })
  }

  const gibberishPrefix = renameSettings?.gibberishPrefix || '短视频'
  const actionableItems = useMemo(
    () => (showUnchanged ? allItems : allItems.filter((item) => !isUnchangedRow(item))),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [allItems, showUnchanged, committedNames],
  )
  const allGrouped = useMemo(
    () => groupOrganizerPreviewItems(actionableItems, gibberishPrefix),
    [actionableItems, gibberishPrefix],
  )
  const effectiveFilterMode = (
    (filterMode === 'shortVideo' && allGrouped.shortVideo.length === 0)
    || (filterMode === 'shortened' && allGrouped.shortened.length === 0)
    || (filterMode === 'coded' && allGrouped.coded.length === 0)
    || (filterMode === 'issue' && issueCount === 0)
  ) ? 'all' : filterMode

  const visibleItems = effectiveFilterMode === 'shortVideo'
    ? allGrouped.shortVideo
    : effectiveFilterMode === 'shortened'
      ? allGrouped.shortened
      : effectiveFilterMode === 'coded'
        ? allGrouped.coded
        : effectiveFilterMode === 'issue'
          ? allItems.filter((item) => hasUnresolvedConflict(item) || (item.needsManualAttention && !isUnchangedRow(item)))
          : actionableItems

  const visibleGrouped = useMemo(
    () => groupOrganizerPreviewItems(visibleItems, gibberishPrefix),
    [visibleItems, gibberishPrefix],
  )
  const visibleSelectableItems = visibleItems.filter((item) => !hasUnresolvedConflict(item) && !isUnchangedRow(item))
  const visibleCheckedCount = visibleSelectableItems.filter((item) => !uncheckedIds.has(item.mediaFileId)).length
  const visibleAllChecked = visibleSelectableItems.length > 0 && visibleCheckedCount === visibleSelectableItems.length
  const visibleSomeChecked = visibleCheckedCount > 0 && visibleCheckedCount < visibleSelectableItems.length

  const canConfirm = Boolean(preview) && ((isDirty && allItems.some((item) => !uncheckedIds.has(item.mediaFileId))) || selectedValidCount > 0)

  const softBadgeSx = (tone: 'success' | 'error' | 'warning' | 'primary' | 'info' | 'default') => ({
    px: 1,
    py: 0.25,
    borderRadius: 1,
    fontSize: 12,
    fontWeight: tone === 'error' || tone === 'primary' ? 600 : 500,
    lineHeight: 1.4,
    color: tone === 'default' ? theme.palette.text.secondary : theme.palette[tone].main,
    bgcolor: tone === 'default' ? alpha(theme.palette.text.primary, 0.06) : alpha(theme.palette[tone].main, 0.12),
    border: `1px solid ${tone === 'default' ? theme.palette.divider : alpha(theme.palette[tone].main, 0.3)}`,
    whiteSpace: 'nowrap' as const,
  })

  const renderBucketSection = (
    key: string,
    items: OrganizerItem[],
    title: string,
    stableSubtitle: string,
    tone: 'info' | 'warning' | 'primary',
    collapsed: boolean,
    onToggleCollapse: () => void,
    hasTopBorder: boolean,
  ) => {
    if (items.length === 0) return null
    const conflictCount = items.filter((item) => hasUnresolvedConflict(item)).length
    const selectableItems = items.filter((item) => !hasUnresolvedConflict(item) && !isUnchangedRow(item))
    const checkedCount = selectableItems.filter((item) => !uncheckedIds.has(item.mediaFileId)).length
    const bucketAllChecked = selectableItems.length > 0 && checkedCount === selectableItems.length
    const bucketSomeChecked = checkedCount > 0 && checkedCount < selectableItems.length
    return (
      <Box key={key}>
        <Box
          sx={{
            width: '100%',
            display: 'flex',
            alignItems: 'center',
            px: 1,
            pr: 2,
            borderTop: hasTopBorder ? 1 : 0,
            borderBottom: 1,
            borderColor: 'divider',
            bgcolor: tone === 'primary' ? 'action.hover' : alpha(theme.palette[tone].main, 0.08),
          }}
        >
          <Tooltip title={selectableItems.length === 0 ? '该分组无可勾选项' : bucketAllChecked ? '取消勾选本组' : '全选本组'}>
            <span>
              <Checkbox
                size="small"
                checked={bucketAllChecked}
                indeterminate={bucketSomeChecked}
                disabled={working || selectableItems.length === 0}
                onChange={() => toggleManyChecked(items)}
                slotProps={{ input: { 'aria-label': `选择${title}` } }}
                sx={{ p: 0.5, mr: 0.25 }}
              />
            </span>
          </Tooltip>
          <Box
            component="button"
            type="button"
            onClick={onToggleCollapse}
            sx={{
              flex: 1,
              minWidth: 0,
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'space-between',
              py: 0.75,
              border: 0,
              bgcolor: 'transparent',
              cursor: 'pointer',
              textAlign: 'left',
              font: 'inherit',
            }}
          >
            <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
              <Box sx={{ width: 7, height: 7, borderRadius: '50%', bgcolor: `${tone}.main`, flexShrink: 0 }} />
              <Typography variant="caption" sx={{ fontWeight: 600, color: 'text.primary' }}>
                {title} ({items.length})
              </Typography>
              {checkedCount < selectableItems.length && (
                <Typography variant="caption" color="text.secondary">
                  已选 {checkedCount}/{selectableItems.length}
                </Typography>
              )}
              {conflictCount > 0 ? (
                <Box component="span" sx={softBadgeSx('error')}>
                  {conflictCount} 项冲突
                </Box>
              ) : (
                <Typography variant="caption" color="text.secondary">
                  {stableSubtitle}
                </Typography>
              )}
            </Stack>
            <Stack direction="row" spacing={0.25} sx={{ alignItems: 'center', color: 'text.secondary', flexShrink: 0 }}>
              <Typography variant="caption">{collapsed ? '展开' : '收起'}</Typography>
              <ExpandMoreRoundedIcon
                sx={{
                  fontSize: 16,
                  transform: collapsed ? 'none' : 'rotate(180deg)',
                  transition: 'transform 150ms',
                }}
              />
            </Stack>
          </Box>
        </Box>
        <Collapse in={!collapsed}>
          <Stack divider={<Divider />}>
            {items.map(renderRow)}
          </Stack>
        </Collapse>
      </Box>
    )
  }

  const renderRow = (item: OrganizerItem) => {
    const initialValue = initialDrafts[item.mediaFileId] ?? pathBaseName(item.destinationPath)
    const serverDestName = pathBaseName(item.destinationPath)
    const currentValue = (editedNames[item.mediaFileId] ?? serverDestName)
    const isModified = currentValue !== initialValue
    const itemDirty = currentValue.trim() !== serverDestName
    const unchanged = isUnchangedRow(item)
    const hasConflict = Boolean(item.conflict && !itemDirty && !unchanged)
    const isEditing = editingId === item.mediaFileId
    const checked = isItemChecked(item)
    const recoveredOriginalTitle = Boolean(item.reason?.includes('已从原始文件名恢复标题'))
    const preservedTagNotice = item.reason
      ?.split('；')
      .find((part) => part.startsWith('保留旧名标签：'))

    return (
      <Box
        key={item.mediaFileId}
        sx={{
          display: 'flex',
          alignItems: 'flex-start',
          gap: 0.75,
          pl: 1,
          pr: 2,
          py: 1,
          opacity: unchanged ? 0.65 : !hasConflict && !checked ? 0.58 : 1,
          bgcolor: hasConflict
            ? alpha(theme.palette.error.main, 0.06)
            : isModified
              ? alpha(theme.palette.primary.main, 0.05)
              : 'transparent',
          '&:hover .lmm-rename-edit-btn': { opacity: 1 },
        }}
      >
        <Tooltip title={unchanged ? '源路径与目标路径一致，无需修改' : hasConflict ? '存在冲突，需先微调文件名或自动跳过' : checked ? '取消勾选则不重命名此文件' : '勾选此文件加入重命名'}>
          <span>
            <Checkbox
              size="small"
              checked={checked}
              disabled={working || hasConflict || unchanged}
              onChange={() => toggleItemChecked(item)}
              slotProps={{ input: { 'aria-label': `选择重命名 ${pathBaseName(item.sourcePath)}` } }}
              sx={{ p: 0.5, mt: -0.15 }}
            />
          </span>
        </Tooltip>

        <Box sx={{ flex: 1, minWidth: 0 }}>
          <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
            <Tooltip title={formatVisiblePath(item.sourcePath)}>
              <Typography variant="caption" color="text.secondary" sx={{ overflowWrap: 'anywhere', fontSize: 12.5 }}>
                {pathBaseName(item.sourcePath)}
              </Typography>
            </Tooltip>
            <Stack direction="row" spacing={0.5} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
              {unchanged && <Box component="span" sx={softBadgeSx('default')}>无需修改</Box>}
              {hasConflict && <Box component="span" sx={softBadgeSx('error')}>冲突</Box>}
              {!hasConflict && !unchanged && !checked && <Box component="span" sx={softBadgeSx('default')}>不重命名</Box>}
              {recoveredOriginalTitle && (
                <Tooltip title={item.reason ?? ''}>
                  <Box component="span" sx={softBadgeSx('info')}>恢复原名</Box>
                </Tooltip>
              )}
              {item.needsManualAttention && !isModified && !unchanged && <Box component="span" sx={softBadgeSx('warning')}>建议微调</Box>}
              {item.detectedActorName && <Box component="span" sx={softBadgeSx('success')}>识别演员：{item.detectedActorName}</Box>}
              {(item.aiRecommended || aiRecommendedIds.has(item.mediaFileId)) && !isModified && (
                <Box component="span" sx={softBadgeSx('primary')}>AI 推荐命名</Box>
              )}
              {isModified && <Box component="span" sx={softBadgeSx('primary')}>{itemDirty ? '已修改（待校验）' : '已手动定制'}</Box>}
            </Stack>
          </Stack>

          {isEditing ? (
            <Stack direction="row" spacing={1} sx={{ alignItems: 'center', mt: 0.75 }}>
              <TextField
                inputRef={editingInputRef}
                size="small"
                fullWidth
                value={editingDraft}
                disabled={working}
                onChange={(event) => setEditingDraft(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') {
                    event.preventDefault()
                    commitInlineEdit(item)
                  } else if (event.key === 'Escape') {
                    event.stopPropagation()
                    event.preventDefault()
                    cancelInlineEdit()
                  }
                }}
                slotProps={{ htmlInput: { 'aria-label': `编辑新文件名 ${pathBaseName(item.sourcePath)}` } }}
                sx={{ '& .MuiInputBase-input': { py: 0.6, fontSize: 13 } }}
              />
              <Button
                size="small"
                variant="contained"
                disabled={working}
                onClick={() => commitInlineEdit(item)}
                sx={{ flexShrink: 0, minWidth: 56 }}
              >
                完成
              </Button>
            </Stack>
          ) : (
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.75, mt: 0.4 }}>
              <ArrowForwardRoundedIcon sx={{ fontSize: 15, color: 'primary.main', flexShrink: 0 }} />
              <Typography
                component="button"
                type="button"
                onClick={() => startEditing(item.mediaFileId, currentValue)}
                title="点击修改新文件名"
                sx={{
                  p: 0,
                  border: 0,
                  background: 'none',
                  textAlign: 'left',
                  font: 'inherit',
                  fontSize: 13.5,
                  fontWeight: 600,
                  color: 'text.primary',
                  overflowWrap: 'anywhere',
                  cursor: working ? 'default' : 'pointer',
                  '&:hover': working ? undefined : { color: 'primary.main' },
                }}
              >
                {currentValue}
              </Typography>
              <Tooltip title="编辑文件名">
                <span>
                  <IconButton
                    size="small"
                    disabled={working}
                    className="lmm-rename-edit-btn"
                    onClick={() => startEditing(item.mediaFileId, currentValue)}
                    sx={{ p: 0.35, opacity: 0.45, flexShrink: 0 }}
                  >
                    <EditRoundedIcon sx={{ fontSize: 14 }} />
                  </IconButton>
                </span>
              </Tooltip>
              {isModified && (
                <Tooltip title="恢复建议文件名">
                  <span>
                    <IconButton
                      size="small"
                      disabled={working}
                      onClick={() => {
                        setEditedNames((prev) => ({ ...prev, [item.mediaFileId]: initialValue }))
                        if (editingId === item.mediaFileId) cancelInlineEdit()
                      }}
                      sx={{ p: 0.35, flexShrink: 0 }}
                    >
                      <RestartAltRoundedIcon sx={{ fontSize: 15 }} />
                    </IconButton>
                  </span>
                </Tooltip>
              )}
            </Box>
          )}

          {preservedTagNotice && (
            <Typography variant="caption" color="info.main" sx={{ display: 'block', mt: 0.3 }}>
              {preservedTagNotice}
            </Typography>
          )}

          {uniqueDirectories.length > 1 && (
            <Typography variant="caption" color="text.disabled" sx={{ display: 'block', mt: 0.35, overflowWrap: 'anywhere' }}>
              目录：{formatVisibleDir(item.destinationPath)}
            </Typography>
          )}

          {unchanged && (
            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.3 }}>
              源路径与目标路径一致，无需修改；如需改名可点击右侧铅笔图标。
            </Typography>
          )}

          {hasConflict && (
            <Box sx={{ mt: 0.4 }}>
              <Typography variant="caption" color="error.main" sx={{ display: 'block', fontWeight: 500 }}>
                {item.conflict}
              </Typography>
              <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.15 }}>
                {item.conflict?.includes('源文件不存在')
                  ? '提示：该记录对应的旧文件已不在磁盘上，建议先在「媒体库」重新扫描或点击「清理缺失记录」；本次可直接跳过继续重命名其余文件。'
                  : (item.conflict?.includes('目标已存在') || item.conflict?.includes('重复目标路径') || item.conflict?.includes('已有相同目标路径'))
                    ? '提示：可点击上方新文件名手动微调，或直接跳过冲突项先重命名其余文件。'
                    : '提示：可点击上方新文件名手动微调，或直接跳过该冲突项执行其余文件。'}
              </Typography>
            </Box>
          )}
        </Box>
      </Box>
    )
  }

  return (
    <Dialog open={open} onClose={working ? undefined : onClose} maxWidth="md" fullWidth>
      <DialogTitle sx={{ px: 2, py: 1.25 }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
          <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
            <Typography variant="subtitle1" component="span" sx={{ fontWeight: 700 }}>
              {kind === 'move' ? '批量移动与重命名预览' : mode === 'batch' ? '批量重命名预览' : '重命名预览'}
            </Typography>
            {preview && !loading && (
              <>
                <Box
                  component="span"
                  sx={{
                    ...softBadgeSx(
                      allAlreadyRenamed
                        ? 'success'
                        : unresolvedConflictCount > 0
                          ? 'error'
                          : effectiveValidCount === 0
                            ? 'warning'
                            : 'success',
                    ),
                    borderRadius: 999,
                    px: 1.25,
                  }}
                >
                  {allAlreadyRenamed
                    ? `已符合规则（${alreadyRenamedCount} 项无需重命名）`
                    : unresolvedConflictCount > 0
                      ? `${effectiveValidCount} 项可执行 · ${unresolvedConflictCount} 项冲突`
                      : effectiveValidCount === 0
                        ? '0 项可执行'
                        : modifiedCount > 0
                          ? `${effectiveValidCount} 项可执行 · 已微调 ${modifiedCount} 项`
                          : `${effectiveValidCount} 项可执行`}
                </Box>
                {!allAlreadyRenamed && alreadyRenamedCount > 0 && (
                  <Box component="span" sx={{ ...softBadgeSx('primary'), borderRadius: 999, px: 1.25 }}>
                    已跳过 {alreadyRenamedCount} 项已重命名
                  </Box>
                )}
                {!allAlreadyRenamed && unchangedCount > 0 && (
                  <Box component="span" sx={{ ...softBadgeSx('default'), borderRadius: 999, px: 1.25 }}>
                    无需修改 {unchangedCount} 项
                  </Box>
                )}
              </>
            )}
          </Stack>
          <Button
            size="small"
            variant="outlined"
            color="inherit"
            startIcon={<TuneRoundedIcon sx={{ fontSize: 16 }} />}
            endIcon={<ExpandMoreRoundedIcon sx={{ fontSize: 16, transform: rulesOpen ? 'rotate(180deg)' : 'none', transition: 'transform 150ms' }} />}
            onClick={() => setRulesOpen((prev) => !prev)}
            disabled={working && !preview}
            sx={{ borderColor: 'divider', color: 'text.secondary', py: 0.35 }}
          >
            调整规则
          </Button>
        </Stack>
      </DialogTitle>

      <DialogContent dividers sx={{ p: 0 }}>
        <Collapse in={rulesOpen}>
          <Box sx={{ px: 2, py: 1.25, bgcolor: 'action.hover', borderBottom: 1, borderColor: 'divider' }}>
            <Stack spacing={1.25}>
              <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 1fr' }, gap: 1.25 }}>
                <TextField
                  size="small"
                  label="有番号规则"
                  value={renameTemplateDisplay(draftCodedTemplate, activeSeparator)}
                  disabled={working}
                  onChange={(event) => setDraftCodedTemplate(renameTemplateValue(event.target.value))}
                />
                <TextField
                  size="small"
                  label="无番号规则"
                  value={renameTemplateDisplay(draftUncodedTemplate, activeSeparator)}
                  disabled={working}
                  onChange={(event) => setDraftUncodedTemplate(renameTemplateValue(event.target.value))}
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
                  />
                  <Button
                    variant="outlined"
                    startIcon={<FolderOpenRoundedIcon />}
                    disabled={working}
                    onClick={() => void onChooseDestination?.()}
                    sx={{ flexShrink: 0 }}
                  >
                    选择文件夹
                  </Button>
                </Stack>
              )}
              <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                <Typography variant="caption" color="text.secondary">
                  仅对本次生效；长期默认可在「设置 → 重命名」修改
                </Typography>
                <Button
                  size="small"
                  variant="outlined"
                  disabled={working || movieIds.length === 0}
                  onClick={preview ? handleApplyRules : () => (onGeneratePreview ? onGeneratePreview() : handleApplyRules())}
                >
                  应用规则
                </Button>
              </Stack>
            </Stack>
          </Box>
        </Collapse>

        {loading && (
          <Box sx={{ display: 'flex', alignItems: 'center', gap: 1.25, px: 2, py: 3 }}>
            <CircularProgress size={20} />
            <Typography variant="body2" color="text.secondary">正在按规则生成预览并校验目标冲突…</Typography>
          </Box>
        )}

        {displayError && (
          <Box sx={{ px: 2, pt: 1.5, pb: preview && !loading ? 0.5 : 1.5 }}>
            <Alert severity="error">{displayError}</Alert>
          </Box>
        )}

        {preview && !loading && (
          <Box>
            {preview.warnings
              .filter((w) => !w.startsWith('执行前会再次校验'))
              .map((warning) => (
                <Box key={warning} sx={{ px: 2, pt: 1 }}>
                  <Alert severity="warning">{warning}</Alert>
                </Box>
              ))}

            {allAlreadyRenamed ? (
              <Box sx={{ px: 2, py: 2 }}>
                <Alert severity="success">
                  所选 {alreadyRenamedCount} 项文件名均已符合当前重命名规则，已自动跳过，无需重复重命名。如需更换命名格式，可点击右上角「调整规则」。
                </Alert>
              </Box>
            ) : (
              <>
                {alreadyRenamedCount > 0 && (
                  <Box sx={{ px: 2, pt: 1, pb: 0.75 }}>
                    <Alert severity="info">
                      已自动跳过 {alreadyRenamedCount} 项已符合当前规则的文件（无需重复重命名），下方仅展示需要改名的文件。
                    </Alert>
                  </Box>
                )}

                {(aiEnrichProgress.running || aiEnrichProgress.applied > 0) && (
                  <Box
                    sx={{
                      px: 2,
                      py: 0.75,
                      display: 'flex',
                      alignItems: 'center',
                      justifyContent: 'space-between',
                      gap: 1,
                      bgcolor: alpha(theme.palette.primary.main, 0.06),
                      borderBottom: 1,
                      borderColor: 'divider',
                    }}
                  >
                    <Stack direction="row" spacing={1} sx={{ alignItems: 'center', minWidth: 0 }}>
                      {aiEnrichProgress.running && <CircularProgress size={14} />}
                      <Typography variant="caption" color="text.secondary">
                        {aiEnrichProgress.running
                          ? `正在后台获取 AI 推荐命名（${aiEnrichProgress.done}/${aiEnrichProgress.total}，已更新 ${aiEnrichProgress.applied} 项）…`
                          : aiEnrichProgress.stopped
                            ? `已停止后台 AI 命名，已应用 ${aiEnrichProgress.applied} 项 AI 推荐命名。`
                            : `AI 已优化 ${aiEnrichProgress.applied} 项无番号片名（其余按本地规则命名）。`}
                      </Typography>
                    </Stack>
                    {aiEnrichProgress.running && (
                      <Button size="small" variant="text" onClick={stopAiShorten} sx={{ flexShrink: 0, minWidth: 0 }}>
                        停止
                      </Button>
                    )}
                  </Box>
                )}

                <Box
                  sx={{
                    position: 'sticky',
                    top: 0,
                    zIndex: 2,
                    display: 'flex',
                    flexWrap: 'wrap',
                    alignItems: 'center',
                    justifyContent: 'space-between',
                    gap: 1,
                    pl: 1,
                    pr: 2,
                    py: 0.9,
                    bgcolor: 'background.paper',
                    borderBottom: 1,
                    borderColor: 'divider',
                  }}
                >
                  <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', minWidth: 0 }}>
                    {visibleSelectableItems.length > 0 && (
                      <Tooltip title={visibleAllChecked ? '取消勾选当前列表' : '全选当前列表'}>
                        <Stack direction="row" spacing={0.25} sx={{ alignItems: 'center', flexShrink: 0 }}>
                          <Checkbox
                            size="small"
                            checked={visibleAllChecked}
                            indeterminate={visibleSomeChecked}
                            disabled={working}
                            onChange={() => toggleManyChecked(visibleItems)}
                            slotProps={{ input: { 'aria-label': '全选当前预览列表' } }}
                            sx={{ p: 0.5 }}
                          />
                          <Typography variant="caption" color="text.secondary" sx={{ whiteSpace: 'nowrap' }}>
                            已选 {selectedValidCount}/{effectiveValidCount}
                          </Typography>
                        </Stack>
                      </Tooltip>
                    )}
                    <Tooltip title={uniqueDirectories.length > 1 ? uniqueDirectories.join('\n') : (uniqueDirectories[0] ?? '')}>
                      <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', minWidth: 0, ml: 0.5 }}>
                        <FolderRoundedIcon sx={{ fontSize: 16, color: 'text.secondary', flexShrink: 0 }} />
                        <Typography variant="caption" color="text.secondary" noWrap>
                          {uniqueDirectories.length <= 1
                            ? `目录：${uniqueDirectories[0] || '原目录'}`
                            : `涉及 ${uniqueDirectories.length} 个目录`}
                        </Typography>
                      </Stack>
                    </Tooltip>
                  </Stack>

                  {allItems.length > 0 && (
                    <Stack direction="row" spacing={0.5} useFlexGap sx={{ flexWrap: 'wrap', flexShrink: 0 }}>
                      <Button
                        size="small"
                        onClick={() => setFilterMode('all')}
                        sx={{
                          px: 1,
                          py: 0.25,
                          minWidth: 0,
                          fontSize: 12,
                          fontWeight: effectiveFilterMode === 'all' ? 600 : 400,
                          color: effectiveFilterMode === 'all' ? 'primary.main' : 'text.secondary',
                          bgcolor: effectiveFilterMode === 'all' ? alpha(theme.palette.primary.main, 0.12) : 'transparent',
                        }}
                      >
                        全部 ({actionableItems.length})
                      </Button>
                      {unchangedCount > 0 && (
                        <Chip
                          size="small"
                          clickable
                          variant={showUnchanged ? 'filled' : 'outlined'}
                          color="default"
                          label={showUnchanged ? `隐藏无需修改 (${unchangedCount})` : `显示无需修改 (${unchangedCount})`}
                          onClick={() => setShowUnchanged((prev) => !prev)}
                          sx={{ height: 24, fontSize: 11.5 }}
                        />
                      )}
                      {allGrouped.shortVideo.length > 0 && (
                        <Button
                          size="small"
                          onClick={() => {
                            setFilterMode('shortVideo')
                            setShortVideoCollapsed(false)
                          }}
                          sx={{
                            px: 1,
                            py: 0.25,
                            minWidth: 0,
                            fontSize: 12,
                            gap: 0.5,
                            fontWeight: effectiveFilterMode === 'shortVideo' ? 600 : 400,
                            color: effectiveFilterMode === 'shortVideo' ? 'info.main' : 'text.secondary',
                            bgcolor: effectiveFilterMode === 'shortVideo' ? alpha(theme.palette.info.main, 0.14) : 'transparent',
                          }}
                        >
                          <Box component="span" sx={{ width: 6, height: 6, borderRadius: '50%', bgcolor: 'info.main' }} />
                          短视频 ({allGrouped.shortVideo.length})
                        </Button>
                      )}
                      {allGrouped.shortened.length > 0 && (
                        <Button
                          size="small"
                          onClick={() => {
                            setFilterMode('shortened')
                            setShortenedCollapsed(false)
                          }}
                          sx={{
                            px: 1,
                            py: 0.25,
                            minWidth: 0,
                            fontSize: 12,
                            gap: 0.5,
                            fontWeight: effectiveFilterMode === 'shortened' ? 600 : 400,
                            color: effectiveFilterMode === 'shortened' ? 'warning.main' : 'text.secondary',
                            bgcolor: effectiveFilterMode === 'shortened' ? alpha(theme.palette.warning.main, 0.14) : 'transparent',
                          }}
                        >
                          <Box component="span" sx={{ width: 6, height: 6, borderRadius: '50%', bgcolor: 'warning.main' }} />
                          标题缩写 ({allGrouped.shortened.length})
                        </Button>
                      )}
                      {allGrouped.coded.length > 0 && (
                        <Button
                          size="small"
                          onClick={() => {
                            setFilterMode('coded')
                            setCodedCollapsed(false)
                          }}
                          sx={{
                            px: 1,
                            py: 0.25,
                            minWidth: 0,
                            fontSize: 12,
                            gap: 0.5,
                            fontWeight: effectiveFilterMode === 'coded' ? 600 : 400,
                            color: effectiveFilterMode === 'coded' ? 'primary.main' : 'text.secondary',
                            bgcolor: effectiveFilterMode === 'coded' ? alpha(theme.palette.primary.main, 0.14) : 'transparent',
                          }}
                        >
                          <Box component="span" sx={{ width: 6, height: 6, borderRadius: '50%', bgcolor: 'primary.main' }} />
                          标准番号 ({allGrouped.coded.length})
                        </Button>
                      )}
                      {issueCount > 0 && (
                        <Button
                          size="small"
                          onClick={() => {
                            setFilterMode('issue')
                            setShortVideoCollapsed(false)
                            setShortenedCollapsed(false)
                            setCodedCollapsed(false)
                          }}
                          sx={{
                            px: 1,
                            py: 0.25,
                            minWidth: 0,
                            fontSize: 12,
                            gap: 0.5,
                            fontWeight: effectiveFilterMode === 'issue' ? 600 : 400,
                            color: effectiveFilterMode === 'issue' ? 'error.main' : 'text.secondary',
                            bgcolor: effectiveFilterMode === 'issue' ? alpha(theme.palette.error.main, 0.12) : 'transparent',
                          }}
                        >
                          <Box component="span" sx={{ width: 6, height: 6, borderRadius: '50%', bgcolor: 'error.main' }} />
                          仅看异常 ({issueCount})
                        </Button>
                      )}
                    </Stack>
                  )}
                </Box>
              </>
            )}

            {!showUnchanged && effectiveValidCount === 0 && unresolvedConflictCount === 0 && unchangedCount > 0 && (
              <Box sx={{ px: 2, py: 2.5 }}>
                <Alert severity="info">
                  当前 {unchangedCount} 项文件的源路径与目标路径完全一致（无需修改），已默认隐藏。可点击上方「显示无需修改 ({unchangedCount})」查看或微调名称。
                </Alert>
              </Box>
            )}

            {renderBucketSection(
              'shortVideo',
              visibleGrouped.shortVideo,
              '短视频编号 · 自动编号',
              '乱码 / 纯数字 / 占位名',
              'info',
              shortVideoCollapsed,
              () => setShortVideoCollapsed((prev) => !prev),
              false,
            )}
            {renderBucketSection(
              'shortened',
              visibleGrouped.shortened,
              '标题缩写 · 无番号精简',
              '优先核对',
              'warning',
              shortenedCollapsed,
              () => setShortenedCollapsed((prev) => !prev),
              visibleGrouped.shortVideo.length > 0,
            )}
            {renderBucketSection(
              'coded',
              visibleGrouped.coded,
              '标准番号 · 标准规则',
              '规则稳定',
              'primary',
              codedCollapsed,
              () => setCodedCollapsed((prev) => !prev),
              visibleGrouped.shortVideo.length > 0 || visibleGrouped.shortened.length > 0,
            )}

            {(hasUncodedOrEdited || detectedActorCount > 0) && (
              <Box sx={{ px: 2, py: 0.75, bgcolor: 'action.hover', borderTop: 1, borderColor: 'divider' }}>
                <Stack direction="row" spacing={2} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                  {hasUncodedOrEdited && (
                    <FormControlLabel
                      sx={{ m: 0 }}
                      control={<Checkbox size="small" checked={syncCleanTitles} onChange={(event) => setSyncCleanTitles(event.target.checked)} sx={{ py: 0.25 }} />}
                      label={<Typography variant="caption">同步精简标题回影片资料</Typography>}
                    />
                  )}
                  {detectedActorCount > 0 && (
                    <FormControlLabel
                      sx={{ m: 0 }}
                      control={<Checkbox size="small" checked={linkDetectedActors} onChange={(event) => setLinkDetectedActors(event.target.checked)} sx={{ py: 0.25 }} />}
                      label={<Typography variant="caption">自动关联识别到的演员 ({detectedActorCount})</Typography>}
                    />
                  )}
                </Stack>
              </Box>
            )}

            {learnSuggestions.length > 0 && (
              <Box sx={{ px: 2, py: 1, borderTop: 1, borderColor: 'divider' }}>
                <Paper variant="outlined" sx={{ p: 1, borderRadius: 1.5, borderColor: 'primary.main' }}>
                  <Typography variant="caption" color="primary.main" sx={{ display: 'block', fontWeight: 700, mb: 0.75 }}>
                    检测到你手工精简了文件名 — 点击勾选即可让软件记住这些规则：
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
              </Box>
            )}
          </Box>
        )}
      </DialogContent>

      <DialogActions sx={{ px: 2, py: 1.25, justifyContent: 'space-between', flexWrap: 'wrap', gap: 1 }}>
        <Typography variant="caption" color="text.secondary">
          {allAlreadyRenamed
            ? '所选文件均已符合规则，无需改动磁盘文件'
            : isDirty
              ? `已修改 ${dirtyCount} 项，确认时将自动校验`
              : excludedValidCount > 0 && unresolvedConflictCount > 0
                ? `将跳过 ${unresolvedConflictCount} 项冲突及 ${excludedValidCount} 项未勾选项，重命名其余 ${selectedValidCount} 项`
                : excludedValidCount > 0
                  ? `已取消 ${excludedValidCount} 项，确认将重命名其余 ${selectedValidCount} 项`
                  : unresolvedConflictCount > 0 && selectedValidCount > 0
                    ? `将跳过 ${unresolvedConflictCount} 项冲突，仅重命名其余 ${selectedValidCount} 项`
                    : selectedValidCount === 0 && effectiveValidCount > 0
                      ? '请至少勾选一项要重命名的文件'
                      : '尚未改动磁盘文件'}
        </Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          {modifiedCount > 0 && (
            <Button size="small" variant="outlined" color="inherit" disabled={working} onClick={resetAllEdits}>
              全部恢复
            </Button>
          )}
          {preview && isDirty && (
            <Button size="small" variant="outlined" disabled={working} onClick={handleRevalidate}>
              重新校验
            </Button>
          )}
          {!preview && onGeneratePreview && (
            <Button size="small" variant="outlined" disabled={working || movieIds.length === 0} onClick={onGeneratePreview}>
              生成预览
            </Button>
          )}
          <Button size="small" disabled={working} onClick={onClose}>
            取消
          </Button>
          <Button
            size="small"
            variant="contained"
            disabled={working || !canConfirm}
            onClick={() => void handleConfirm()}
          >
            {submitting
              ? '处理中…'
              : allAlreadyRenamed
                ? '无需重命名'
                : !isDirty && effectiveValidCount === 0
                  ? (unresolvedConflictCount > 0 ? `无可执行项（${unresolvedConflictCount} 项冲突）` : '无可执行项')
                  : !isDirty && selectedValidCount === 0
                    ? '请至少勾选 1 项'
                    : isDirty
                      ? (unresolvedConflictCount > 0 ? '校验并重命名（跳过剩余冲突）' : '校验并确认重命名')
                      : unresolvedConflictCount > 0
                        ? `跳过 ${unresolvedConflictCount} 项冲突，执行其余 ${selectedValidCount} 项`
                        : (allItems.length > 1 || excludedValidCount > 0)
                          ? `确认重命名 (已选 ${selectedValidCount} 项)`
                          : '确认重命名'}
          </Button>
        </Stack>
      </DialogActions>
    </Dialog>
  )
}
