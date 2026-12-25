import { Alert, Box, Button, Checkbox, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, Stack, Switch, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import type { SafeDeleteClassifyResult, SafeDeleteLaunchResult, SafeDeletePreview, SafeDeletePreviewCommand } from '@/types/media'
import { bridge } from '@/services/bridge'
import { formatVisiblePath, useVisiblePathMappings } from '@/services/visiblePath'

type DeleteStepKind = 'writable' | 'readonly'

interface StepPlan {
  kind: DeleteStepKind
  movieIds: number[]
  mode: 'metadata' | 'media' | 'permanent'
}

export function SafeDeleteDialog({ command, onClose, onLaunched }: {
  command?: SafeDeletePreviewCommand
  onClose: () => void
  onLaunched: (result: SafeDeleteLaunchResult) => void
}) {
  useVisiblePathMappings()
  const [steps, setSteps] = useState<StepPlan[]>([])
  const [stepIndex, setStepIndex] = useState(0)
  const [preview, setPreview] = useState<SafeDeletePreview>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [batchCloudConfirmed, setBatchCloudConfirmed] = useState(false)
  // Read-only metadata removal switches: ignore future scans defaults ON; move to _LMM_待清理 defaults OFF.
  const [ignoreFutureScans, setIgnoreFutureScans] = useState(true)
  const [moveToPendingCleanup, setMoveToPendingCleanup] = useState(false)
  // Deleted code ledger switch: defaults to Settings value for Standard library delete, OFF for Read-Only removal.
  const [recordDeletedHistoryDefault, setRecordDeletedHistoryDefault] = useState(true)
  const [recordDeletedHistory, setRecordDeletedHistory] = useState(true)
  const launchedResultsRef = useRef<SafeDeleteLaunchResult[]>([])
  const executingRef = useRef(false)
  const executeStartedAt = useRef(0)
  const userVisibleStartedAt = useRef(0)

  const currentStep: StepPlan | undefined = steps[stepIndex]
  const totalSteps = steps.length
  const isMixedWizard = totalSteps > 1
  const isReadOnlyStep = currentStep?.kind === 'readonly'
  const downgraded = preview?.downgradedToDatabaseOnly === true

  // Step 0: classify selected movies into writable vs read-only libraries.
  useEffect(() => {
    setSteps([])
    setStepIndex(0)
    setPreview(undefined)
    setBusy(false)
    setError('')
    setBatchCloudConfirmed(false)
    setIgnoreFutureScans(true)
    setMoveToPendingCleanup(false)
    setRecordDeletedHistory(true)
    launchedResultsRef.current = []
    executingRef.current = false
    if (!command) return

    let active = true
    void bridge.allSettings()
      .then((settings) => {
        if (!active) return
        const enabled = settings.system?.recordDeletedMovieHistory ?? true
        setRecordDeletedHistoryDefault(enabled)
        setRecordDeletedHistory(enabled)
      })
      .catch(() => undefined)
    const buildSteps = async () => {
      setBusy(true)
      setError('')
      try {
        // Single media file deletion keeps direct single-step behavior.
        if (command.preserveMovies && command.mediaFileIds?.length) {
          if (!active) return
          setSteps([{ kind: 'writable', movieIds: command.movieIds, mode: command.mode }])
          return
        }
        const classified: SafeDeleteClassifyResult = await bridge.classifySafeDelete(command.movieIds)
        if (!active) return
        const nextSteps: StepPlan[] = []
        if (command.mode === 'metadata') {
          if (classified.readOnlyMovieIds.length > 0 && classified.writableMovieIds.length === 0) {
            nextSteps.push({ kind: 'readonly', movieIds: classified.readOnlyMovieIds, mode: 'metadata' })
          } else if (classified.readOnlyMovieIds.length > 0 && classified.writableMovieIds.length > 0) {
            nextSteps.push({ kind: 'writable', movieIds: classified.writableMovieIds, mode: 'metadata' })
            nextSteps.push({ kind: 'readonly', movieIds: classified.readOnlyMovieIds, mode: 'metadata' })
          } else {
            nextSteps.push({ kind: 'writable', movieIds: command.movieIds, mode: 'metadata' })
          }
        } else {
          if (classified.writableMovieIds.length > 0) {
            nextSteps.push({ kind: 'writable', movieIds: classified.writableMovieIds, mode: command.mode })
          }
          if (classified.readOnlyMovieIds.length > 0) {
            nextSteps.push({ kind: 'readonly', movieIds: classified.readOnlyMovieIds, mode: 'metadata' })
          }
          if (nextSteps.length === 0) {
            nextSteps.push({ kind: 'writable', movieIds: command.movieIds, mode: command.mode })
          }
        }
        setSteps(nextSteps)
      } catch (reason) {
        if (!active) return
        setError((reason as Error).message)
        setBusy(false)
      }
    }
    void buildSteps()
    return () => { active = false }
  }, [command])

  // Load preview whenever currentStep changes.
  useEffect(() => {
    if (!command || !currentStep) return
    let active = true
    setPreview(undefined)
    setBusy(true)
    setError('')
    setBatchCloudConfirmed(false)
    setRecordDeletedHistory(currentStep.kind === 'readonly' ? false : recordDeletedHistoryDefault)
    const stepCommand: SafeDeletePreviewCommand = {
      ...command,
      movieIds: currentStep.movieIds,
      mode: currentStep.mode,
      deleteDatabaseInfo: currentStep.mode === 'metadata' ? true : command.deleteDatabaseInfo,
    }
    void bridge.previewSafeDelete(stepCommand)
      .then((result) => {
        if (!active) return
        setPreview(result)
      })
      .catch((reason: Error) => {
        if (active) setError(reason.message)
      })
      .finally(() => {
        if (active) setBusy(false)
      })
    return () => { active = false }
  }, [command, currentStep])

  const finishOrAdvance = (result?: SafeDeleteLaunchResult) => {
    if (result) {
      launchedResultsRef.current = [...launchedResultsRef.current, result]
    }
    if (stepIndex + 1 < totalSteps) {
      setStepIndex(idx => idx + 1)
      return
    }
    const allResults = launchedResultsRef.current
    if (allResults.length === 0) {
      onClose()
      return
    }
    const last = allResults[allResults.length - 1]
    const totalItems = allResults.reduce((sum, item) => sum + item.totalItems, 0)
    const allTaskIds = allResults.flatMap(item => item.taskIds?.length ? item.taskIds : [item.taskId])
    onLaunched({
      ...last,
      totalItems,
      taskIds: allTaskIds,
      message: allResults.length > 1
        ? `已分步提交 ${allResults.length} 个清理任务（共 ${totalItems} 部影片）。`
        : last.message,
    })
  }

  const execute = async (deleteOriginal = downgraded ? false : preview?.deletesOriginalMedia === true) => {
    if (!preview || !command || !currentStep || executingRef.current) return
    executingRef.current = true
    setBusy(true)
    setError('')
    executeStartedAt.current = performance.now()
    userVisibleStartedAt.current = executeStartedAt.current
    const stepCommand: SafeDeletePreviewCommand = {
      ...command,
      movieIds: currentStep.movieIds,
      mode: currentStep.mode,
      deleteDatabaseInfo: currentStep.mode === 'metadata' ? true : command.deleteDatabaseInfo,
    }
    try {
      const canRecordHistory = (preview.recordableHistoryCount ?? 0) > 0
      const options = isReadOnlyStep
        ? {
            ignoreFutureScans,
            moveToPendingCleanupFolder: moveToPendingCleanup,
            recordDeletedHistory: canRecordHistory && recordDeletedHistory,
          }
        : {
            recordDeletedHistory: canRecordHistory && recordDeletedHistory,
          }
      const result = await bridge.executeSafeDelete(
        stepCommand,
        preview.confirmationToken,
        isReadOnlyStep ? false : deleteOriginal,
        options,
      )
      const executeRequestMs = Math.round(performance.now() - executeStartedAt.current)
      if (!stepCommand.preserveMovies) {
        window.dispatchEvent(new CustomEvent('lmm:delete-submitted', {
          detail: { taskId: result.taskId, movieIds: stepCommand.movieIds, startedAt: userVisibleStartedAt.current, executeRequestMs },
        }))
      }
      finishOrAdvance(result)
    } catch (reason) {
      setError((reason as Error).message)
    } finally {
      executingRef.current = false
      setBusy(false)
    }
  }

  const effectiveMode = currentStep?.mode ?? command?.mode ?? 'metadata'
  const isSingleMediaFile = Boolean(command?.preserveMovies && command?.mediaFileIds?.length)
  const deletesOriginalMedia = !isReadOnlyStep && (effectiveMode === 'permanent' || effectiveMode === 'media')
  const plannedVideos = preview?.items.flatMap((item) => item.files.filter((file) => file.kind === 'Video' && file.willDelete)) ?? []
  const cloudOpenListVideos = plannedVideos.filter((file) => file.status === 'CloudOpenList')
  const cloudOpenListPaths = Array.from(new Set(cloudOpenListVideos.map((file) => file.path)))
  const cloudOpenListPathSet = new Set(cloudOpenListPaths)
  const cloudRetainedCount = preview?.items.flatMap((item) => item.files.filter((file) => file.kind === 'Video' && file.status === 'CloudRetained')).length ?? 0
  const existingVideoPaths = Array.from(new Set(plannedVideos.filter((file) => file.exists).map((file) => file.path)))
  const actualFileCount = existingVideoPaths.length
  const localFileCount = existingVideoPaths.filter((p) => !cloudOpenListPathSet.has(p)).length
  const hasCloudOpenListDelete = cloudOpenListPaths.length > 0
  const isBatchCloudDelete = hasCloudOpenListDelete && ((currentStep?.movieIds.length ?? 0) > 1 || cloudOpenListPaths.length > 1)
  const missingRecordOnly = effectiveMode === 'permanent' && Boolean(preview) && actualFileCount === 0
  const cloudRetainedOnly = missingRecordOnly && cloudRetainedCount > 0
  const operation = isReadOnlyStep
    ? '清理只读资料库记录'
    : isSingleMediaFile
      ? (effectiveMode === 'permanent' ? '永久删除关联文件' : '将关联文件移入系统回收站')
      : (effectiveMode === 'permanent'
        ? (hasCloudOpenListDelete && localFileCount === 0 ? '删除网盘原始影片' : '永久删除原始影片')
        : effectiveMode === 'media'
          ? '移入系统回收站'
          : '仅从资料库移除')

  return <Dialog open={Boolean(command)} onClose={busy ? undefined : onClose} maxWidth="sm" fullWidth>
    <DialogTitle sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1 }}>
      <span>{downgraded ? '仅清理数据库记录（不动硬盘文件）' : `${operation}？`}</span>
      {isMixedWizard && (
        <Chip
          size="small"
          color={isReadOnlyStep ? 'info' : 'error'}
          variant="outlined"
          label={`步骤 ${stepIndex + 1} / ${totalSteps} · ${isReadOnlyStep ? '只读资料库' : '普通媒体库'}`}
          sx={{ fontWeight: 700 }}
        />
      )}
    </DialogTitle>
    <DialogContent dividers>
      <Stack spacing={2}>
        {isMixedWizard && (
          <Alert severity={isReadOnlyStep ? 'info' : 'warning'} sx={{ py: 0.6 }}>
            {isReadOnlyStep
              ? `所选影片包含只读资料库项目（本步共 ${currentStep?.movieIds.length ?? 0} 部）。只读资料库禁止直接删除磁盘原片，以下仅移除软件记录，并可按需选择扫描忽略或移至待清理文件夹。`
              : `检测到您同时选中了「普通媒体库」与「只读资料库」影片，将分两步分别确认：第 1 步先处理普通媒体库（${currentStep?.movieIds.length ?? 0} 部），完成后进入第 2 步处理只读资料库（${steps[1]?.movieIds.length ?? 0} 部）。`}
          </Alert>
        )}
        {!isMixedWizard && isReadOnlyStep && (
          <Alert severity="info" sx={{ py: 0.6 }}>
            所选 {currentStep?.movieIds.length ?? 0} 部影片均属于只读资料库，为保护原目录文件，本次只从软件中移除资料记录（不删除原片）。
          </Alert>
        )}
        {downgraded && !isReadOnlyStep && <Alert severity="warning">
          <Typography variant="body2" sx={{ fontWeight: 800 }}>系统已将本次操作降级为仅清理数据库记录，不会删除或移动硬盘上的原始视频文件。</Typography>
          {preview?.downgradeReason && <Typography variant="body2" sx={{ mt: 0.5 }}>原因：{preview.downgradeReason}</Typography>}
        </Alert>}
        {downgraded && !isReadOnlyStep && preview?.items.some(item => item.files.some(file => file.status === 'Downgraded')) && <Stack spacing={0.5}>
          {preview.items.flatMap(item => item.files.filter(file => file.status === 'Downgraded').map(file => <Typography key={`${item.movieId}:${file.path}`} variant="caption" color="text.secondary">• {formatVisiblePath(file.path)}（仅数据库记录，已跳过磁盘操作）</Typography>))}
        </Stack>}
        {!isReadOnlyStep && !isSingleMediaFile && (preview?.recordableHistoryCount ?? 0) > 0 && (
          <FormControlLabel
            sx={{ m: 0, alignItems: 'flex-start' }}
            control={
              <Checkbox
                size="small"
                checked={recordDeletedHistory}
                onChange={(_, checked) => setRecordDeletedHistory(checked)}
                disabled={busy}
                sx={{ p: 0.35, mr: 0.75, mt: 0.1 }}
              />
            }
            label={
              <Box>
                <Typography variant="body2" sx={{ fontWeight: 700 }}>
                  记入「已删番号簿」防重复下载（{preview?.recordableHistoryCount} 部标准库影片）
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  仅在独立轻量表保留番号与删前评分，不留磁盘 .nfo 或空目录；搜番号时自动提醒，且兼容后续浏览器插件。
                </Typography>
              </Box>
            }
          />
        )}
        {!downgraded && isBatchCloudDelete && (
          <Alert severity="error">
            <Typography variant="body2" sx={{ fontWeight: 800 }}>
              批量删除网盘原文件提醒：本次将通过 OpenList 删除 {cloudOpenListPaths.length} 个网盘原文件！
            </Typography>
            <Typography variant="body2" sx={{ mt: 0.5 }}>
              115 等网盘通常移入网盘回收站，部分网盘为不可逆删除；提交后无法从本软件撤销。如只想删除软件记录，请点下方「仅从软件移除记录（保留原文件）」。
            </Typography>
          </Alert>
        )}
        {!downgraded && hasCloudOpenListDelete && !isBatchCloudDelete && (
          <Alert severity="warning">
            <Typography variant="body2" sx={{ fontWeight: 700 }}>
              将通过 OpenList 删除网盘原文件（115 等网盘通常移入网盘回收站，部分网盘为不可逆删除）。如只需删除软件记录，请点下方「仅从软件移除记录（保留原文件）」。
            </Typography>
          </Alert>
        )}
        {!isReadOnlyStep && (
          <Typography>{downgraded ? '本次只会清理资料库中的影片/文件记录，原始视频文件完整保留；重新扫描可重新导入。' : isSingleMediaFile
            ? (effectiveMode === 'permanent'
              ? '将永久删除选中的关联视频文件及该文件记录，影片本体、评分、收藏、标签及其他关联文件均会保留。'
              : '会将选中的关联视频文件移入系统回收站并移除该文件记录，影片本体、评分、收藏与标签均会保留。')
            : effectiveMode === 'permanent'
              ? (hasCloudOpenListDelete
                ? (localFileCount > 0
                  ? '选中的本地磁盘与 OpenList 网盘原始影片文件及对应资料库记录将被删除，此操作无法从本软件撤销。'
                  : '选中的 OpenList 网盘原始影片文件及对应资料库记录将被删除，此操作无法从本软件撤销。')
                : '原始影片文件和对应资料库记录将永久删除，此操作不可恢复。')
              : effectiveMode === 'media'
                ? '原始影片文件会移入系统回收站；成功后才移除资料库记录。当前 Server 不支持回收站时不会删除任何内容。'
                : '只移除资料库记录，原始影片文件保留；重新扫描可重新导入影片，但手工资料不保证恢复。'}</Typography>
        )}
        {isReadOnlyStep && (
          <Box sx={{ p: 1.5, borderRadius: 2, border: 1, borderColor: 'divider', bgcolor: 'action.hover' }}>
            <Stack spacing={1.25}>
              <FormControlLabel
                sx={{ m: 0, alignItems: 'flex-start' }}
                control={
                  <Switch
                    size="small"
                    checked={ignoreFutureScans}
                    onChange={(_, checked) => setIgnoreFutureScans(checked)}
                    disabled={busy}
                  />
                }
                label={
                  <Box sx={{ ml: 0.5 }}>
                    <Typography variant="body2" sx={{ fontWeight: 700 }}>以后扫描自动忽略这些影片（不再重新导回）</Typography>
                    <Typography variant="caption" color="text.secondary">
                      推荐开启：不触碰原盘文件，后续再次扫描只读目录时自动跳过这些路径。
                    </Typography>
                  </Box>
                }
              />
              <FormControlLabel
                sx={{ m: 0, alignItems: 'flex-start' }}
                control={
                  <Switch
                    size="small"
                    color="warning"
                    checked={moveToPendingCleanup}
                    onChange={(_, checked) => setMoveToPendingCleanup(checked)}
                    disabled={busy}
                  />
                }
                label={
                  <Box sx={{ ml: 0.5 }}>
                    <Typography variant="body2" sx={{ fontWeight: 700 }}>同时将原文件移至同库「_LMM_待清理」文件夹</Typography>
                    <Typography variant="caption" color="text.secondary">
                      默认关闭：仅在挂载目录可写时生效，把原视频移到同盘 _LMM_待清理（软件自动排除扫描），方便后续在文件管理器自行决定保留或删除；只读权限目录会自动跳过移动。
                    </Typography>
                  </Box>
                }
              />
              {(preview?.recordableHistoryCount ?? 0) > 0 && (
                <FormControlLabel
                  sx={{ m: 0, alignItems: 'flex-start' }}
                  control={
                    <Switch
                      size="small"
                      checked={recordDeletedHistory}
                      onChange={(_, checked) => setRecordDeletedHistory(checked)}
                      disabled={busy}
                    />
                  }
                  label={
                    <Box sx={{ ml: 0.5 }}>
                      <Typography variant="body2" sx={{ fontWeight: 700 }}>
                        同时记入「已删番号簿」（共 {preview?.recordableHistoryCount} 部带番号影片）
                      </Typography>
                      <Typography variant="caption" color="text.secondary">
                        默认关闭：仅保留番号与删前评分，不留磁盘文件；后续搜索番号或浏览器插件查库时会提示「曾拥有并已删除」。
                      </Typography>
                    </Box>
                  }
                />
              )}
            </Stack>
          </Box>
        )}
        {(currentStep?.movieIds.length ?? 0) > 1 && <Typography variant="body2" color="text.secondary">本步待处理 {currentStep?.movieIds.length} 部影片</Typography>}
        {preview && deletesOriginalMedia && !downgraded && <Typography variant="body2" sx={{ fontWeight: 700 }}>
          {missingRecordOnly
            ? (cloudRetainedOnly
              ? `预检结果：${preview.movieCount} 部影片（当前网盘/挂载类型不支持直接删远端文件，仅清理软件资料库记录，保留原视频文件）。`
              : isSingleMediaFile
                ? '预检结果：无现存目标视频文件（仅清理该失效关联文件记录，影片本体及评分标签保留）。'
                : `预检结果：${preview.movieCount} 部影片，无现存原始视频文件（仅彻底清理资料库记录、评分与标签，不触碰磁盘文件）。`)
            : (isSingleMediaFile
              ? `预检结果：${actualFileCount} 个目标视频文件将${hasCloudOpenListDelete ? '通过 OpenList 删除' : effectiveMode === 'permanent' ? '永久删除' : '移入系统回收站'}，影片及其他版本保留。`
              : hasCloudOpenListDelete
                ? `预检结果：${preview.movieCount} 部影片，将删除 ${cloudOpenListPaths.length} 个网盘原文件${localFileCount > 0 ? `及 ${localFileCount} 个本地文件` : ''}${preview.movieCount > 1 && plannedVideos.length < preview.movieCount ? '；其余已缺失或保留项仅清理记录' : ''}。`
                : `预检结果：${preview.movieCount} 部影片，${actualFileCount} 个现存原始视频文件将${effectiveMode === 'permanent' ? '永久删除' : '移入系统回收站'}${preview.movieCount > 1 && plannedVideos.length < preview.movieCount ? '；其余已缺失记录将一并清理' : ''}。`)}
        </Typography>}
        {preview && deletesOriginalMedia && !downgraded && existingVideoPaths.length > 0 && (
          <Box sx={{ maxHeight: 160, overflowY: 'auto', px: 1.25, py: 0.85, borderRadius: 1.5, border: '1px solid', borderColor: 'divider', bgcolor: 'action.hover' }}>
            <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, display: 'block', mb: 0.5 }}>
              即将影响的文件路径（共 {existingVideoPaths.length} 个）：
            </Typography>
            <Stack spacing={0.35}>
              {existingVideoPaths.slice(0, 30).map((filePath) => (
                <Typography key={filePath} variant="caption" color="text.secondary" sx={{ fontFamily: 'monospace', wordBreak: 'break-all' }}>
                  • {cloudOpenListPathSet.has(filePath) ? '[网盘 OpenList] ' : ''}{formatVisiblePath(filePath)}
                </Typography>
              ))}
              {existingVideoPaths.length > 30 && (
                <Typography variant="caption" color="text.secondary">… 另有 {existingVideoPaths.length - 30} 个文件</Typography>
              )}
            </Stack>
          </Box>
        )}
        {!isReadOnlyStep && !isSingleMediaFile && (preview?.recordableHistoryCount ?? 0) > 0 && (
          <FormControlLabel
            sx={{ m: 0, alignItems: 'flex-start' }}
            control={
              <Checkbox
                size="small"
                checked={recordDeletedHistory}
                onChange={(_, checked) => setRecordDeletedHistory(checked)}
                disabled={busy}
                sx={{ p: 0.35, mr: 0.75, mt: 0.1 }}
              />
            }
            label={
              <Box>
                <Typography variant="body2" sx={{ fontWeight: 700 }}>
                  记入「已删番号簿」防重复下载（{preview?.recordableHistoryCount} 部标准库影片）
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  仅在独立轻量表保留番号与删前评分，不留磁盘 .nfo 或空目录；搜番号时自动提醒，且兼容后续浏览器插件。
                </Typography>
              </Box>
            }
          />
        )}
        {!downgraded && isBatchCloudDelete && (
          <FormControlLabel
            control={<Checkbox checked={batchCloudConfirmed} onChange={(event) => setBatchCloudConfirmed(event.target.checked)} color="error" size="small" />}
            label={<Typography variant="body2" sx={{ fontWeight: 700, color: 'error.main' }}>我已核对待删列表，确认通过 OpenList 批量删除 {cloudOpenListPaths.length} 个网盘原文件</Typography>}
          />
        )}
        {!isReadOnlyStep && preview?.warnings.map((warning) => <Typography key={warning} variant="body2" color="text.secondary">{warning}</Typography>)}
        {busy && <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <CircularProgress size={18}/>
          <Typography variant="body2">{preview ? '正在提交清理任务…' : isSingleMediaFile ? '正在检查目标文件…' : '正在检查所选影片…'}</Typography>
        </Stack>}
        {error && <Alert severity="error">{error}</Alert>}
        {downgraded && !isReadOnlyStep && <Typography variant="caption" color="text.secondary">确认后只删除数据库记录，不执行任何原始文件删除；不会出现 409 阻塞。</Typography>}
      </Stack>
    </DialogContent>
    <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}>
      <Button onClick={onClose} disabled={busy}>取消</Button>
      {isMixedWizard && (
        <Button variant="text" disabled={busy} onClick={() => finishOrAdvance()}>
          {stepIndex + 1 < totalSteps ? '跳过普通库，直接处理只读库' : '跳过只读库并完成'}
        </Button>
      )}
      {!isReadOnlyStep && !downgraded && deletesOriginalMedia && !missingRecordOnly && hasCloudOpenListDelete && (
        <Button variant="outlined" color="warning" disabled={busy || !preview} onClick={() => void execute(false)}>
          仅从软件移除记录（保留网盘文件）
        </Button>
      )}
      <Button
        variant="contained"
        color={isReadOnlyStep ? 'primary' : (downgraded ? 'warning' : 'error')}
        disabled={busy || !preview || (isBatchCloudDelete && !batchCloudConfirmed)}
        onClick={() => void execute()}
      >
        {isReadOnlyStep
          ? `确认移除 ${preview?.movieCount ?? currentStep?.movieIds.length ?? 0} 条只读记录${moveToPendingCleanup ? '并移至待清理' : ''}`
          : downgraded
            ? '确认仅清理数据库记录'
            : effectiveMode === 'permanent'
              ? (missingRecordOnly
                ? (isSingleMediaFile ? '确认清理文件记录' : `确认清理 ${preview?.movieCount ?? 0} 条资料库记录`)
                : hasCloudOpenListDelete
                  ? (localFileCount > 0 ? `确认删除 ${actualFileCount} 个文件（含 ${cloudOpenListPaths.length} 个网盘文件）` : `确认删除 ${cloudOpenListPaths.length} 个网盘原文件`)
                  : `确认永久删除 ${actualFileCount} 个视频文件`)
              : deletesOriginalMedia ? '确认移入系统回收站' : '确认仅移除资料'}
      </Button>
    </DialogActions>
  </Dialog>
}
