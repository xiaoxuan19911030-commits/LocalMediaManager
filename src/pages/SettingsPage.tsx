import BackupRoundedIcon from '@mui/icons-material/BackupRounded'
import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import CloudDownloadRoundedIcon from '@mui/icons-material/CloudDownloadRounded'
import CloudOffRoundedIcon from '@mui/icons-material/CloudOffRounded'
import DarkModeRoundedIcon from '@mui/icons-material/DarkModeRounded'
import ExtensionRoundedIcon from '@mui/icons-material/ExtensionRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import LightModeRoundedIcon from '@mui/icons-material/LightModeRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import RestoreRoundedIcon from '@mui/icons-material/RestoreRounded'
import VerifiedRoundedIcon from '@mui/icons-material/VerifiedRounded'
import { Alert, Box, Button, ButtonBase, Card, CardContent, Chip, CircularProgress, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, Divider, FormControlLabel, List, ListItemButton, ListItemIcon, ListItemText, MenuItem, Paper, Snackbar, Stack, Switch, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Typography, type SwitchProps } from '@mui/material'
import { FormEvent, useCallback, useEffect, useRef, useState, type Dispatch, type ReactNode, type SetStateAction } from 'react'
import { useBlocker, useNavigate, useSearchParams } from 'react-router'
import { BrandMark } from '@/components/BrandMark'
import { ProviderPlayground } from '@/components/ProviderPlayground'
import { HealthMeter, SurfaceSection } from '@/components/ProductComponents'
import { DangerConfirmDialog } from '@/components/workspace/DangerConfirmDialog'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage } from '@/components/workspace/Workspace'

const settingsSwitchSx: SwitchProps['sx'] = {
  width: 45,
  height: 27,
  p: 0.5,
  '& .MuiSwitch-switchBase': {
    p: 0.5,
    '&.Mui-checked': {
      transform: 'translateX(18px)',
      color: '#fff',
      '& + .MuiSwitch-track': { backgroundColor: 'primary.main', opacity: 1 },
    },
  },
  '& .MuiSwitch-thumb': { width: 19, height: 19, boxShadow: 1 },
  '& .MuiSwitch-track': { borderRadius: 13.5, backgroundColor: 'grey.400', opacity: 1 },
}

function SettingSwitch(props: SwitchProps) {
  return <Switch {...props} sx={props.sx || settingsSwitchSx}/>
}
import { buildInfo } from '@/buildInfo'
import { defaultMovieWallDisplay, normalizeMovieWallDisplay } from '@/components/workspace/movieWallDisplay'
import { bridge, currentClientRuntime, initializeClientRuntime, type ClientRuntimeSettings } from '@/services/bridge'
import { desktopPlatform } from '@/services/desktopPlatform'
import { clientCapabilities, clientPlatform, SERVER_MEDIA_STORAGE_ROOT } from '@/services/clientPlatform'
import { flushPerformanceEvents, performanceDiagnosticsEnabled, savePerformanceDiagnosticsPreference, startBrowserPerformanceObservers } from '@/services/performanceDiagnostics'
import { describeFolder, openFnosAppSettings, selectFile, selectFolder } from '@/services/pathPicker'
import { NAS_MEDIA_ROOT, normalizeNasMediaPath } from '@/services/mediaLibraryDirectory'
import { closeDesktopApp, destroyDesktopWindow, hideDesktopWindow, onDesktopCloseRequested } from '@/services/desktopWindow'
import { useColorMode } from '@/themes/ThemeContext'
import { shouldShowRemoteRecovery } from '@/services/remoteRecovery'
import type { BridgeHealth } from '@/types/media'
import type { AmaneSettings, AmaneToolStatus, BackupValidation, DataBackupSettings, DataSafetyOverview, DiagnosticCheck, FfmpegPluginSettings, FfmpegToolStatus, GeneratedCoverSettings, JavBusSettings, LogCleanupPreview, LogCleanupResult, MediaStorageSettings, MetaTubeSettings, MovieWallDisplaySettings, PerformanceDiagnosticsStatus, PersonDetectionStatus, PlaybackSettings, ProviderDiagnosticResult, ProviderNetworkSettings, RatingRetentionSettings, RenameSettings, RuntimeStorageInfo, ScanSettings, SearchSettings, SettingsSnapshot, SystemDiagnostic, SystemSettings, UnifiedSettings, UpdateCheckResult, WebMetadataSettings } from '@/types/settings'
import type { ImageCachePreview } from '@/types/media'
import type { MediaDirectoryListing } from '@/types/settings'

const categories = [
  ['general', '常规'], ['dataServer', '数据服务器'], ['appearance', '外观'], ['playback', '播放器设置'],
  ['plugins', '插件中心'], ['rename', '重命名'], ['mediaStorage', '媒体资源'], ['shortcuts', '快捷键'], ['data', '数据与备份'], ['automation', '自动化任务'], ['diagnostics', '日志与诊断'], ['about', '关于'],
] as const

type Category = (typeof categories)[number][0]
type LeaveAction = 'save' | 'discard'
type LeaveIntent = 'none' | 'route' | 'window'
const size = (bytes?: number) => bytes ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : '0 MB'
const stable = (value: unknown) => JSON.stringify(value)
const clone = <T,>(value: T): T => JSON.parse(JSON.stringify(value)) as T
type SaveState = 'idle' | 'saving' | 'saved' | 'error'
const hasTextualChange = (before: unknown, after: unknown): boolean => {
  if (typeof before !== typeof after) return true
  if (typeof before === 'string' || typeof before === 'number') return before !== after
  if (!before || !after || typeof before !== 'object' || typeof after !== 'object') return false
  const beforeRecord = before as Record<string, unknown>
  const afterRecord = after as Record<string, unknown>
  return Object.keys(beforeRecord).some(key => {
    const left = beforeRecord[key]
    const right = afterRecord[key]
    if (typeof left === 'string' || typeof left === 'number') return left !== right
    return hasTextualChange(left, right)
  })
}
function SettingRow({ label, description, control }: { label: string; description?: string; control: ReactNode }) {
  return <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'minmax(0,1fr) minmax(220px, 48%)' }, gap: { xs: .75, md: 2 }, alignItems: 'center', py: .5 }}>
    <Box sx={{ minWidth: 0 }}><Typography variant="body2" sx={{ fontWeight: 700 }}>{label}</Typography>{description && <Typography variant="caption" color="text.secondary" sx={{ display: 'block' }}>{description}</Typography>}</Box>
    <Box sx={{ justifySelf: { xs: 'stretch', md: 'end' }, width: '100%', display: 'flex', justifyContent: { xs: 'stretch', md: 'flex-end' }, '& > .MuiSwitch-root, & > .MuiFormControlLabel-root': { ml: 'auto' } }}>{control}</Box>
  </Box>
}

function AuthorizedDirectoryPicker({ open, title, onClose, onSelect }: { open: boolean; title: string; onClose: () => void; onSelect: (path: string) => void }) {
  const [state, setState] = useState<{ path: string; name: string; directories: { name: string; path: string }[]; loading: boolean; error?: string }>()
  const browse = async (path: string) => {
    setState(current => current ? { ...current, loading: true, error: undefined } : current)
    try {
      const listing = await bridge.mediaDirectories(normalizeNasMediaPath(path))
      setState({ path: listing.path, name: listing.name, directories: listing.directories, loading: false })
    } catch (reason) {
      setState(current => current ? { ...current, loading: false, error: (reason as Error).message } : current)
    }
  }
  useEffect(() => { if (open) void browse(NAS_MEDIA_ROOT); else setState(undefined) }, [open])
  const parent = state && (state.path === NAS_MEDIA_ROOT ? NAS_MEDIA_ROOT : state.path.split('/').slice(0, -1).join('/') || NAS_MEDIA_ROOT)
  return <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
    <DialogTitle>{title}</DialogTitle>
    {state && <DialogContent dividers><Stack spacing={1.5}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
        <Button size="small" startIcon={<ArrowBackRoundedIcon/>} disabled={state.path === NAS_MEDIA_ROOT || state.loading} onClick={() => void browse(parent!)}>返回</Button>
        <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>{state.name}</Typography>{state.loading && <CircularProgress size={18}/>}
      </Stack>
      {state.error && <Alert severity="error">{state.error}</Alert>}
      {!state.loading && !state.error && state.directories.length === 0 && <Alert severity="info">此文件夹下没有子目录，但仍可以选择当前文件夹。</Alert>}
      <List disablePadding>{state.directories.map(directory => <ListItemButton key={directory.path} onClick={() => void browse(directory.path)}><ListItemIcon><FolderRoundedIcon color="primary"/></ListItemIcon><ListItemText primary={directory.name}/></ListItemButton>)}</List>
    </Stack></DialogContent>}
    <DialogActions><Button onClick={onClose}>取消</Button><Button variant="contained" disabled={!state || state.loading || Boolean(state.error)} onClick={() => { if (state) { onSelect(state.path); onClose() } }}>选择此文件夹</Button></DialogActions>
  </Dialog>
}
const mediaStorageFallbackNoticeKey = 'lmm.mediaStorageFallbackNotice.v1'
const pluginDisplayName = (id: string) => ({ private: 'Private', bus: 'BUS', javbus: 'JavBus' }[id.toLowerCase()] || id || '兼容服务')
const emptyDataSafetyOverview: DataSafetyOverview = { databasePath: '', databaseBytes: 0, configDatabasePath: '', backupDirectory: '', cacheDirectory: '', logDirectory: '', backupCount: 0 }

type AutomationDraft = { name: string; description: string; check: string; kind: 'interval' | 'daily' | 'weekly' | 'manual'; intervalHours: string; runAt: string; day: string; enabled: boolean }
const automationDays = [{ value: 1, label: '周一' }, { value: 2, label: '周二' }, { value: 4, label: '周三' }, { value: 8, label: '周四' }, { value: 16, label: '周五' }, { value: 32, label: '周六' }, { value: 64, label: '周日' }]
const automationKindLabel = (kind: string) => ({ interval: '每隔 N 小时', daily: '每天', weekly: '每周', manual: '手动' }[kind] || '手动')
const automationScheduleLabel = (schedule: { scheduleKind: string; intervalMinutes?: number | null; runAt?: string | null; daysOfWeekMask: number }) => {
  if (schedule.scheduleKind === 'interval') {
    const minutes = schedule.intervalMinutes || 0
    return minutes >= 60 && minutes % 60 === 0 ? `每 ${minutes / 60} 小时` : `每 ${minutes} 分钟`
  }
  if (schedule.scheduleKind === 'weekly') {
    const day = automationDays.find(item => item.value === (schedule.daysOfWeekMask & 127))
    return `${day?.label || '每周'} ${schedule.runAt || '未设置'}`
  }
  return schedule.scheduleKind === 'daily' ? `每天 ${schedule.runAt || '未设置'}` : '手动'
}
const automationStatusLabel = (status?: string | null) => ({ Completed: '本周期完成', CompletedWithWarnings: '完成（有提示）', Success: '本周期完成', Running: '正在执行', Preparing: '准备中', Failed: '执行失败', Blocked: '已阻塞', Cancelled: '已取消', Skipped: '已跳过', Pending: '等待执行', Paused: '已暂停' }[status || ''] || '尚未执行')
const automationRunLabel = (run: { scheduleId: number; scheduleKey: string }, plans: Awaited<ReturnType<typeof bridge.automationPlans>>, custom: Awaited<ReturnType<typeof bridge.customAutomationPlans>>) => {
  for (const plan of plans) {
    const schedule = plan.schedules.find(item => item.id === run.scheduleId)
    if (schedule) return plan.schedules.length > 1 ? `${plan.name} · ${schedule.name}` : plan.name
  }
  const customPlan = custom.find(plan => plan.schedule.id === run.scheduleId)
  if (customPlan) return customPlan.name
  return ({ incremental: '增量扫描', full: '全库扫描', default: '自动化计划' }[run.scheduleKey] || run.scheduleKey || '自动化计划')
}

function AutomationSection() {
  const [plans, setPlans] = useState<Awaited<ReturnType<typeof bridge.automationPlans>>>([])
  const [custom, setCustom] = useState<Awaited<ReturnType<typeof bridge.customAutomationPlans>>>([])
  const [tab, setTab] = useState<'builtIn' | 'custom' | 'runs'>('builtIn')
  const [busyKeys, setBusyKeys] = useState<string[]>([])
  const [editing, setEditing] = useState<{ planId?: number; scheduleId?: number; customId?: number } | null>(null)
  const [draft, setDraft] = useState<AutomationDraft>({ name: '', description: '', check: 'MetadataCompleteness', kind: 'manual', intervalHours: '1', runAt: '', day: '1', enabled: false })
  const [draftBaseline, setDraftBaseline] = useState('')
  const [runs, setRuns] = useState<Awaited<ReturnType<typeof bridge.automationRuns>>>([])
  const [cleanupItems, setCleanupItems] = useState<Awaited<ReturnType<typeof bridge.automationCleanupItems>>>([])
  const [cleanupLoadError, setCleanupLoadError] = useState('')
  const [message, setMessage] = useState('')
  const load = useCallback(async () => { const [nextPlans, nextCustom] = await Promise.all([bridge.automationPlans(), bridge.customAutomationPlans()]); setPlans(nextPlans.filter(plan => plan.planKey !== 'database_backup')); setCustom(nextCustom) }, [])
  useEffect(() => { void load().catch(reason => setMessage((reason as Error).message)) }, [load])
  useEffect(() => { if (tab === 'runs') void bridge.automationAllRuns().then(setRuns).catch(reason => setMessage((reason as Error).message)) }, [tab])
  const setBusy = (key: string, value: boolean) => setBusyKeys(current => value ? [...new Set([...current, key])] : current.filter(item => item !== key))
  const toggle = async (id: number, enabled: boolean, isCustom: boolean) => {
    const key = `${isCustom ? 'custom' : 'plan'}-${id}`
    if (busyKeys.includes(key)) return
    setBusy(key, true); setMessage('保存中…')
    try {
      if (isCustom) {
        await bridge.customAutomationPlanEnabled(id, enabled)
        const target = custom.find(plan => plan.id === id)
        if (target && target.schedule.isEnabled !== enabled) {
          await bridge.automationSchedule(target.schedule.id, { isEnabled: enabled, scheduleKind: target.schedule.scheduleKind as 'interval' | 'daily' | 'weekly' | 'manual', intervalMinutes: target.schedule.intervalMinutes, runAt: target.schedule.runAt, daysOfWeekMask: target.schedule.daysOfWeekMask })
        }
      } else {
        await bridge.automationPlanEnabled(id, enabled)
        const target = plans.find(plan => plan.id === id)
        if (target) {
          for (const schedule of target.schedules) {
            if (schedule.isEnabled !== enabled) await bridge.automationSchedule(schedule.id, { isEnabled: enabled, scheduleKind: schedule.scheduleKind as 'interval' | 'daily' | 'weekly' | 'manual', intervalMinutes: schedule.intervalMinutes, runAt: schedule.runAt, daysOfWeekMask: schedule.daysOfWeekMask })
          }
        }
      }
      await load(); setMessage('自动化设置已保存')
    }
    catch (reason) { await load().catch(() => undefined); setMessage(`保存失败：${(reason as Error).message}`) }
    finally { setBusy(key, false) }
  }
  const toggleBuiltInSchedule = async (plan: (typeof plans)[number], schedule: (typeof plans)[number]['schedules'][number], enabled: boolean) => {
    if (plan.schedules.length === 1) return toggle(plan.id, enabled, false)
    const key = `schedule-${schedule.id}`
    if (busyKeys.includes(key)) return
    setBusy(key, true); setMessage('保存中…')
    try {
      await bridge.automationSchedule(schedule.id, { isEnabled: enabled, scheduleKind: schedule.scheduleKind as 'interval' | 'daily' | 'weekly' | 'manual', intervalMinutes: schedule.intervalMinutes, runAt: schedule.runAt, daysOfWeekMask: schedule.daysOfWeekMask })
      if (enabled && !plan.isEnabled) await bridge.automationPlanEnabled(plan.id, true)
      if (!enabled && plan.isEnabled && plan.schedules.every(item => item.id === schedule.id ? !enabled : !item.isEnabled)) await bridge.automationPlanEnabled(plan.id, false)
      await load(); setMessage('自动化设置已保存')
    } catch (reason) { await load().catch(() => undefined); setMessage(`保存失败：${(reason as Error).message}`) }
    finally { setBusy(key, false) }
  }
  const openSchedule = (plan: (typeof plans)[number], schedule: (typeof plans)[number]['schedules'][number]) => {
    const nextDraft = { name: schedule.name, description: plan.description || '', check: '', kind: schedule.scheduleKind as AutomationDraft['kind'], intervalHours: String(Math.max(1, Math.round((schedule.intervalMinutes || 60) / 60))), runAt: schedule.runAt || '', day: String(automationDays.find(item => item.value === (schedule.daysOfWeekMask & 127))?.value || 1), enabled: schedule.isEnabled }
    setEditing({ planId: plan.id, scheduleId: schedule.id }); setDraft(nextDraft); setDraftBaseline(stable(nextDraft))
    if (plan.planKey === 'cleanup') {
      setCleanupLoadError(''); setCleanupItems([])
      void bridge.automationCleanupItems().then(setCleanupItems).catch(reason => setCleanupLoadError((reason as Error).message))
    }
  }
  const openCustom = (plan: (typeof custom)[number]) => {
    const schedule = plan.schedule
    const nextDraft = { name: plan.name, description: plan.description || '', check: plan.check, kind: schedule.scheduleKind as AutomationDraft['kind'], intervalHours: String(Math.max(1, Math.round((schedule.intervalMinutes || 60) / 60))), runAt: schedule.runAt || '', day: String(automationDays.find(item => item.value === (schedule.daysOfWeekMask & 127))?.value || 1), enabled: schedule.isEnabled }
    setEditing({ customId: plan.id, scheduleId: schedule.id }); setDraft(nextDraft); setDraftBaseline(stable(nextDraft))
  }
  const saveDraft = async () => {
    if (!editing) return
    const interval = Math.max(1, Number(draft.intervalHours) || 0)
    if (draft.kind === 'interval' && !interval) return setMessage('请输入大于 0 的间隔小时数。')
    if (draft.kind !== 'interval' && draft.kind !== 'manual' && !/^([01]\d|2[0-3]):[0-5]\d$/.test(draft.runAt)) return setMessage('请输入有效的时间，格式为 HH:mm。')
    const scheduleValue = { isEnabled: draft.enabled, scheduleKind: draft.kind, intervalMinutes: draft.kind === 'interval' ? interval * 60 : null, runAt: draft.kind === 'daily' || draft.kind === 'weekly' ? draft.runAt : null, daysOfWeekMask: draft.kind === 'weekly' ? Number(draft.day) : 127 } as const
    const key = `schedule-${editing.scheduleId}`
    setBusy(key, true); setMessage('保存中…')
    try {
      if (editing.customId) await bridge.updateCustomAutomationPlan(editing.customId, { planKey: custom.find(item => item.id === editing.customId)?.planKey || `custom-${editing.customId}`, name: draft.name.trim(), description: draft.description, check: draft.check, ...scheduleValue, enabled: draft.enabled })
      else await bridge.automationSchedule(editing.scheduleId!, scheduleValue)
      setEditing(null); await load(); setMessage('配置已保存')
    } catch (reason) { setMessage(`保存失败：${(reason as Error).message}`) }
    finally { setBusy(key, false) }
  }
  const createCustom = () => { const nextDraft = { name: '', description: '自定义只读检查', check: 'MetadataCompleteness', kind: 'manual' as const, intervalHours: '1', runAt: '', day: '1', enabled: false }; setEditing({ customId: 0 }); setDraft(nextDraft); setDraftBaseline(stable(nextDraft)) }
  const createOrUpdateCustom = async () => {
    if (!editing || editing.customId !== 0 || !draft.name.trim()) return setMessage('请输入计划名称。')
    const key = 'custom-new'; setBusy(key, true); setMessage('保存中…')
    try { await bridge.createCustomAutomationPlan({ planKey: `custom-${Date.now()}`, name: draft.name.trim(), description: draft.description, check: draft.check, scheduleKind: draft.kind, intervalMinutes: draft.kind === 'interval' ? Math.max(1, Number(draft.intervalHours) || 1) * 60 : null, runAt: draft.kind === 'daily' || draft.kind === 'weekly' ? draft.runAt : null, daysOfWeekMask: draft.kind === 'weekly' ? Number(draft.day) : 127, enabled: draft.enabled }); setEditing(null); await load(); setMessage('计划已创建') }
    catch (reason) { setMessage(`保存失败：${(reason as Error).message}`) } finally { setBusy(key, false) }
  }
  const save = editing?.customId === 0 ? createOrUpdateCustom : saveDraft
  const closeEditor = () => { if (stable(draft) !== draftBaseline && !window.confirm('配置尚未保存，确定放弃修改吗？')) return; setEditing(null) }
  const explanation = draft.name.includes('增量') ? '定期检查已配置媒体库中新增或发生变化的文件，只处理变化内容；不会删除正式影片，也不会覆盖评分、收藏和标签。' : draft.name.includes('全库') ? '遍历已配置媒体库并核对文件与数据库状态，可能比增量扫描耗时更长；不会自动删除原始影片或个人数据。' : draft.name.includes('元数据') ? '检查资料缺失的影片并补充已有来源支持的内容；完整资料会跳过，不强制重刮、不覆盖人工修改、评分、收藏、标签或有效图片。' : draft.name.includes('清理') ? '按固定规则清理到期的任务历史和服务端元数据补全报告；不会清理原始影片、正式图片、NFO、数据库文件、WAL 或个人数据。' : editing?.customId !== undefined ? ({ MetadataCompleteness: '只读检查影片元数据完整度，生成结果，不自动修改影片资料。', OrphanResources: '检查缺少有效业务引用的资源，生成报告，不自动删除图片或媒体文件。', LongRunningTasks: '检查运行时间异常的任务并提示，不自动取消或终止任务。' }[draft.check] || '这是只读检查计划，不会自动修改媒体或任务数据。') : '配置该自动化计划的执行周期和时间。'
  const row = (plan: (typeof plans)[number]) => {
    const scheduleRows = plan.schedules.map(schedule => <TableRow key={schedule.id}>
      <TableCell sx={{ pl: plan.schedules.length > 1 ? 4 : 2, fontWeight: 700 }}>{plan.schedules.length > 1 ? `${plan.name} · ${schedule.scheduleKey === 'incremental' ? '增量扫描' : schedule.scheduleKey === 'full' ? '全库扫描' : schedule.name}` : plan.name}</TableCell>
      <TableCell>{automationKindLabel(schedule.scheduleKind)}</TableCell><TableCell>{automationScheduleLabel(schedule)}</TableCell><TableCell>{automationStatusLabel(schedule.lastStatus)}</TableCell>
      <TableCell><SettingSwitch size="small" checked={plan.isEnabled && schedule.isEnabled} disabled={busyKeys.length > 0} onChange={(_, value) => void toggleBuiltInSchedule(plan, schedule, value)}/></TableCell>
      <TableCell>{plan.isEnabled && schedule.isEnabled && schedule.nextRunAt ? new Date(schedule.nextRunAt).toLocaleString() : '未安排'}</TableCell><TableCell><Button size="small" onClick={() => openSchedule(plan, schedule)}>配置</Button></TableCell>
    </TableRow>)
    if (plan.schedules.length <= 1) return scheduleRows
    return [<TableRow key={`${plan.id}-parent`}><TableCell sx={{ fontWeight: 700 }}>{plan.name}</TableCell><TableCell colSpan={2}>包含 {plan.schedules.length} 个子调度</TableCell><TableCell>{automationStatusLabel(plan.schedules.find(schedule => schedule.lastStatus)?.lastStatus)}</TableCell><TableCell><SettingSwitch size="small" checked={plan.isEnabled} disabled={busyKeys.length > 0} onChange={(_, value) => void toggle(plan.id, value, false)}/></TableCell><TableCell>{plan.isEnabled ? '按子调度执行' : '未安排'}</TableCell><TableCell /></TableRow>, ...scheduleRows]
  }
  return <Stack spacing={1.5}>
    <Alert severity="info">自动计划首次默认关闭；开关即时保存，配置参数在弹窗中点击“保存”后更新调度。自动清理只使用已验证的安全处理器。</Alert>
    {message && <Alert severity={message.startsWith('保存失败') ? 'error' : 'info'} onClose={() => setMessage('')}>{message}</Alert>}
    <Stack direction="row" spacing={1}><Button variant={tab === 'builtIn' ? 'contained' : 'outlined'} onClick={() => setTab('builtIn')}>内置计划</Button><Button variant={tab === 'custom' ? 'contained' : 'outlined'} onClick={() => setTab('custom')}>自定义计划</Button><Button variant={tab === 'runs' ? 'contained' : 'outlined'} onClick={() => setTab('runs')}>执行记录</Button></Stack>
    {tab === 'builtIn' && <TableContainer component={Paper} variant="outlined"><Table size="small"><TableHead><TableRow>{['计划名称', '周期', '时间／间隔', '本周期', '自动执行', '下次执行', '操作'].map(label => <TableCell key={label}>{label}</TableCell>)}</TableRow></TableHead><TableBody>{plans.flatMap(row)}</TableBody></Table></TableContainer>}
    {tab === 'custom' && <Stack spacing={1}><Box sx={{ display: 'flex', justifyContent: 'flex-end' }}><Button variant="contained" onClick={createCustom}>新建计划</Button></Box><TableContainer component={Paper} variant="outlined"><Table size="small"><TableHead><TableRow>{['计划名称', '周期', '时间／间隔', '本周期', '自动执行', '下次执行', '操作'].map(label => <TableCell key={label}>{label}</TableCell>)}</TableRow></TableHead><TableBody>{custom.map(plan => <TableRow key={plan.id}><TableCell sx={{ fontWeight: 700 }}>{plan.name}</TableCell><TableCell>{automationKindLabel(plan.schedule.scheduleKind)}</TableCell><TableCell>{automationScheduleLabel(plan.schedule)}</TableCell><TableCell>{automationStatusLabel(plan.schedule.lastStatus)}</TableCell><TableCell><SettingSwitch size="small" checked={plan.isEnabled && plan.schedule.isEnabled} disabled={busyKeys.length > 0} onChange={(_, value) => void toggle(plan.id, value, true)}/></TableCell><TableCell>{plan.isEnabled && plan.schedule.isEnabled && plan.schedule.nextRunAt ? new Date(plan.schedule.nextRunAt).toLocaleString() : '未安排'}</TableCell><TableCell><Button size="small" onClick={() => openCustom(plan)}>配置</Button><Button size="small" color="error" onClick={() => window.confirm('删除此自定义计划？') && void bridge.deleteCustomAutomationPlan(plan.id).then(load)}>删除</Button></TableCell></TableRow>)}</TableBody></Table></TableContainer></Stack>}
    {tab === 'runs' && <Paper variant="outlined" sx={{ p: 1.5 }}>{runs.length === 0 ? <Typography color="text.secondary">暂无执行记录</Typography> : runs.map(run => <Box key={run.id} sx={{ py: .75, borderBottom: 1, borderColor: 'divider' }}><Typography variant="body2">{automationRunLabel(run, plans, custom)} · {automationStatusLabel(run.status)} · {run.startedAt ? new Date(run.startedAt).toLocaleString() : '等待执行'}</Typography>{run.errorMessage && <Typography variant="caption" color="error">{run.errorMessage}</Typography>}</Box>)}</Paper>}
    <Dialog open={editing !== null} onClose={closeEditor} fullWidth maxWidth="sm"><DialogTitle>{editing?.customId !== undefined ? (editing.customId === 0 ? '新建自定义计划' : '配置自定义计划') : `配置${draft.name}`}</DialogTitle><DialogContent dividers><Stack spacing={1.5} sx={{ pt: .5 }}><Alert severity="info">{explanation}</Alert>{editing?.customId !== undefined && <><TextField label="计划名称" value={draft.name} onChange={e => setDraft({ ...draft, name: e.target.value })} fullWidth/><TextField select label="检查类型" value={draft.check} onChange={e => setDraft({ ...draft, check: e.target.value })} fullWidth>{[['MetadataCompleteness', '元数据完整度检查'], ['OrphanResources', '孤立资源检查'], ['LongRunningTasks', '长时间未完成任务检查']].map(([value, label]) => <MenuItem key={value} value={value}>{label}</MenuItem>)}</TextField></>}<TextField select label="执行周期" value={draft.kind} onChange={e => setDraft({ ...draft, kind: e.target.value as AutomationDraft['kind'] })} fullWidth>{[['interval', '每隔 N 小时'], ['daily', '每天'], ['weekly', '每周']].map(([value, label]) => <MenuItem key={value} value={value}>{label}</MenuItem>)}</TextField>{draft.kind === 'interval' && <TextField label="间隔小时数" type="number" value={draft.intervalHours} onChange={e => setDraft({ ...draft, intervalHours: e.target.value })} fullWidth/>}{draft.kind === 'daily' && <TextField label="执行时间" type="time" value={draft.runAt} onChange={e => setDraft({ ...draft, runAt: e.target.value })} fullWidth/>}{draft.kind === 'weekly' && <Stack direction="row" spacing={1}><TextField select label="星期" value={draft.day} onChange={e => setDraft({ ...draft, day: e.target.value })} fullWidth>{automationDays.map(day => <MenuItem key={day.value} value={day.value}>{day.label}</MenuItem>)}</TextField><TextField label="执行时间" type="time" value={draft.runAt} onChange={e => setDraft({ ...draft, runAt: e.target.value })} fullWidth/></Stack>}{editing?.planId && plans.find(plan => plan.id === editing.planId)?.planKey === 'cleanup' && <Box sx={{ mt: 1 }}>
      <Typography variant="subtitle2" sx={{ mb: 1 }}>清理项目与最近一次结果（规则不可修改）</Typography>
      {cleanupLoadError && <Alert severity="error">清理记录读取失败：{cleanupLoadError}</Alert>}
      {!cleanupLoadError && cleanupItems.length === 0 && <Typography color="text.secondary">正在读取清理记录…</Typography>}
      {cleanupItems.map(item => <Paper key={item.key} variant="outlined" sx={{ p: 1.25, mb: 1 }}>
        <Typography variant="body2" sx={{ fontWeight: 700 }}>{item.name} · {item.retention}</Typography>
        <Typography variant="body2">{item.content}</Typography>
        <Typography variant="caption" color="text.secondary">上次执行：{item.lastExecutedAt ? new Date(item.lastExecutedAt).toLocaleString() : '尚未执行'} · 检查 {item.checkedCount ?? '—'} · 清理 {item.deletedCount ?? '—'} · {item.status === 'Completed' ? '完成' : item.status === 'Failed' ? '失败' : '尚未执行'}</Typography>
        {item.failureReason && <Typography variant="body2" color="error">失败原因：{item.failureReason}</Typography>}
      </Paper>)}
    </Box>}</Stack></DialogContent><DialogActions><Button onClick={closeEditor}>取消</Button><Button variant="contained" onClick={() => void save()} disabled={busyKeys.length > 0}>保存</Button></DialogActions></Dialog>
  </Stack>
}
async function confirmExitIfTasksRunning() {
  try {
    const activeTasks = await bridge.tasksPage(1, 0, 'active')
    if (activeTasks.total === 0) return true
    return window.confirm(`当前仍有 ${activeTasks.total} 个后台任务未结束。退出会中断正在运行的任务，确定退出吗？`)
  } catch {
    return true
  }
}

export default function SettingsPage() {
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const { mode, setMode } = useColorMode()
  const [category, setCategory] = useState<Category>('general')
  const [snapshot, setSnapshot] = useState<SettingsSnapshot>()
  const [health, setHealth] = useState<BridgeHealth>()
  const [runtimeStorage, setRuntimeStorage] = useState<RuntimeStorageInfo>()
  const [overview, setOverview] = useState<DataSafetyOverview>()
  const [original, setOriginal] = useState<UnifiedSettings>()
  const [draft, setDraft] = useState<UnifiedSettings>()
  const [defaults, setDefaults] = useState<UnifiedSettings>()
  const [generatedCoverOriginal, setGeneratedCoverOriginal] = useState<GeneratedCoverSettings>()
  const [generatedCoverDraft, setGeneratedCoverDraft] = useState<GeneratedCoverSettings>()
  const [diagnostics, setDiagnostics] = useState<SystemDiagnostic>()
  const [cachePreview, setCachePreview] = useState<ImageCachePreview>()
  const [logPreview, setLogPreview] = useState<LogCleanupPreview>()
  const [logIncludeAll, setLogIncludeAll] = useState(false)
  const [updateResult, setUpdateResult] = useState<UpdateCheckResult>()
  const [backupPath, setBackupPath] = useState('')
  const [backupValidation, setBackupValidation] = useState<BackupValidation>()
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [saveState, setSaveState] = useState<SaveState>('idle')
  const [confirm, setConfirm] = useState<'backup' | 'cache' | 'restore' | 'thumbs' | 'logs'>()
  const [createMediaRootOpen, setCreateMediaRootOpen] = useState(false)
  const [restoreDefaultsOpen, setRestoreDefaultsOpen] = useState(false)
  const [leavePromptOpen, setLeavePromptOpen] = useState(false)
  const allowWindowCloseRef = useRef(false)
  const closingAppRef = useRef(false)
  const hasUnsavedChangesRef = useRef(false)
  const systemSettingsRef = useRef<SystemSettings | undefined>(undefined)
  const autoUpdateCheckStartedRef = useRef(false)
  const leaveIntentRef = useRef<LeaveIntent>('none')
  const autoSaveReadyRef = useRef(false)
  const draftRef = useRef<UnifiedSettings | undefined>(undefined)
  const generatedCoverDraftRef = useRef<GeneratedCoverSettings | undefined>(undefined)
  const autoSaveTimerRef = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)

  const hasUnsavedChanges = Boolean(original && draft && stable(original) !== stable(draft)) || Boolean(generatedCoverOriginal && generatedCoverDraft && stable(generatedCoverOriginal) !== stable(generatedCoverDraft))
  const blocker = useBlocker(hasUnsavedChanges)

  useEffect(() => {
    const requested = searchParams.get('section') as Category | null
    if (requested && categories.some(([key]) => key === requested)) setCategory(requested)
  }, [searchParams])

  useEffect(() => {
    hasUnsavedChangesRef.current = hasUnsavedChanges
  }, [hasUnsavedChanges])
  useEffect(() => {
    systemSettingsRef.current = draft?.system
  }, [draft?.system])
  useEffect(() => { draftRef.current = draft }, [draft])
  useEffect(() => { generatedCoverDraftRef.current = generatedCoverDraft }, [generatedCoverDraft])
  useEffect(() => {
    if (!draft?.system.autoCheckUpdates || autoUpdateCheckStartedRef.current) return
    autoUpdateCheckStartedRef.current = true
    bridge.checkUpdates().then(setUpdateResult).catch(() => undefined)
  }, [draft?.system.autoCheckUpdates])

  const load = useCallback(() => {
    setError('')
    return Promise.allSettled([bridge.settings(), bridge.dataSafetyOverview(), bridge.allSettings(), bridge.defaultSettings(), bridge.health(), bridge.runtimeStorage(), bridge.generatedCoverSettings()])
      .then(results => {
        const [settings, data, all, defaultValues, healthValue, storageValue, generatedCover] = results
        if (settings.status === 'rejected' || all.status === 'rejected' || defaultValues.status === 'rejected') {
          const failure = [settings, all, defaultValues].find(item => item.status === 'rejected') as PromiseRejectedResult
          throw failure.reason
        }
        setSnapshot(settings.value); setOriginal(clone(all.value)); setDraft(clone(all.value)); setDefaults(defaultValues.value); autoSaveReadyRef.current = true; setSaveState('idle')
        if (data.status === 'fulfilled') setOverview(data.value)
        if (healthValue.status === 'fulfilled') setHealth(healthValue.value)
        if (storageValue.status === 'fulfilled') setRuntimeStorage(storageValue.value)
        if (generatedCover.status === 'fulfilled') { setGeneratedCoverOriginal(clone(generatedCover.value)); setGeneratedCoverDraft(clone(generatedCover.value)) }
        const optionalFailure = [data, healthValue, storageValue].find(item => item.status === 'rejected')
        if (optionalFailure?.status === 'rejected') setNotice(`设置页部分状态暂时不可用：${optionalFailure.reason instanceof Error ? optionalFailure.reason.message : '请求失败'}`)
        setMode(all.value.appearance.themeMode)
        if (clientCapabilities().isDesktop && all.value.mediaStorage.usingFallbackDefault && window.localStorage.getItem(mediaStorageFallbackNoticeKey) !== 'shown') {
          setNotice('检测到软件安装在 Windows 受保护目录。媒体资源默认保存到：我的文档\\Local Media Manager\\MediaStorage。你可以随时在：设置 → 媒体存储 修改保存位置。')
          window.localStorage.setItem(mediaStorageFallbackNoticeKey, 'shown')
        }
      })
      .catch((reason: Error) => setError(reason.message))
  }, [setMode])
  useEffect(() => { void load() }, [load])

  useEffect(() => {
    if (blocker.state === 'blocked') {
      if (leaveIntentRef.current === 'window') return
      leaveIntentRef.current = 'route'
      setLeavePromptOpen(true)
    }
  }, [blocker.state])

  useEffect(() => {
    const handler = (event: BeforeUnloadEvent) => {
      if (closingAppRef.current) return
      if (!hasUnsavedChanges) return
      event.preventDefault()
      event.returnValue = ''
    }
    window.addEventListener('beforeunload', handler)
    return () => window.removeEventListener('beforeunload', handler)
  }, [hasUnsavedChanges])

  useEffect(() => {
    if (!clientCapabilities().isDesktop) return
    let unlisten: (() => void) | undefined
    onDesktopCloseRequested(async (event) => {
      if (allowWindowCloseRef.current) {
        allowWindowCloseRef.current = false
        return
      }
      if (!hasUnsavedChangesRef.current) {
        event.preventDefault()
        const system = systemSettingsRef.current
        if (system?.closeBehavior === 'minimizeToTray') {
          await hideDesktopWindow()
          return
        }
        const canExit = await confirmExitIfTasksRunning()
        if (!canExit) return
        closingAppRef.current = true
        await closeDesktopApp()
        return
      }
      event.preventDefault()
      leaveIntentRef.current = 'window'
      setLeavePromptOpen(true)
    }).then((dispose) => { unlisten = dispose }).catch(() => undefined)
    return () => { unlisten?.() }
  }, [])

  const currentTitle = categories.find(([key]) => key === category)?.[1] ?? '设置'
  const updateDraft = <K extends keyof UnifiedSettings>(key: K, value: UnifiedSettings[K]) => {
    setDraft(current => current ? { ...current, [key]: value } : current)
    setSaveState('idle')
    if (key === 'appearance') setMode((value as UnifiedSettings['appearance']).themeMode)
  }

  const saveAll = async (createMissingMediaStorageRoot = false) => {
    if (!draft || !original) return false
    const draftAtStart = clone(draft)
    const generatedCoverAtStart = generatedCoverDraft ? clone(generatedCoverDraft) : undefined
    setBusy(true); setError(''); setSaveState('saving')
    try {
      // fnOS returns a validated container path (for example
      // `/media-roots/<stable-id>/Movies`) after the shared-folder picker.
      // Preserve that path when saving from Web; replacing it with the
      // runtime default made both media and backup directory selection look
      // like no-ops and prevented the lifecycle controller from remounting
      // the selected host directory.
      const preparedDraft = clientCapabilities().isWeb
        ? { ...draft, mediaStorage: { ...draft.mediaStorage, usingFallbackDefault: false } }
        : draft
      const result = await bridge.saveAllSettings(preparedDraft, createMissingMediaStorageRoot)
      if (generatedCoverDraft && (!generatedCoverOriginal || stable(generatedCoverDraft) !== stable(generatedCoverOriginal))) await bridge.saveGeneratedCoverSettings(generatedCoverDraft)
      setOriginal(clone(result.settings))
      window.dispatchEvent(new CustomEvent('lmm:playback-settings-updated', { detail: result.settings.playback }))
      window.dispatchEvent(new CustomEvent('lmm:movie-wall-display-updated', { detail: result.settings.movieWallDisplay }))
      if (stable(draftRef.current) === stable(draftAtStart)) {
        setDraft(clone(result.settings))
        setMode(result.settings.appearance.themeMode)
      }
      if (generatedCoverAtStart && stable(generatedCoverDraftRef.current) === stable(generatedCoverAtStart)) setGeneratedCoverOriginal(clone(generatedCoverAtStart))
      setCreateMediaRootOpen(false)
      setNotice('设置已保存')
      setSaveState('saved')
      return true
    } catch (reason) {
      const message = (reason as Error).message
      setError(message)
      setSaveState('error')
      const mediaStorageError = message.includes('媒体存储') || message.includes('海报目录') || message.includes('缩略图目录') || message.includes('背景图目录') || message.includes('预览图目录') || message.includes('截图目录') || message.includes('GIF 目录') || message.includes('NFO 目录') || message.includes('影片资源文件夹规则') || message.includes('文件名规则')
      if (mediaStorageError) {
        setCategory('mediaStorage')
      }
      if (message.includes('媒体存储根目录不存在')) {
        setCreateMediaRootOpen(true)
      }
      if (!mediaStorageError && message.includes('MetaTube')) setCategory('mediaStorage')
      else if (!mediaStorageError && message.includes('NFO')) setCategory('mediaStorage')
      else if (!mediaStorageError && message.includes('播放器')) setCategory('general')
      return false
    } finally {
      setBusy(false)
    }
  }

  useEffect(() => {
    const settingsChanged = Boolean(draft && original && stable(original) !== stable(draft))
    const generatedCoverChanged = Boolean(generatedCoverDraft && generatedCoverOriginal && stable(generatedCoverDraft) !== stable(generatedCoverOriginal))
    if (!autoSaveReadyRef.current || (!settingsChanged && !generatedCoverChanged) || busy || saveState === 'error') return
    if (autoSaveTimerRef.current) clearTimeout(autoSaveTimerRef.current)
    const needsInputDebounce = settingsChanged && hasTextualChange(original, draft)
    const delay = needsInputDebounce || generatedCoverChanged ? 500 : 0
    autoSaveTimerRef.current = setTimeout(() => { void saveAll() }, delay)
    return () => { if (autoSaveTimerRef.current) clearTimeout(autoSaveTimerRef.current) }
  }, [draft, original, generatedCoverDraft, generatedCoverOriginal, busy, saveState])

  const run = async (work: () => Promise<unknown>, message: string) => {
    setBusy(true); setError('')
    try { await work(); setNotice(message); await load() }
    catch (reason) { setError((reason as Error).message) }
    finally { setBusy(false); setConfirm(undefined) }
  }
  const previewLogs = (includeAll = logIncludeAll) => draft && bridge.logCleanupPreview(draft.system.logRetentionDays, includeAll).then(setLogPreview).catch((reason: Error) => setError(reason.message))
  const cleanupLogs = () => {
    if (!draft || !logPreview) return
    void run(async () => {
      const result: LogCleanupResult = await bridge.cleanupLogs(draft.system.logRetentionDays, logIncludeAll, logPreview.confirmationToken)
      setNotice(`${result.message} 释放 ${size(result.freedBytes)}。`)
      setLogPreview(undefined)
      await previewLogs(logIncludeAll)
    }, '日志清理完成')
  }
  const checkUpdates = () => run(async () => {
    const result = await bridge.checkUpdates()
    setUpdateResult(result)
    setNotice(result.message)
    await load()
  }, '更新检查完成')
  const restoreDefaultsToDraft = () => {
    if (!defaults) return
    setDraft(clone(defaults))
    setMode(defaults.appearance.themeMode)
    setRestoreDefaultsOpen(false)
    setNotice('默认值已应用到草稿，点击保存设置后生效')
  }

  const closeLeavePrompt = () => {
    setLeavePromptOpen(false)
    allowWindowCloseRef.current = false
    leaveIntentRef.current = 'none'
    if (blocker.state === 'blocked') blocker.reset()
  }
  const finishLeave = async (action: LeaveAction) => {
    const intent = leaveIntentRef.current
    if (action === 'save' && !await saveAll()) {
      if (blocker.state === 'blocked') blocker.reset()
      leaveIntentRef.current = 'none'
      setLeavePromptOpen(false)
      return
    }
    if (action === 'discard' && original) {
      setDraft(clone(original))
      setMode(original.appearance.themeMode)
    }
    setLeavePromptOpen(false)
    if (intent === 'window') {
      leaveIntentRef.current = 'none'
      closingAppRef.current = true
      allowWindowCloseRef.current = true
      try {
        await closeDesktopApp()
      } catch {
        await destroyDesktopWindow()
      }
      return
    }
    leaveIntentRef.current = 'none'
    if (blocker.state === 'blocked') blocker.proceed()
  }

  const remoteRecovery = shouldShowRemoteRecovery(clientCapabilities().canConfigureRuntime, currentClientRuntime(), error)
  if (remoteRecovery && (!snapshot || !draft || !original || !defaults)) {
    return <WorkspacePage pageBackground="paper" headerMaxWidth={1146} headerAlign="left" title="设置" description="设置与数据安全中心">
      <Stack spacing={2} sx={{ minWidth: 0, width: '100%', maxWidth: 900, ml: 0 }}>
        <Alert severity="warning">Remote 当前不可达。请确认 Windows 与 NAS 在同一局域网，并检查服务器地址。</Alert>
        <DataServerSection onRuntimeReady={() => void load()}/>
      </Stack>
    </WorkspacePage>
  }
  if (!snapshot || !draft || !original || !defaults) {
    return <WorkspacePage pageBackground="paper" headerMaxWidth={1146} headerAlign="left" title="设置" description="设置与数据安全中心" error={error} loading={!error}/>
  }

    return <WorkspacePage pageBackground="paper" headerMaxWidth={1146} headerAlign="left" title="设置" description="统一管理常规、外观、搜索、元数据、插件、媒体资源、快捷键、数据备份和关于信息。" error={error}>
    <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: '230px minmax(0,1fr)' }, gap: 2, width: '100%', alignItems: 'stretch' }}>
      <Paper variant="outlined" sx={{ borderRadius: 3, p: 1, alignSelf: 'stretch', height: '100%', boxSizing: 'border-box', position: { lg: 'sticky' }, top: 16 }}>
        <List sx={{ px: 1, py: 1 }}>{categories.map(([key, label]) => <ListItemButton key={key} selected={category === key} onClick={() => setCategory(key)} sx={{ borderRadius: 1.75, mb: .4, justifyContent: 'center' }}>
          <ListItemText primary={label} sx={{ textAlign: 'center', '& .MuiListItemText-primary': { fontSize: '1rem' } }}/>
        </ListItemButton>)}</List>
      </Paper>
      <Box sx={{ minWidth: 0, width: '100%', bgcolor: 'background.paper', borderRadius: 3, alignSelf: 'stretch' }}>
      <Stack spacing={2} sx={{ minWidth: 0, width: '100%', maxWidth: 900, ml: 0 }}>
        <Paper variant="outlined" sx={{ p: 2, borderRadius: 3 }}>
          <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap', justifyContent: 'space-between' }}>
            <Box><Typography variant="h5" sx={{ fontWeight: 900 }}>{currentTitle}</Typography><Typography color="text.secondary">{category === 'automation' ? '自动执行开关即时保存；周期及时间请在配置窗口中修改，点击保存后生效。' : '开关和选项立即保存，输入框停止编辑约 500ms 后保存；底部按钮保留用于手动重试。'}</Typography></Box>
            {saveState === 'saving' && <StatusBadge tone="warning" label="保存中…"/>}
            {saveState === 'error' && <StatusBadge tone="error" label="保存失败"/>}
            {saveState === 'saved' && !hasUnsavedChanges && <StatusBadge tone="success" label="已保存"/>}
            {saveState === 'idle' && hasUnsavedChanges && <StatusBadge tone="warning" label="有未保存更改"/>}
            {saveState === 'idle' && !hasUnsavedChanges && <StatusBadge tone="success" label="已保存"/>}
          </Stack>
        </Paper>
        {category === 'general' && <GeneralSection snapshot={snapshot} system={draft.system} setSystem={(value) => updateDraft('system', value)} search={draft.search} setSearch={(value) => updateDraft('search', value)}/>}
        {category === 'dataServer' && <DataServerSection onRuntimeReady={() => void load()}/>}
        {category === 'plugins' && <PluginsSection snapshot={snapshot} amane={draft.amane ?? { enabled: false, baseUrl: 'http://amane:8000/', apiToken: '', timeoutSeconds: 120, downloadImages: true, fillMissingOnly: true, actorProfilePriority: 3 }} setAmane={(value) => updateDraft('amane', value)} metaTube={draft.metaTube} setMetaTube={(value) => updateDraft('metaTube', value)} providerNetwork={draft.providerNetwork} setProviderNetwork={(value) => updateDraft('providerNetwork', value)} javBus={draft.javBus} setJavBus={(value) => updateDraft('javBus', value)} dmm={draft.dmm} setDmm={(value) => updateDraft('dmm', value)} javDb={draft.javDb} setJavDb={(value) => updateDraft('javDb', value)} minnano={draft.minnano} setMinnano={(value) => updateDraft('minnano', value)} wikipediaJp={draft.wikipediaJp} setWikipediaJp={(value) => updateDraft('wikipediaJp', value)} generatedCover={generatedCoverDraft} setGeneratedCover={(value) => { setGeneratedCoverDraft(value); setSaveState('idle') }} setNotice={setNotice} onSave={() => saveAll()}/>}
        {category === 'rename' && <RenameSettingsSection value={draft.rename} setValue={(value) => updateDraft('rename', value)}/>}
        {category === 'mediaStorage' && <MediaStorageSection metaTube={draft.metaTube} setMetaTube={(value) => updateDraft('metaTube', value)} mediaStorage={draft.mediaStorage} defaults={defaults.mediaStorage} runtimeStorage={runtimeStorage} setMediaStorage={(value) => updateDraft('mediaStorage', value)} setNotice={setNotice}/>}
        {category === 'shortcuts' && <ShortcutSection system={draft.system} setSystem={(value) => updateDraft('system', value)}/>}
        {category === 'appearance' && <Stack spacing={2}>
          <AppearanceSection mode={draft.appearance.themeMode} setMode={(value) => updateDraft('appearance', { themeMode: value })}/>
          <MovieWallSection value={normalizeMovieWallDisplay(draft.movieWallDisplay ?? defaultMovieWallDisplay)} setValue={(value) => updateDraft('movieWallDisplay', normalizeMovieWallDisplay(value))}/>
        </Stack>}
        {category === 'playback' && <PlaybackSection playback={draft.playback} setPlayback={(value) => updateDraft('playback', value)}/>}
        {category === 'data' && <DataSection overview={overview ?? emptyDataSafetyOverview} ratingRetention={draft.ratingRetention} setRatingRetention={(value) => updateDraft('ratingRetention', value)} dataBackup={draft.dataBackup} setDataBackup={(value) => updateDraft('dataBackup', value)} backupPath={backupPath} setBackupPath={setBackupPath} validation={backupValidation} setValidation={setBackupValidation} setNotice={setNotice} onBackup={() => setConfirm('backup')} onRestore={() => setConfirm('restore')}/>}
        {category === 'automation' && <AutomationSection/>}
        {category === 'diagnostics' && <><PerformanceDiagnosticsSection/><ProviderPlayground/></>}
        {category === 'about' && <AboutSection overview={overview ?? emptyDataSafetyOverview} health={health} system={draft.system} setSystem={(value) => updateDraft('system', value)} updateResult={updateResult} checkUpdates={checkUpdates}/>}
    <Paper elevation={4} sx={{ position: 'sticky', bottom: 0, zIndex: 2, px: { xs: 1.5, md: 2 }, py: 1.5, borderTop: 1, borderColor: 'divider', bgcolor: 'background.paper', width: '100%' }}>
      <Stack direction="row" spacing={1.5} sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Button variant="text" onClick={() => setRestoreDefaultsOpen(true)}>恢复默认</Button>
        <Button variant="contained" disabled={!hasUnsavedChanges || busy} onClick={() => void saveAll()}>{busy ? '正在保存...' : '保存设置'}</Button>
      </Stack>
    </Paper>
      </Stack>
      </Box>
    </Box>
    <DangerConfirmDialog open={Boolean(confirm)} title="确认危险操作" description={confirmDescription(confirm)} warnings={confirmWarnings(confirm)} confirmText={confirm === 'restore' ? 'CONFIRM' : undefined} busy={busy} onClose={() => setConfirm(undefined)} onConfirm={() => {
      if (confirm === 'backup') void run(() => bridge.createBackup({ includeConfig: true, includeGeneratedCache: false }), '备份已创建')
      if (confirm === 'cache' && cachePreview) void run(() => bridge.cleanupImageCache(cachePreview.confirmationToken), '缓存已清理')
      if (confirm === 'thumbs') void run(() => bridge.rebuildImageCache(), '缩略图重建任务已创建')
      if (confirm === 'restore') void run(() => bridge.createRestorePlan(backupPath, 'all'), '恢复计划已创建，请重启后按计划恢复')
    }}/>
    <Dialog open={restoreDefaultsOpen} onClose={() => setRestoreDefaultsOpen(false)}>
      <DialogTitle>恢复默认设置</DialogTitle>
      <DialogContent><DialogContentText>将当前设置恢复为默认值，确认后会立即自动保存。</DialogContentText></DialogContent>
      <DialogActions><Button onClick={() => setRestoreDefaultsOpen(false)}>取消</Button><Button variant="contained" onClick={restoreDefaultsToDraft}>恢复默认值</Button></DialogActions>
    </Dialog>
    <Dialog open={createMediaRootOpen} onClose={() => setCreateMediaRootOpen(false)}>
      <DialogTitle>创建媒体存储根目录</DialogTitle>
      <DialogContent><DialogContentText>该目录不存在，是否创建并保存当前设置？只会创建根目录，不会移动、删除或重命名任何现有资源。</DialogContentText></DialogContent>
      <DialogActions>
        <Button onClick={() => setCreateMediaRootOpen(false)}>返回修改</Button>
        <Button variant="contained" disabled={busy} onClick={() => void saveAll(true)}>{busy ? '正在保存...' : '创建并保存'}</Button>
      </DialogActions>
    </Dialog>
    <Dialog open={leavePromptOpen} onClose={closeLeavePrompt}>
      <DialogTitle>设置尚未保存</DialogTitle>
      <DialogContent><DialogContentText>你有尚未保存的设置更改。</DialogContentText></DialogContent>
      <DialogActions>
        <Button onClick={() => void finishLeave('discard')}>放弃更改</Button>
        <Button onClick={closeLeavePrompt}>继续编辑</Button>
        <Button variant="contained" disabled={busy} onClick={() => void finishLeave('save')}>{busy ? '正在保存...' : '保存并离开'}</Button>
      </DialogActions>
    </Dialog>
    <Dialog open={Boolean(logPreview)} onClose={() => !busy && setLogPreview(undefined)} fullWidth maxWidth="md">
      <DialogTitle>确认清理历史日志</DialogTitle>
      <DialogContent dividers>
        {logPreview && <Stack spacing={1.5}>
          <Alert severity={logPreview.deletableCount ? 'warning' : 'info'}>将删除 {logPreview.deletableCount} 个历史日志，预计释放 {size(logPreview.deletableBytes)}。当前活动日志不会删除。</Alert>
          <Typography variant="body2" color="text.secondary">目录：{logPreview.logDirectory}</Typography>
          <Stack spacing={0.75}>{logPreview.files.slice(0, 24).map(file => <Paper key={file.path} variant="outlined" sx={{ p: 1, borderRadius: 1.5 }}>
            <Stack direction={{ xs: 'column', md: 'row' }} spacing={1} sx={{ justifyContent: 'space-between' }}>
              <Box><Typography sx={{ fontWeight: 800 }}>{file.name}</Typography><Typography variant="caption" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>{file.path}</Typography></Box>
              <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}><StatusBadge tone={file.eligible ? 'warning' : 'success'} label={file.reason}/><Typography variant="body2">{size(file.bytes)}</Typography></Stack>
            </Stack>
          </Paper>)}</Stack>
        </Stack>}
      </DialogContent>
      <DialogActions><Button onClick={() => setLogPreview(undefined)} disabled={busy}>取消</Button><Button color="error" variant="contained" disabled={busy || !logPreview?.deletableCount} onClick={cleanupLogs}>{busy ? '清理中...' : '确认清理'}</Button></DialogActions>
    </Dialog>
    <Snackbar open={Boolean(notice)} autoHideDuration={2500} onClose={() => setNotice('')} message={notice}/>
  </WorkspacePage>
}

function DataServerSection({ onRuntimeReady }: { onRuntimeReady?: () => void } = {}) {
  if (!clientCapabilities().canConfigureRuntime) return <Paper variant="outlined" sx={{ p: 2, borderRadius: 3 }}><Stack spacing={1}><Typography variant="h6">数据服务器</Typography><Typography>当前通过 fnOS Unified Gateway 连接服务器。</Typography><Typography color="text.secondary">浏览器模式不需要配置 ClientRuntime，也不会保存 NAS 访问 Token。</Typography></Stack></Paper>
  const [runtime, setRuntime] = useState<ClientRuntimeSettings>(currentClientRuntime() ?? { serverMode: 'Local', serverUrl: 'http://127.0.0.1:47831' })
  const [url, setUrl] = useState(runtime.serverUrl)
  const [info, setInfo] = useState<BridgeHealth & Partial<{ version: string; platform: string; databaseSchemaVersion: number }>>()
  const [message, setMessage] = useState('')
  const test = async () => {
    const normalized = url.trim().replace(/\/$/, '')
    if (!/^https?:\/\/[^\s]+$/i.test(normalized)) { setMessage('请输入有效的 http/https Server 地址。'); return }
    try {
      // Persist the candidate first so an unreachable NAS address remains
      // available for the next retry instead of silently reverting to the
      // previous (often stale) address after a failed fetch.
      const saved = await bridge.saveClientRuntime({ serverMode: 'Remote', serverUrl: normalized })
      setRuntime(saved)
      const health = await fetch(`${normalized}/health`).then(r => { if (!r.ok) throw new Error(`HTTP ${r.status}`); return r.json() as Promise<BridgeHealth> })
      if (health.product !== 'Local Media Manager') throw new Error('Server 类型不兼容。')
      const server = await bridge.serverInfo()
      setInfo({ ...health, ...server }); setMessage('地址可达。局域网 API 已连接，无需设备配对。'); onRuntimeReady?.()
    } catch (error) { setMessage(`连接失败：${error instanceof Error ? error.message : String(error)}`) }
  }
  const local = async () => { try { const saved = await bridge.saveClientRuntime({ serverMode: 'Local', serverUrl: 'http://127.0.0.1:47831' }); setRuntime(saved); setUrl(saved.serverUrl); setInfo(undefined); setMessage('已切换为本机服务，已立即生效。'); onRuntimeReady?.() } catch (error) { setMessage(`切换失败：${error instanceof Error ? error.message : String(error)}`) } }
  return <Paper variant="outlined" sx={{ p: 2, borderRadius: 3 }}><Stack spacing={1.5}><Typography variant="h6">数据服务器</Typography><Typography>运行方式：{runtime.serverMode === 'Remote' ? 'Docker / NAS Server' : '本机服务'}</Typography><Stack direction="row" spacing={1}><Button variant={runtime.serverMode === 'Local' ? 'contained' : 'outlined'} onClick={() => void local()}>本机服务</Button><Button variant={runtime.serverMode === 'Remote' ? 'contained' : 'outlined'} onClick={() => setRuntime({ ...runtime, serverMode: 'Remote' })}>Docker / NAS Server</Button></Stack><TextField label="服务器地址" value={url} onChange={e => setUrl(e.target.value)} disabled={runtime.serverMode !== 'Remote'} fullWidth helperText={runtime.serverMode === 'Remote' ? '建议使用稳定主机名（例如 WN-sol.local）或当前局域网地址；地址变更后可直接修改并测试连接。' : undefined}/><Button variant="outlined" onClick={() => void test()} disabled={runtime.serverMode !== 'Remote'}>测试连接</Button>{runtime.serverMode === 'Remote' && <Typography variant="body2" color="text.secondary">Remote 仅允许局域网访问，不使用设备配对、访问令牌或令牌刷新。</Typography>}{info && <Typography color="success.main">已连接 · {info.version} · {info.platform} · Schema {info.databaseSchemaVersion}</Typography>}{message && <Alert severity={message.startsWith('地址可达') || message.startsWith('已切换') ? 'success' : 'error'}>{message}</Alert>}</Stack></Paper>
}

function GeneralSection({ snapshot, system, setSystem, search, setSearch }: { snapshot: SettingsSnapshot; system: SystemSettings; setSystem: (value: SystemSettings) => void; search: SearchSettings; setSearch: (value: SearchSettings) => void }) {
  const [previewSwitchWidth, setPreviewSwitchWidth] = useState(45)
  const [previewSwitchHeight, setPreviewSwitchHeight] = useState(27)
  const previewSwitchThumb = Math.max(12, previewSwitchHeight - 8)
  const previewSwitchTranslate = Math.max(0, previewSwitchWidth - 8 - previewSwitchThumb)
  return <Stack spacing={2}>
    <SurfaceSection title="系统" description="应用界面语言与窗口关闭行为。语言设置只影响 Local Media Manager 界面，不影响同步、元数据或字幕语言。">
      <Stack spacing={1.5}>
        <SettingRow label="应用语言" description="设置界面使用的语言。" control={<Box sx={{ width: { xs: '100%', sm: 220 }, flexShrink: 0 }}><SegmentedControl label="" value={system.language} options={[{ value: 'system', label: '跟随系统' }, { value: 'zh-CN', label: '简体中文' }]} onChange={language => setSystem({ ...system, language })}/></Box>}/>
        <Alert severity="info">当前可维护语言为简体中文与跟随系统。英文资源不完整，因此本轮不提供正式 English 选项。</Alert>
        <SettingRow label="关闭主窗口时" description="关闭窗口后的处理方式。" control={<Box sx={{ width: { xs: '100%', sm: 220 }, flexShrink: 0 }}><SegmentedControl label="" value={system.closeBehavior} options={[{ value: 'exit', label: '退出应用' }, { value: 'minimizeToTray', label: '最小化到托盘' }]} onChange={closeBehavior => setSystem({ ...system, closeBehavior })}/></Box>}/>
        <SettingRow label="启动后最小化到托盘" description="保存后下次启动生效。" control={<SettingSwitch checked={system.startMinimizedToTray} onChange={event => setSystem({ ...system, startMinimizedToTray: event.target.checked })} sx={{ width: previewSwitchWidth, height: previewSwitchHeight, p: 0.5, '& .MuiSwitch-switchBase': { p: 0.5, '&.Mui-checked': { transform: `translateX(${previewSwitchTranslate}px)`, color: '#fff', '& + .MuiSwitch-track': { backgroundColor: 'primary.main', opacity: 1 } } }, '& .MuiSwitch-thumb': { width: previewSwitchThumb, height: previewSwitchThumb, boxShadow: 1 }, '& .MuiSwitch-track': { borderRadius: previewSwitchHeight / 2, backgroundColor: 'grey.400', opacity: 1 } }}/>}/>
        {import.meta.env.DEV && <Box sx={{ display: 'flex', gap: 1, alignItems: 'center', flexWrap: 'wrap', pl: { xs: 0, sm: 18 } }}>
          <Typography variant="caption" color="text.secondary">临时预览尺寸</Typography>
          <TextField size="small" type="number" label="长度" value={previewSwitchWidth} onChange={event => setPreviewSwitchWidth(Number(event.target.value) || 0)} sx={{ width: 96 }} slotProps={{ htmlInput: { min: 20, max: 200 } }}/>
          <TextField size="small" type="number" label="高度" value={previewSwitchHeight} onChange={event => setPreviewSwitchHeight(Number(event.target.value) || 0)} sx={{ width: 96 }} slotProps={{ htmlInput: { min: 16, max: 100 } }}/>
        </Box>}
        <Typography variant="body2" color="text.secondary">托盘菜单包含显示主窗口、隐藏主窗口和退出。退出会结束主程序及 Bridge 子进程。</Typography>
      </Stack>
    </SurfaceSection>
    <SearchSection search={search} setSearch={setSearch}/>
  </Stack>
}
function MetadataSection({ metaTube, setMetaTube }: { metaTube: MetaTubeSettings; setMetaTube: (value: MetaTubeSettings) => void }) {
  return <Stack spacing={2}>
    <SurfaceSection title="同步行为" description="元数据由 MetaTube、NFO 和同步流程统一维护，普通设置页不暴露内部字段。">
      <Stack spacing={1}>
        <SettingRow label="扫描后自动同步" description="扫描完成后自动执行元数据同步。" control={<SettingSwitch checked={metaTube.autoExecute} onChange={event => setMetaTube({ ...metaTube, autoExecute: event.target.checked })}/>}/>
        <SettingRow label="失败 3 次后暂停自动同步" description="同一番号或资源连续失败后不再自动同步。" control={<SettingSwitch disabled={!metaTube.autoExecute} checked={metaTube.skipRepeatedResourceFailures} onChange={event => setMetaTube({ ...metaTube, skipRepeatedResourceFailures: event.target.checked })}/>}/>
        <Typography variant="body2" color="text.secondary">仅统计自动同步中的番号不可用、无匹配结果和资源不存在。代理未开启、Docker 未启动、网络或网络盘异常、图片与 NFO 写入失败均不计入；手动同步始终可用。</Typography>
        <StatusBadge tone="info" label="同步元数据：只补缺"/>
        <StatusBadge tone="warning" label="重新同步：覆盖同步元数据和同步资源"/>
        <StatusBadge tone="success" label="收藏、评分、自定义标签、播放记录受保护"/>
        <Typography variant="body2" color="text.secondary">NFO 固定生成独立 .nfo 文件；若元数据错误，请重新同步或重新导入 NFO。</Typography>
      </Stack>
    </SurfaceSection>
  </Stack>
}

function PluginsSection({ snapshot, amane, setAmane, metaTube, setMetaTube, providerNetwork, setProviderNetwork, javBus, setJavBus, dmm, setDmm, javDb, setJavDb, minnano, setMinnano, wikipediaJp, setWikipediaJp, generatedCover, setGeneratedCover, setNotice, onSave }: {
  snapshot: SettingsSnapshot
  amane: AmaneSettings
  setAmane: (value: AmaneSettings) => void
  metaTube: MetaTubeSettings
  setMetaTube: (value: MetaTubeSettings) => void
  providerNetwork?: ProviderNetworkSettings
  setProviderNetwork: (value: ProviderNetworkSettings) => void
  javBus: JavBusSettings
  setJavBus: (value: JavBusSettings) => void
  dmm: WebMetadataSettings
  setDmm: (value: WebMetadataSettings) => void
  javDb: WebMetadataSettings
  setJavDb: (value: WebMetadataSettings) => void
  minnano: WebMetadataSettings
  setMinnano: (value: WebMetadataSettings) => void
  wikipediaJp: WebMetadataSettings
  setWikipediaJp: (value: WebMetadataSettings) => void
  generatedCover?: GeneratedCoverSettings
  setGeneratedCover: Dispatch<SetStateAction<GeneratedCoverSettings | undefined>>
  setNotice: (value: string) => void
  onSave: () => Promise<boolean>
}) {
  const capabilities = clientCapabilities()
  const [ffmpeg, setFfmpeg] = useState<FfmpegToolStatus>()
  const [ffmpegError, setFfmpegError] = useState('')
  const [ffmpegSettingsOpen, setFfmpegSettingsOpen] = useState(false)
  const [ffmpegSettings, setFfmpegSettings] = useState<FfmpegPluginSettings>()
  const [personDetection, setPersonDetection] = useState<PersonDetectionStatus>()
  const [amaneStatus, setAmaneStatus] = useState<AmaneToolStatus>()
  const [diagnostics, setDiagnostics] = useState<ProviderDiagnosticResult[]>([])
  const [diagnosticsBusy, setDiagnosticsBusy] = useState(false)
  const [diagnosticsError, setDiagnosticsError] = useState('')
  const [expandedPlugin, setExpandedPlugin] = useState<string>('')
  const network = providerNetwork ?? { proxyMode: 'System', proxyUrl: '', username: '', password: '' }
  const refreshFfmpeg = () => bridge.ffmpegStatus().then(setFfmpeg).catch((reason: Error) => setFfmpegError(reason.message))
  const openFfmpegSettings = () => Promise.all([bridge.ffmpegSettings(), bridge.personDetectionStatus()])
    .then(([settings, detection]) => { setFfmpegSettings(settings); setPersonDetection(detection); setFfmpegSettingsOpen(true) })
    .catch((reason: Error) => setNotice(reason.message))
  const saveFfmpegSettings = () => ffmpegSettings && bridge.saveFfmpegSettings(ffmpegSettings)
    .then(value => { setFfmpegSettings(value); setFfmpegSettingsOpen(false); setNotice('FFmpeg 插件设置已保存') })
    .catch((reason: Error) => setNotice(reason.message))
  const refreshAmane = () => bridge.amaneStatus().then(setAmaneStatus).catch((reason: Error) => setAmaneStatus({ success: false, provider: 'Amane', message: reason.message, elapsedMilliseconds: 0 }))
  const refreshDiagnostics = useCallback(() => {
    setDiagnosticsBusy(true)
    setDiagnosticsError('')
    bridge.providerDiagnostics()
      .then(results => {
        setDiagnostics(results)
        setNotice('网络来源检测已刷新；同步任务只会调用当前可达的来源。')
      })
      .catch((reason: Error) => setDiagnosticsError(reason.message))
      .finally(() => setDiagnosticsBusy(false))
  }, [setNotice])
  useEffect(() => { void refreshFfmpeg(); void refreshAmane(); void bridge.ffmpegSettings().then(setFfmpegSettings).catch((reason: Error) => setNotice(reason.message)) }, [])
  const toggleFfmpeg = (enabled: boolean) => {
    if (!ffmpegSettings) return
    const next = { ...ffmpegSettings, enabled }
    setFfmpegSettings(next)
    void bridge.saveFfmpegSettings(next).then(setFfmpegSettings).catch((reason: Error) => setNotice(reason.message))
  }
  useEffect(() => { refreshDiagnostics() }, [refreshDiagnostics])
  const resultFor = (provider: string) => diagnostics.find(item => item.provider === provider)
  const statusFor = (provider: string, configured = true) => {
    if (!configured) return '未配置'
    if (diagnosticsBusy) return '检测中'
    const result = resultFor(provider)
    if (!result) return '未检测'
    if (result.reachable) return '已连接'
    const text = result.message.toLowerCase()
    if (text.includes('timeout')) return '连接超时'
    if (provider === 'JavBus' && (text.includes('cloudflare') || text.includes('driver-verify') || text.includes('verification'))) {
      return javBus.cookie ? 'Cookie可能已失效 / 需要重新验证' : '需要验证 / 未配置 Cookie'
    }
    if (text.includes('auth') || text.includes('401') || text.includes('403')) return '认证失败'
    if (text.includes('json') || text.includes('format')) return '返回异常'
    return '不可用'
  }
  const statusTone = (status: string) => status === '已连接' ? 'success' : status === '检测中' ? 'info' : status === '未检测' || status === '未配置' ? 'neutral' : 'error'
  const updateTestResult = (name: string, work: Promise<{ success: boolean; provider: string; message: string; elapsedMilliseconds: number }>) => {
    work.then(result => {
      setDiagnostics(current => [...current.filter(item => item.provider !== result.provider), {
        provider: result.provider,
        reachable: result.success,
        scope: name === 'JavBus' ? 'title / director / series / tags / cover' : 'movie data / actors / tags / images',
        recommendation: result.success ? '当前无需处理' : '请检查配置、代理和服务状态',
        message: result.message,
        testedAt: new Date().toISOString(),
        elapsedMilliseconds: result.elapsedMilliseconds,
        status: result.success ? 'Available' : 'Unavailable',
        lastSuccessfulAt: result.success ? new Date().toISOString() : undefined,
      }])
      setNotice(result.message)
    }).catch((reason: Error) => setDiagnosticsError(reason.message))
  }
  const amaneStatusLabel = !amaneStatus
    ? '检测中'
    : amaneStatus.success
      ? '已连接并认证'
      : amaneStatus.message.includes('未启用') ? '未启用'
        : /401|403|unauthori[sz]ed|forbidden|token/i.test(amaneStatus.message) ? '认证失败'
          : /timeout|timed out|超时/i.test(amaneStatus.message) ? '连接超时'
            : '连接失败'
  const amaneStatusTone: 'success' | 'info' | 'neutral' | 'error' = amaneStatusLabel === '已连接并认证' ? 'success' : amaneStatusLabel === '检测中' ? 'info' : amaneStatusLabel === '未启用' ? 'neutral' : 'error'
  const amaneVersion = amaneStatus?.success ? amaneStatus.message.match(/版本\s+([^。]+)/)?.[1] : undefined
  return <Stack spacing={2}>
    <SurfaceSection title="外部同步服务" description="已启用的来源参与同步。连接检测不代表某部影片的图片一定可下载；测试操作不会写入影片数据库。">
      <Stack spacing={1}>
        <PluginRow title="Amane 增强同步" description="多源影片元数据、演员和图片资料补充。" status={amaneStatusLabel} tone={amaneStatusTone} enabled={amane.enabled} onEnabledChange={enabled => setAmane({ ...amane, enabled })} expanded={expandedPlugin === 'amane'} onToggle={() => setExpandedPlugin(expandedPlugin === 'amane' ? '' : 'amane')} onSave={onSave} actions={<><Button size="small" variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={diagnosticsBusy} onClick={() => { void refreshAmane(); refreshDiagnostics() }}>刷新检测</Button><Button size="small" variant="outlined" onClick={() => updateTestResult('Amane', bridge.testAmane(amane))}>测试同步</Button></>}>
          <TextField size="small" fullWidth label="Amane 服务地址" value={amane.baseUrl} onChange={event => setAmane({ ...amane, baseUrl: event.target.value })}/>
          <TextField size="small" fullWidth label="API Token" type="password" autoComplete="new-password" helperText="用于认证任务 API 和受保护图片请求。" value={amane.apiToken} onChange={event => setAmane({ ...amane, apiToken: event.target.value })}/>
        </PluginRow>
        <PluginRow title="MetaTube 同步服务" description="备用同步服务：影片搜索、演员、标签、封面和图片。" status={statusFor('MetaTube', Boolean(metaTube.baseUrl.trim()))} tone={statusTone(statusFor('MetaTube', Boolean(metaTube.baseUrl.trim())))} enabled={metaTube.enabled} onEnabledChange={enabled => setMetaTube({ ...metaTube, enabled })} expanded={expandedPlugin === 'metatube'} onToggle={() => setExpandedPlugin(expandedPlugin === 'metatube' ? '' : 'metatube')} onSave={onSave} actions={<><Button size="small" variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={diagnosticsBusy} onClick={refreshDiagnostics}>刷新检测</Button><Button size="small" variant="outlined" onClick={() => updateTestResult('MetaTube', bridge.testMetaTube(metaTube))}>测试同步</Button></>}>
          <TextField size="small" fullWidth label="服务地址" value={metaTube.baseUrl} onChange={event => setMetaTube({ ...metaTube, baseUrl: event.target.value })}/>
          <Button size="small" variant="outlined" sx={{ alignSelf: 'flex-start' }} onClick={() => window.open(metaTube.baseUrl, '_blank')}>打开服务</Button>
        </PluginRow>
        <PluginRow title="JavBus 在线数据源" description="影片标题、导演、系列、标签及封面补充。" status={statusFor('JavBus', Boolean((javBus.baseUrl || 'https://www.javbus.com/').trim()))} tone={statusTone(statusFor('JavBus', Boolean((javBus.baseUrl || 'https://www.javbus.com/').trim())))} enabled={javBus.enabled} onEnabledChange={enabled => setJavBus({ ...javBus, enabled })} expanded={expandedPlugin === 'javbus'} onToggle={() => setExpandedPlugin(expandedPlugin === 'javbus' ? '' : 'javbus')} onSave={onSave} actions={<><Button size="small" variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={diagnosticsBusy} onClick={refreshDiagnostics}>刷新检测</Button><Button size="small" variant="outlined" onClick={() => updateTestResult('JavBus', bridge.testJavBus(javBus))}>测试搜索</Button></>}>
          <TextField size="small" fullWidth label="当前域名" value={javBus.baseUrl} placeholder="https://www.javbus.com/" onChange={event => setJavBus({ ...javBus, baseUrl: event.target.value })}/>
          <TextField size="small" fullWidth type="password" label="Cookie" value={javBus.cookie} autoComplete="new-password" helperText="修改或清空后点击保存，会替换或删除已保存的 Cookie。" onChange={event => setJavBus({ ...javBus, cookie: event.target.value, cookieUpdateRequested: true })}/>
          {javBus.cookie && <Button size="small" variant="text" color="warning" sx={{ alignSelf: 'flex-start' }} onClick={() => setJavBus({ ...javBus, cookie: '', cookieUpdateRequested: true })}>清除已保存 Cookie</Button>}
          <MirrorField label="镜像域名" value={javBus.mirrorUrls} onChange={mirrorUrls => setJavBus({ ...javBus, mirrorUrls })}/>
          <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
            <Button size="small" variant="outlined" onClick={() => setNotice('JavBus 网络配置在当前设置区域中修改后请保存设置。')}>网络配置</Button>
            <Button size="small" variant="outlined" onClick={() => window.open(javBus.baseUrl || 'https://www.javbus.com/', '_blank')}>打开网站</Button>
          </Stack>
        </PluginRow>
      </Stack>
    </SurfaceSection>
    <SurfaceSection title="来源网络" description="代理和 JavBus 镜像设置会在保存后用于同步。">
      <Stack spacing={1.5}>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: '180px minmax(0,1fr)' }, gap: 1.5 }}>
          <TextField select size="small" label="代理模式" value={network.proxyMode} onChange={event => setProviderNetwork({ ...network, proxyMode: event.target.value as ProviderNetworkSettings['proxyMode'] })}>
            <MenuItem value="System">系统代理</MenuItem>
            <MenuItem value="Direct">直连</MenuItem>
            <MenuItem value="Manual">手动代理</MenuItem>
          </TextField>
          <TextField size="small" label="手动代理地址" placeholder="http://127.0.0.1:7890" value={network.proxyUrl} disabled={network.proxyMode !== 'Manual'} onChange={event => setProviderNetwork({ ...network, proxyUrl: event.target.value })}/>
        </Box>
        <Alert severity="info">旧的 DMM、JavDB、Minnano、Wikipedia JP 配置会被安全忽略，不参与影片同步。</Alert>
      </Stack>
    </SurfaceSection>
    {diagnosticsError && <Alert severity="warning">{diagnosticsError}</Alert>}
    <SurfaceSection title="FFmpeg 截图工具" description="用于截图、缩略图、预览图、GIF 和视频信息读取。">
      <PluginRow showSettingsButton={false} title="FFmpeg 截图工具" description="截图、缩略图、预览图、GIF 和视频信息读取。" status={ffmpeg?.found ? '已检测到' : '未检测到'} tone={ffmpeg?.found ? 'success' : 'warning'} enabled={ffmpegSettings?.enabled ?? true} onEnabledChange={toggleFfmpeg} expanded={false} onToggle={() => undefined} actions={<><Button size="small" variant="outlined" startIcon={<RefreshRoundedIcon/>} onClick={refreshFfmpeg}>重新检测</Button><Button size="small" variant="outlined" onClick={openFfmpegSettings}>设置</Button></>}>
        <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>{ffmpeg?.message || ffmpegError || '正在检测 FFmpeg...'}</Typography>
        <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>插件目录：{ffmpeg?.pluginDirectory || 'plugins\\ffmpeg'}</Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          {capabilities.canOpenLocalFolder && <Button size="small" variant="outlined" startIcon={<FolderRoundedIcon/>} onClick={() => {
            const directory = ffmpeg?.pluginDirectory
            if (!directory) return
            desktopPlatform.openDirectory(directory).then(setNotice).catch((reason: Error) => setNotice(reason.message))
          }}>打开插件目录</Button>}
          <Button size="small" variant="outlined" startIcon={<CloudDownloadRoundedIcon/>} onClick={() => window.open('https://www.gyan.dev/ffmpeg/builds/', '_blank')}>下载</Button>
          {ffmpeg?.version && <Chip size="small" label={ffmpeg.version}/>} {ffmpeg?.probeVersion && <Chip size="small" label={ffmpeg.probeVersion}/>}
        </Stack>
      </PluginRow>
    </SurfaceSection>
    <FfmpegSettingsDialog open={ffmpegSettingsOpen} value={ffmpegSettings} detection={personDetection}
      onChange={setFfmpegSettings} onClose={() => setFfmpegSettingsOpen(false)} onSave={() => void saveFfmpegSettings()}/>
  </Stack>
  const groups = [...new Set(snapshot.servers.map(item => item.pluginId || 'legacy'))]
    .map(id => ({ id, servers: snapshot.servers.filter(item => (item.pluginId || 'legacy') === id) }))
  return <Stack spacing={2}>
    <SurfaceSection title="同步源开关" description="恢复手动启用/停用 Provider；保存设置后生效。网络诊断仍会自动跳过不可达来源。">
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2,minmax(0,1fr))' }, gap: 1.5 }}>
        <ProviderSwitchCard title="MetaTube" description="影片搜索 / 演员 / 标签 / 图片" checked={metaTube.enabled} onChange={enabled => setMetaTube({ ...metaTube, enabled })}/>
        <ProviderSwitchCard title="DMM" description="影片搜索 / 演员 / 标签 / 封面" checked={dmm.enabled} onChange={enabled => setDmm({ ...dmm, enabled })}/>
        <ProviderSwitchCard title="JavDB" description="番号 / 演员 / 标签搜索" checked={javDb.enabled} onChange={enabled => setJavDb({ ...javDb, enabled })}/>
        <ProviderSwitchCard title="JavBus" description="影片标题 / 演员 / 导演 / 系列 / 标签 / 封面" checked={javBus.enabled} onChange={enabled => setJavBus({ ...javBus, enabled })}/>
        <ProviderSwitchCard title="Minnano" description="演员生日 / 身高 / 罩杯" checked={minnano.enabled} onChange={enabled => setMinnano({ ...minnano, enabled })}/>
        <ProviderSwitchCard title="Wikipedia JP" description="演员生日 / 出生地 / 活动时期 / 简介" checked={wikipediaJp.enabled} onChange={enabled => setWikipediaJp({ ...wikipediaJp, enabled })}/>
        <ProviderSwitchCard title="Amane" description="演员资料 / 别名 / 生日 / 身高 / 头像" checked={amane.enabled} onChange={enabled => setAmane({ ...amane, enabled })}/>
      </Box>
    </SurfaceSection>
    <SurfaceSection title="演员资料来源优先级" description="数字越小越先尝试；每个来源只补充空字段，已填写或手动保护的资料保持原样。">
      <Box sx={{ px: 2, py: 1.5, display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(3,minmax(0,1fr))' }, gap: 1.5 }}>
        <TextField select size="small" label="Minnano 优先级" value={minnano.priority} onChange={event => setMinnano({ ...minnano, priority: Number(event.target.value) })}>{[1, 2, 3, 4, 5].map(value => <MenuItem key={value} value={value}>{value}</MenuItem>)}</TextField>
        <TextField select size="small" label="Wikipedia JP 优先级" value={wikipediaJp.priority} onChange={event => setWikipediaJp({ ...wikipediaJp, priority: Number(event.target.value) })}>{[1, 2, 3, 4, 5].map(value => <MenuItem key={value} value={value}>{value}</MenuItem>)}</TextField>
        <TextField select size="small" label="Amane 优先级" value={amane.actorProfilePriority} onChange={event => setAmane({ ...amane, actorProfilePriority: Number(event.target.value) })}>{[1, 2, 3, 4, 5].map(value => <MenuItem key={value} value={value}>{value}</MenuItem>)}</TextField>
      </Box>
    </SurfaceSection>
    <SurfaceSection title="Provider 网络" description="这里只放影响所有同步源的少量网络选项；保存设置后生效，重新检测可立即查看结果。">
      <Stack spacing={1.5}>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: '180px minmax(0,1fr)' }, gap: 1.5 }}>
          <TextField select size="small" label="代理方式" value={network.proxyMode} onChange={event => setProviderNetwork({ ...network, proxyMode: event.target.value as ProviderNetworkSettings['proxyMode'] })}>
            <MenuItem value="System">系统代理</MenuItem>
            <MenuItem value="Direct">直连</MenuItem>
            <MenuItem value="Manual">手动代理</MenuItem>
          </TextField>
          <TextField size="small" label="手动代理地址" placeholder="http://127.0.0.1:7890" value={network.proxyUrl} disabled={network.proxyMode !== 'Manual'} onChange={event => setProviderNetwork({ ...network, proxyUrl: event.target.value })}/>
        </Box>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(3,minmax(0,1fr))' }, gap: 1.5 }}>
          <MirrorField label="JavBus 镜像域名" value={javBus.mirrorUrls} onChange={mirrorUrls => setJavBus({ ...javBus, mirrorUrls })}/>
          <MirrorField label="JavDB 镜像域名" value={javDb.mirrorUrls} onChange={mirrorUrls => setJavDb({ ...javDb, mirrorUrls })}/>
          <MirrorField label="DMM 镜像域名" value={dmm.mirrorUrls} onChange={mirrorUrls => setDmm({ ...dmm, mirrorUrls })}/>
        </Box>
        <Alert severity="info">另一个软件的本地配置可解析出 ProxyConfig、Servers、Cookie 和 Headers；本轮先支持代理与镜像域名，敏感 Cookie/Header 不在界面明文展示。</Alert>
      </Stack>
    </SurfaceSection>
    <ProviderDiagnosticSection
      title="搜索来源诊断"
      description="这里统一展示 MetaTube、DMM、JavDB、JavBus 在当前网络下的最小可达性与搜索链影响。软件启动后会自动检测；同步时只调用当前可达的来源。"
      providers={["MetaTube", "DMM", "JavDB", "JavBus"]}
      diagnostics={diagnostics}
      busy={diagnosticsBusy}
      error={diagnosticsError}
      onRefresh={refreshDiagnostics}
    />
    <ProviderDiagnosticSection
      title="演员信息获取诊断"
      description="这里统一展示演员来源在当前网络下的最小可达性与补全影响。不可达来源会被同步流程跳过。"
      providers={["Minnano", "Wikipedia JP", "Amane"]}
      diagnostics={diagnostics}
      busy={diagnosticsBusy}
      error={diagnosticsError}
      onRefresh={refreshDiagnostics}
    />
    <SurfaceSection title="FFmpeg 截图工具" description="用于截图、缩略图、预览图、GIF 和视频信息读取；软件默认不内置。">
      <Stack spacing={1.25}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
          {ffmpeg?.found ? <VerifiedRoundedIcon color="success"/> : <CloudOffRoundedIcon color="disabled"/>}
          <StatusBadge tone={ffmpeg?.found ? 'success' : 'warning'} label={ffmpeg?.found ? '已检测到' : '未检测到'}/>
          {ffmpeg?.version && <Chip size="small" label={ffmpeg?.version}/>}
          {ffmpeg?.probeVersion && <Chip size="small" label={ffmpeg?.probeVersion}/>}
        </Stack>
        <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>{ffmpeg?.message || ffmpegError || '正在检测 FFmpeg...'}</Typography>
        <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>请将 ffmpeg.exe 与 ffprobe.exe 复制到：{ffmpeg?.pluginDirectory || 'plugins\\ffmpeg'}。升级软件不会删除该目录。</Typography>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          {capabilities.canOpenLocalFolder && <Button variant="outlined" startIcon={<FolderRoundedIcon/>} onClick={() => {
            const directory = ffmpeg?.pluginDirectory
            if (!directory) return
            desktopPlatform.openDirectory(directory).then(setNotice).catch((reason: Error) => setNotice(reason.message))
          }}>打开插件目录</Button>}
          <Button variant="outlined" startIcon={<CloudDownloadRoundedIcon/>} onClick={() => window.open('https://www.gyan.dev/ffmpeg/builds/', '_blank')}>下载</Button>
          <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} onClick={refreshFfmpeg}>刷新检测</Button>
        </Stack>
      </Stack>
    </SurfaceSection>
    <GeneratedCoverSettingsSection value={generatedCover} setValue={setGeneratedCover}/>
    <SurfaceSection title="兼容 Provider" description="旧配置中可识别的元数据服务；仅作为兼容状态展示。">
      {groups.length ? <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(240px,1fr))', gap: 1 }}>
        {groups.map(group => <Card key={group.id} variant="outlined"><CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
            <ExtensionRoundedIcon color="primary"/>
            <Box sx={{ minWidth: 0, flex: 1 }}><Typography sx={{ fontWeight: 850 }}>{pluginDisplayName(group.id)}</Typography><Typography variant="caption" color="text.secondary">{group.servers.length} 个服务地址</Typography></Box>
            <StatusBadge tone={group.servers.some(server => server.enabled) ? 'success' : 'neutral'} label={group.servers.some(server => server.enabled) ? '已启用' : '未启用'}/>
          </Stack>
        </CardContent></Card>)}
      </Box> : <Alert severity="info">当前没有兼容 Provider 配置。</Alert>}
    </SurfaceSection>
  </Stack>
}

function PluginRow({ title, description, status, tone, enabled, onEnabledChange, expanded, onToggle, onSave, actions, children, showSettingsButton = true }: { title: string; description: string; status: string; tone: 'success' | 'info' | 'neutral' | 'warning' | 'error'; enabled?: boolean; onEnabledChange?: (enabled: boolean) => void; expanded: boolean; onToggle: () => void; onSave?: () => Promise<boolean>; actions?: ReactNode; children: ReactNode; showSettingsButton?: boolean }) {
  return <Paper variant="outlined" sx={{ borderRadius: 2, overflow: 'hidden' }}>
    <Box sx={{ px: { xs: 1.5, md: 2 }, py: 1.25 }}>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.5} sx={{ alignItems: { md: 'center' }, justifyContent: 'space-between' }}>
        <Box sx={{ minWidth: 0, flex: 1 }}><Typography sx={{ fontWeight: 850 }}>{title}</Typography><Typography variant="body2" color="text.secondary">{description}</Typography></Box>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
          <StatusBadge tone={tone} label={status}/>
          {onEnabledChange && <SettingSwitch size="small" checked={Boolean(enabled)} onChange={event => onEnabledChange(event.target.checked)}/>}
          {actions}
          {showSettingsButton && <Button size="small" variant="outlined" onClick={onToggle}>设置</Button>}
        </Stack>
      </Stack>
    </Box>
    {showSettingsButton && <Dialog open={expanded} onClose={onToggle} fullWidth maxWidth={false} sx={{ '& .MuiDialog-container': { alignItems: 'center', justifyContent: 'flex-start' }, '& .MuiDialog-paper': { ml: { xs: 'calc(220px + 16px)', md: 'calc(220px + 24px)', lg: 'calc(220px + 24px + 230px + 16px)' }, mr: { xs: 1, md: 3 }, width: { xs: 'calc(100vw - 220px - 32px)', md: 'min(900px, calc(100vw - 220px - 48px))', lg: 'min(900px, calc(100vw - 220px - 230px - 24px - 16px - 48px))' }, maxWidth: 'none' } }}>
      <DialogTitle>{title} 设置</DialogTitle>
      <DialogContent dividers><Stack spacing={1.5}>{children}</Stack></DialogContent>
      <DialogActions><Button onClick={onToggle}>关闭</Button>{onSave && <Button variant="contained" onClick={async () => { const saved = await onSave(); if (saved) onToggle() }}>保存插件设置</Button>}</DialogActions>
    </Dialog>}
  </Paper>
}

function ProviderSwitchCard({ title, description, checked, onChange }: { title: string; description: string; checked: boolean; onChange: (checked: boolean) => void }) {
  return <Card variant="outlined" sx={{ borderRadius: 2.5 }}>
    <CardContent sx={{ py: 1.5, '&:last-child': { pb: 1.5 } }}>
      <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center' }}>
        <Box sx={{ minWidth: 0, flex: 1 }}>
          <Typography sx={{ fontWeight: 900 }}>{title}</Typography>
          <Typography variant="body2" color="text.secondary">{description}</Typography>
        </Box>
        <FormControlLabel
          control={<SettingSwitch checked={checked} onChange={event => onChange(event.target.checked)}/>}
          label={checked ? '启用' : '停用'}
          labelPlacement="start"
          sx={{ m: 0 }}
        />
      </Stack>
    </CardContent>
  </Card>
}

function ScraperServiceCard({ title, description, status, tone, enabled, onEnabledChange, address, version, auth, capabilities, diagnostic, actions, children }: {
  title: string
  description: string
  status: string
  tone: 'success' | 'info' | 'neutral' | 'error' | 'warning'
  enabled: boolean
  onEnabledChange: (enabled: boolean) => void
  address: string
  version: string
  auth: string
  capabilities: string
  diagnostic?: ProviderDiagnosticResult
  actions: ReactNode
  children?: ReactNode
}) {
  return <SurfaceSection title={title} description={description}>
    <Stack spacing={1.25}>
      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
          {status === '已连接' || status === 'API 已连接' ? <VerifiedRoundedIcon color="success"/> : <CloudOffRoundedIcon color={status === '检测中' ? 'info' : 'disabled'}/>}
          <StatusBadge tone={tone} label={status}/>
          <Chip size="small" label={version}/>
          <Chip size="small" label={auth}/>
        </Stack>
        <FormControlLabel control={<SettingSwitch checked={enabled} onChange={event => onEnabledChange(event.target.checked)}/>} label="用于同步" labelPlacement="start" sx={{ m: 0 }}/>
      </Stack>
      <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>地址：{address}</Typography>
      <Typography variant="body2" color="text.secondary">可用能力：{capabilities}</Typography>
      <Typography variant="body2" color="text.secondary">最近检测：{diagnostic?.testedAt ? new Date(diagnostic.testedAt).toLocaleString() : '未检测'}</Typography>
      <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>{diagnostic?.message || '软件会自动检测来源；同步时只调用已启用且可用的来源。'}</Typography>
      {children && <Stack spacing={1}>{children}</Stack>}
      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>{actions}</Stack>
    </Stack>
  </SurfaceSection>
}

function MirrorField({ label, value, onChange }: { label: string; value?: string[]; onChange: (value: string[]) => void }) {
  return <TextField
    size="small"
    label={label}
    placeholder="https://example.com/, https://example2.com/"
    value={(value ?? []).join(', ')}
    onChange={event => onChange(event.target.value.split(',').map(item => item.trim()).filter(Boolean))}
    helperText="多个地址用英文逗号分隔"
  />
}
function ProviderDiagnosticSection({ title, description, providers, diagnostics, busy, error, onRefresh }: {
  title: string
  description: string
  providers: string[]
  diagnostics: ProviderDiagnosticResult[]
  busy: boolean
  error: string
  onRefresh: () => void
}) {
  return <SurfaceSection title={title} description={description}>
    <Stack spacing={1.5}>
      <Stack direction="row" spacing={1} useFlexGap sx={{ justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap' }}>
        <Alert severity="info" sx={{ flex: 1 }}>默认配置已内置；网络正常的来源会参与同步，网络连不上的来源会自动跳过。</Alert>
        <Button variant="outlined" startIcon={<RefreshRoundedIcon/>} disabled={busy} onClick={onRefresh}>{busy ? '检测中...' : '重新检测'}</Button>
      </Stack>
      {error && <Alert severity="warning">{error}</Alert>}
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2,minmax(0,1fr))' }, gap: 1.5 }}>
        {providers.map(provider => <ProviderDiagnosticCard key={provider} provider={provider} result={diagnostics.find(item => item.provider === provider)} busy={busy}/>) }
      </Box>
    </Stack>
  </SurfaceSection>
}

function ProviderDiagnosticCard({ provider, result, busy }: { provider: string; result?: ProviderDiagnosticResult; busy: boolean }) {
  const status = !result && busy ? '检测中' : result ? providerReadinessLabel(result.status) : '待检测'
  const recommendation = result?.recommendation || '启动后自动检测；同步前会按检测结果过滤来源。'
  const message = result?.message || '尚未返回检测结果。'
  const tone = result?.status === 'Available' ? 'success' : result?.status === 'Partial' ? 'warning' : result ? 'error' : 'neutral'
  return <Card variant="outlined" sx={{ borderRadius: 2.5 }}>
    <CardContent>
      <Stack spacing={1.1}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
          <Typography sx={{ fontWeight: 900 }}>{provider}</Typography>
          <StatusBadge tone={tone} label={status}/>
        </Stack>
        <Typography variant="body2" color="text.secondary">影响范围 <Box component="span" sx={{ fontFamily: 'monospace' }}>{result?.scope || '—'}</Box></Typography>
        <Typography variant="body2" color="text.secondary">建议动作　{recommendation}</Typography>
        <Typography variant="caption" color="text.secondary" sx={{
          overflowWrap: 'anywhere',
          display: '-webkit-box',
          WebkitLineClamp: 3,
          WebkitBoxOrient: 'vertical',
          overflow: 'hidden',
        }}>{message}</Typography>
      </Stack>
    </CardContent>
  </Card>
}
function ImagesSection({ cachePreview, setCachePreview, onClean, onThumbs }: { cachePreview?: ImageCachePreview; setCachePreview: (v: ImageCachePreview) => void; onClean: () => void; onThumbs: () => void }) {
  return <SurfaceSection title="图片与缓存" description="清理只影响 .lmm-cache 中可重建缩略图，不删除源图。"><Stack spacing={1.5}>{cachePreview && <Alert severity="warning">预计可清理 {cachePreview.entries} 条，{size(cachePreview.bytes)}，缺失记录 {cachePreview.missingEntries} 条。</Alert>}<Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}><Button variant="outlined" onClick={() => bridge.imageCachePreview().then(setCachePreview)}>检查缓存</Button><Button color="error" variant="outlined" disabled={!cachePreview} onClick={onClean}>清理缓存</Button><Button variant="outlined" onClick={onThumbs}>重建 Thumbnail</Button></Stack></Stack></SurfaceSection>
}
function MediaStorageSection({ metaTube, setMetaTube, mediaStorage, defaults, runtimeStorage, setMediaStorage, setNotice }: { metaTube: MetaTubeSettings; setMetaTube: (value: MetaTubeSettings) => void; mediaStorage: MediaStorageSettings; defaults: MediaStorageSettings; runtimeStorage?: RuntimeStorageInfo; setMediaStorage: (v: MediaStorageSettings) => void; setNotice: (v: string) => void }) {
  const [visibleRootPath, setVisibleRootPath] = useState('')
  const [authorizedRoots, setAuthorizedRoots] = useState<MediaDirectoryListing>()
  const capabilities = clientCapabilities()
  useEffect(() => {
    if (!capabilities.isWeb) return
    let active = true
    void bridge.mediaDirectories('/media-roots').then(value => { if (active) setAuthorizedRoots(value) }).catch(() => { if (active) setAuthorizedRoots(undefined) })
    return () => { active = false }
  }, [capabilities.isWeb])
  useEffect(() => {
    if (!capabilities.isWeb || !mediaStorage.rootPath) {
      setVisibleRootPath('')
      return
    }
    let active = true
    void describeFolder(mediaStorage.rootPath).then(value => { if (active) setVisibleRootPath(value) }).catch(() => undefined)
    return () => { active = false }
  }, [capabilities.isWeb, mediaStorage.rootPath])
  const [pickerOpen, setPickerOpen] = useState(false)
  const chooseRoot = async () => {
    try {
      if (capabilities.isWeb) { setPickerOpen(true); return }
      const selected = await selectFolder({ purpose: 'local-directory', title: '选择媒体资源存储文件夹' })
      if (selected) setMediaStorage({ ...mediaStorage, rootPath: selected.path })
    } catch (reason) {
      setNotice((reason as Error).message)
    }
  }
  const openRoot = () => {
    if (!capabilities.canOpenLocalFolder) {
      setNotice('远程媒体无法直接打开文件位置。')
      return
    }
    desktopPlatform.openDirectory(mediaStorage.rootPath).then(setNotice).catch((reason: Error) => setNotice(reason.message))
  }
  return <Stack spacing={2}>
    <AuthorizedDirectoryPicker open={pickerOpen} title="选择媒体文件夹" onClose={() => setPickerOpen(false)} onSelect={path => setMediaStorage({ ...mediaStorage, rootPath: path })}/>
    {capabilities.isWeb && <SurfaceSection title="媒体目录授权" description="fnOS 已授权的存储根目录会显示在这里；根目录挂载后，其下新增子目录无需再次授权或重建。">
      <Stack spacing={1.25}>
        {authorizedRoots?.available
          ? <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>{authorizedRoots.directories.map(item => <Chip key={item.path} label={item.name}/>)}</Stack>
          : <Alert severity="info">{authorizedRoots?.message || '尚未读取到已授权的媒体根目录。请先在 fnOS 应用设置 → 访问权限中授权存储空间根目录（例如存储空间 1、存储空间 3）。'}</Alert>}
        <Alert severity="info">媒体访问权限只能由 fnOS 用户在应用设置中授予，LMM 不会自行提升文件权限。建议授权存储空间根目录，而不是逐个添加子文件夹。</Alert>
      </Stack>
    </SurfaceSection>}
    <MetadataSection metaTube={metaTube} setMetaTube={setMetaTube}/>
    {capabilities.isDesktop && mediaStorage.usingFallbackDefault && <Alert severity="info">检测到默认数据目录不可写，当前默认使用“我的文档\Local Media Manager\MediaStorage”。</Alert>}
    <SurfaceSection title={capabilities.isWeb ? '媒体资源存储目录' : '媒体资源根目录'} description={capabilities.isWeb ? '由 Docker 持久卷提供，用于保存海报、缩略图、背景图、预览图、截图、GIF 和 NFO。' : '用于保存海报、缩略图、背景图、预览图、截图、GIF 和 NFO。修改后不会自动移动现有文件。'}>
      <Stack spacing={1.5}>
        {capabilities.isWeb && <SettingRow label="已选择 NAS 目录" description="这里显示 fnOS 返回的实际可见目录；后台保存的挂载标识不会展示给用户。" control={<TextField size="small" fullWidth label="已选择 NAS 目录" value={visibleRootPath || (mediaStorage.rootPath ? '正在读取目录名称…' : '未选择')} slotProps={{ input: { readOnly: true } }}/>}/>}
        <SettingRow label="容器实际路径" description={capabilities.isWeb ? 'Server 在容器内始终使用固定路径；fnOS 会把上面的 NAS 目录挂载到这里。' : '使用“更换文件夹”选择位置，不需要手工填写路径。'} control={<TextField size="small" fullWidth label="容器实际路径" value={capabilities.isWeb ? (runtimeStorage?.mediaStorageContainerPath || SERVER_MEDIA_STORAGE_ROOT) : (mediaStorage.rootPath || '默认位置')} slotProps={{ input: { readOnly: true } }}/>}/>
        {capabilities.isWeb && <Alert severity="info">保存后会迁移软件生成的图片、NFO 和缓存资源，并保持影片目录结构；电影原始视频文件不会移动。fnOS 会把上面的 NAS 目录挂载到 `/media-storage`。</Alert>}
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          <Button variant="outlined" onClick={chooseRoot}>{capabilities.isWeb ? '选择 NAS 目录' : '更换文件夹'}</Button>
          {capabilities.isDesktop && <Button variant="outlined" onClick={openRoot}>打开文件夹</Button>}
          <Button variant="text" onClick={() => setMediaStorage({ ...mediaStorage, rootPath: capabilities.isWeb ? SERVER_MEDIA_STORAGE_ROOT : defaults.rootPath })}>使用默认路径</Button>
        </Stack>
        {capabilities.isDesktop && mediaStorage.rootPath && <Box component="details"><Typography component="summary" variant="caption" color="text.secondary" sx={{ cursor: 'pointer' }}>高级信息</Typography><Typography variant="caption" color="text.secondary">本机路径：{mediaStorage.rootPath}</Typography></Box>}
      </Stack>
    </SurfaceSection>
    <SurfaceSection title="资源目录结构" description="所有软件生成的资源统一放在同一部影片的目录中，目录规则固定，避免维护两套结构。">
      <Stack spacing={1}>
        <Typography variant="body2" color="text.secondary">{mediaStorage.rootPath || 'MediaStorage'}/&lt;影片编号&gt;/</Typography>
        <Box component="ul" sx={{ m: 0, pl: 3, color: 'text.secondary' }}>
          {['&lt;影片编号&gt;-poster.jpg（海报）', '&lt;影片编号&gt;-thumb.jpg（缩略图）', '&lt;影片编号&gt;-fanart.jpg（背景图）', '&lt;影片编号&gt;-wallcrop.jpg（影片墙裁切图）', '&lt;影片编号&gt;-preview-01.jpg（预览图）', '&lt;影片编号&gt;-screenshot-01.jpg（截图）', '&lt;影片编号&gt;.gif（GIF）', '&lt;影片编号&gt;.nfo（NFO 元数据）'].map(item => <Typography component="li" variant="body2" key={item} dangerouslySetInnerHTML={{ __html: item }} />)}
        </Box>
        <Typography variant="caption" color="text.secondary">保存时仍兼容旧配置字段；新写入和迁移统一使用以上结构。</Typography>
      </Stack>
    </SurfaceSection>
  </Stack>
}
function PlaybackSection({ playback, setPlayback }: { playback: PlaybackSettings; setPlayback: (v: PlaybackSettings) => void }) {
  const capabilities = clientCapabilities()
  const [pickerError, setPickerError] = useState('')
  const choosePlayer = async () => {
    try {
      setPickerError('')
      const selected = await selectFile('executable', '.exe')
      if (selected?.path) setPlayback({ ...playback, playerPath: selected.path, useSystemDefault: false })
    } catch (reason) { setPickerError((reason as Error).message) }
  }
  const playerName = playback.playerPath.split(/[\\/]/).filter(Boolean).at(-1) || '尚未选择'
  return <SurfaceSection title="播放器设置" description="这些偏好保存在当前 LMM 数据库中，升级时随现有设置保留。"><Stack spacing={1.5}>
    <SettingRow label="记住播放器位置" description="下次打开播放器时恢复窗口位置。" control={<SettingSwitch checked={playback.rememberPosition} onChange={event => setPlayback({ ...playback, rememberPosition: event.target.checked })}/>}/>
    <SettingRow label="记住播放器大小" description="下次打开播放器时恢复窗口尺寸。" control={<SettingSwitch checked={playback.rememberSize} onChange={event => setPlayback({ ...playback, rememberSize: event.target.checked })}/>}/>
    <SettingRow label="默认播放模式" description="选择播放器打开时的窗口模式。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={playback.defaultMode} options={[{ value: 'floating', label: '悬浮窗口' }, { value: 'fullscreen', label: '全屏播放' }]} onChange={defaultMode => setPlayback({ ...playback, defaultMode })}/></Box>}/>
    <SettingRow label="快进一次" description="右方向键或快进操作跳过的时间。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={String(playback.seekForwardSeconds)} options={[5, 10, 20, 30, 60].map(item => ({ value: String(item), label: String(item) }))} onChange={next => setPlayback({ ...playback, seekForwardSeconds: Number(next) })}/></Box>}/>
    <SettingRow label="快退一次" description="左方向键或快退操作返回的时间。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={String(playback.seekBackwardSeconds)} options={[3, 5, 10, 20, 30].map(item => ({ value: String(item), label: String(item) }))} onChange={next => setPlayback({ ...playback, seekBackwardSeconds: Number(next) })}/></Box>}/>
    <SettingRow label="记住播放进度" control={<SettingSwitch checked={playback.rememberProgress} onChange={event => setPlayback({ ...playback, rememberProgress: event.target.checked })}/>}/>
    <SettingRow label="记住播放音量" control={<SettingSwitch checked={playback.rememberVolume} onChange={event => setPlayback({ ...playback, rememberVolume: event.target.checked })}/>}/>
    <SettingRow label="默认静音播放" control={<SettingSwitch checked={playback.defaultMuted} onChange={event => setPlayback({ ...playback, defaultMuted: event.target.checked })}/>}/>
    {!capabilities.isWeb && <><Divider/><FormControlLabel control={<SettingSwitch checked={playback.useSystemDefault} onChange={event => setPlayback({ ...playback, useSystemDefault: event.target.checked })}/>} label="跟随 Windows 默认播放器"/>
    {!playback.useSystemDefault && <><TextField size="small" label="指定播放器" value={playerName} slotProps={{ input: { readOnly: true } }}/><Button variant="outlined" onClick={() => void choosePlayer()}>选择播放器</Button></>}</>}
    {pickerError && <Alert severity="warning">{pickerError}</Alert>}
  </Stack></SurfaceSection>
}
function MovieWallSection({ value, setValue }: { value: MovieWallDisplaySettings; setValue: (value: MovieWallDisplaySettings) => void }) {
  const sizes: { key: MovieWallDisplaySettings['posterSize']; label: string; width: number; height: number }[] = [
    { key: 'small', label: '小', width: 46, height: 64 },
    { key: 'medium', label: '中', width: 58, height: 72 },
    { key: 'large', label: '大', width: 78, height: 64 },
  ]
  const orientations: { key: MovieWallDisplaySettings['posterOrientation']; label: string; description: string; width: number; height: number }[] = [
    { key: 'landscape', label: '横版海报', description: '显示横幅大图', width: 140, height: 78 },
    { key: 'portrait', label: '竖版海报', description: '显示竖向封面图', width: 66, height: 96 },
  ]
  const imageSources: { key: MovieWallDisplaySettings['wallImageSource']; label: string }[] = [
    { key: 'poster', label: '海报' },
    { key: 'thumbnail', label: '缩略图' },
    { key: 'fanart', label: '背景图' },
  ]
  return <SurfaceSection title="影片墙显示" description="统一调整影片墙卡片密度和海报比例，所有复用 MovieWall 的页面同步生效。">
    <Stack spacing={2}>
      <Box>
        <VisualChoiceRow label="影片卡片大小" description="影响卡片视图的海报尺寸和每页可见密度。" options={sizes} value={value.posterSize} onChange={posterSize => setValue({ ...value, posterSize })}/>
      </Box>
      <Box>
        <VisualChoiceRow label="海报方向" description="只影响卡片视图；列表视图保持现有布局。" options={orientations.map(option => ({ ...option, label: option.key === 'landscape' ? '横版' : '竖版' }))} value={value.posterOrientation} onChange={posterOrientation => setValue({ ...value, posterOrientation })}/>
      </Box>
      <Stack spacing={1.5}>
        <VisualChoiceRow label="展示墙图片来源" description="影片墙卡片使用的图片来源。" options={imageSources.map(option => ({ key: option.key, label: option.label }))} value={value.wallImageSource} onChange={wallImageSource => setValue({ ...value, wallImageSource })}/>
        <VisualChoiceRow label="详情页图片来源" description="详情页使用的背景图片来源。" options={imageSources.map(option => ({ key: option.key, label: option.label }))} value={value.detailImageSource} onChange={detailImageSource => setValue({ ...value, detailImageSource })}/>
        <VisualChoiceRow label="默认视图" description="影片墙默认显示方式。" options={[{ key: 'grid', label: '卡片' }, { key: 'list', label: '列表' }]} value={value.defaultViewMode} onChange={defaultViewMode => setValue({ ...value, defaultViewMode })}/>
        <VisualChoiceRow label="封面裁切" description="控制封面图片的裁切位置。" options={[{ key: 'AutoFace', label: '智能' }, { key: 'Left', label: '居左' }, { key: 'Center', label: '居中' }, { key: 'Right', label: '居右' }]} value={value.coverCropMode} onChange={coverCropMode => setValue({ ...value, coverCropMode })}/>
      </Stack>
      <Typography variant="body2" color="text.secondary">默认值：展示墙海报、详情页背景图、卡片视图。</Typography>
    </Stack>
  </SurfaceSection>
}

function SegmentedControl<T extends string>({ label, value, options, onChange, disabled = false }: { label: string; value: T; options: { value: T; label: ReactNode }[]; onChange: (value: T) => void; disabled?: boolean }) {
  const selectedIndex = Math.max(0, options.findIndex(option => option.value === value))
  return <Box sx={{ minWidth: 0 }}>
    {label && <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: .35 }}>{label}</Typography>}
    <Box sx={{ position: 'relative', display: 'grid', gridTemplateColumns: `repeat(${options.length}, minmax(0, 1fr))`, gap: .4, p: .35, minHeight: 36, borderRadius: 999, bgcolor: theme => disabled ? theme.palette.action.disabledBackground : theme.palette.mode === 'dark' ? 'rgba(255,255,255,.08)' : 'rgba(0,0,0,.06)', opacity: disabled ? .6 : 1 }}>
      <Box aria-hidden sx={{ position: 'absolute', zIndex: 0, top: 3, bottom: 3, left: 3, width: `calc((100% - 6px - ${(options.length - 1) * 4}px) / ${options.length})`, borderRadius: 999, bgcolor: 'primary.main', transform: `translateX(calc(${selectedIndex} * (100% + 4px)))`, transition: 'transform 180ms ease, background-color 180ms ease' }}/>
      {options.map(option => <ButtonBase key={option.value} disabled={disabled} onClick={() => onChange(option.value)} sx={{ position: 'relative', zIndex: 1, minWidth: 0, minHeight: 30, px: .75, borderRadius: 999, color: value === option.value ? 'primary.contrastText' : 'text.secondary', fontWeight: value === option.value ? 800 : 500, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{option.label}</ButtonBase>)}
    </Box>
  </Box>
}

function VisualChoiceRow<T extends string>({ label, description, options, value, onChange }: { label: string; description: string; options: { key: T; label: string }[]; value: T; onChange: (value: T) => void }) {
  return <SettingRow label={label} description={description} control={<Box sx={{ width: { xs: '100%', sm: 220 }, flexShrink: 0 }}><SegmentedControl label="" value={value} options={options.map(option => ({ value: option.key, label: option.label }))} onChange={onChange}/></Box>}/>
}
function ScanSection({ scan, setScan }: { scan: ScanSettings; setScan: (value: ScanSettings) => void }) {
  const updateMinimumSize = (value: string) => {
    const parsed = Number(value)
    setScan({ ...scan, minFileSizeMb: Number.isFinite(parsed) ? parsed : 0 })
  }
  return <SurfaceSection title="扫描设置" description="控制媒体库扫描时如何识别影片文件。设置保存后，下次扫描开始生效。">
    <Stack spacing={1.5}>
      <TextField
        type="number"
        size="small"
        label="最小影片文件大小"
        value={scan.minFileSizeMb}
        onChange={event => updateMinimumSize(event.target.value)}
        slotProps={{ htmlInput: { min: 0, max: 1048576, step: 1 } }}
        helperText="单位 MB。扫描时会忽略小于此大小的视频文件；0 表示不按大小跳过。"
      />
      <Alert severity="info">番号识别为扫描固定行为，不再提供旧版开关。</Alert>
    </Stack>
  </SurfaceSection>
}
function SearchSection({ search, setSearch }: { search: SearchSettings; setSearch: (value: SearchSettings) => void }) {
  const selectSx = {
    width: { xs: '100%', sm: 220 },
    flexShrink: 0,
    '& .MuiOutlinedInput-root': {
      height: 36,
      borderRadius: 999,
    },
    '& .MuiSelect-select': {
      textAlign: 'center',
      paddingTop: '8px',
      paddingBottom: '8px',
      paddingLeft: '32px',
      paddingRight: '36px',
    },
    '& .MuiSelect-icon': { display: 'block' },
  }
  return <Stack spacing={2}>
    <SurfaceSection title="搜索与筛选" description="只保留影响影片墙初始体验的正式设置。">
      <Stack spacing={1.5}>
        <SettingRow label="默认排序" description="打开影片墙时使用的排序方式。" control={<TextField select size="small" value={search.defaultSort} onChange={event => setSearch({ ...search, defaultSort: event.target.value })} sx={selectSx}>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="newest">最近加入</MenuItem>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="oldest">最早加入</MenuItem>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="release">发行日期</MenuItem>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="rating">评分优先</MenuItem>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="code">番号</MenuItem>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="title">标题</MenuItem>
        </TextField>}/>
        <SettingRow label="默认筛选" description="打开影片墙时使用的筛选条件。" control={<TextField select size="small" value={search.defaultFilter} onChange={() => setSearch({ ...search, defaultFilter: 'all' })} sx={selectSx}>
          <MenuItem sx={{ justifyContent: 'center', textAlign: 'center', width: '100%' }} value="all">全部</MenuItem>
        </TextField>}/>
      </Stack>
    </SurfaceSection>
  </Stack>
}
function ShortcutSection({ system, setSystem }: { system: SystemSettings; setSystem: (value: SystemSettings) => void }) {
  const keys = [
    ['←', '影片墙上一页', '输入框、弹窗、菜单打开时不触发'],
    ['→', '影片墙下一页', '输入框、弹窗、菜单打开时不触发'],
    ['Space', '播放器播放 / 暂停', '播放器打开时切换播放状态'],
    ['← / →', '播放器快退 / 快进', '按播放器设置中的快退和快进时长调整'],
    ['↑ / ↓', '播放器音量调整', '播放器打开时每次调整 5% 音量'],
    ['M', '播放器静音切换', '播放器打开时切换静音'],
    ['F', '播放器全屏切换', '播放器打开时进入或退出全屏'],
    ['Ctrl+G', '聚焦页码输入', '仅影片墙分页出现时可用'],
    ['Enter', '确认搜索或页码输入', '仅当前输入控件内生效'],
    ['Esc', '关闭播放器或弹层', '播放器打开时关闭播放器；其他场景交给当前弹层或输入框'],
    ['Ctrl+F', '聚焦搜索', '作为可管理快捷键列入；当前页面级搜索框不会抢输入焦点'],
    ['Delete', '危险删除', '默认不启用，只能通过 Safe Delete 确认流程'],
  ]
  return <SurfaceSection title="快捷键" description="全局快捷键默认开启；输入框、弹窗和菜单打开时不会误触发。">
    <Stack spacing={1.5}>
       <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2,minmax(0,1fr))' }, gap: 1 }}>
         {keys.map(([key, label, detail]) => <Card key={key} variant="outlined"><CardContent sx={{ py: 1, '&:last-child': { pb: 1 } }}><Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ justifyContent: 'space-between', alignItems: { sm: 'center' } }}><Box><Typography sx={{ fontWeight: 850 }}>{label}</Typography><Typography variant="caption" color="text.secondary">{detail}</Typography></Box><Box sx={{ width: { xs: 'auto', sm: 96 }, flexShrink: 0, display: 'flex', justifyContent: { xs: 'flex-start', sm: 'center' }, '& .MuiChip-root': { width: 64, justifyContent: 'center' } }}><StatusBadge label={key} tone="info"/></Box></Stack></CardContent></Card>)}
       </Box>
    </Stack>
  </SurfaceSection>
}
function AppearanceSection({ mode, setMode }: { mode: 'light' | 'dark'; setMode: (value: 'light' | 'dark') => void }) {
  return <SurfaceSection title="外观" description="主题预览立即生效，点击保存设置后持久化."><SettingRow label="主题" description="选择浅色或深色界面。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={mode} options={[{ value: 'light', label: <><LightModeRoundedIcon sx={{ fontSize: 16, verticalAlign: 'middle', mr: .5 }}/>浅色</> }, { value: 'dark', label: <><DarkModeRoundedIcon sx={{ fontSize: 16, verticalAlign: 'middle', mr: .5 }}/>深色</> }]} onChange={setMode}/></Box>}/></SurfaceSection>
}
function DataSection({ overview, ratingRetention, setRatingRetention, dataBackup, setDataBackup, backupPath, setBackupPath, validation, setValidation, setNotice, onBackup, onRestore }: {
  overview: DataSafetyOverview
  ratingRetention: RatingRetentionSettings
  setRatingRetention: (v: RatingRetentionSettings) => void
  dataBackup: DataBackupSettings
  setDataBackup: (v: DataBackupSettings) => void
  backupPath: string
  setBackupPath: (v: string) => void
  validation?: BackupValidation
  setValidation: (v?: BackupValidation) => void
  setNotice: (v: string) => void
  onBackup: () => void
  onRestore: () => void
}) {
  const [pickerOpen, setPickerOpen] = useState(false)
  const [visibleBackupDirectory, setVisibleBackupDirectory] = useState('')
  const [backupSchedule, setBackupSchedule] = useState<Awaited<ReturnType<typeof bridge.automationPlans>>[number]['schedules'][number]>()
  const [backupPlanEnabled, setBackupPlanEnabled] = useState(false)
  const [backupScheduleOpen, setBackupScheduleOpen] = useState(false)
  const [backupRunAt, setBackupRunAt] = useState('10:00')
  const [backupScheduleBusy, setBackupScheduleBusy] = useState(false)
  useEffect(() => { void bridge.automationPlans().then(plans => { const plan = plans.find(item => item.planKey === 'database_backup'); const schedule = plan?.schedules[0]; setBackupPlanEnabled(Boolean(plan?.isEnabled)); if (schedule) { setBackupSchedule(schedule); setBackupRunAt(schedule.runAt || '10:00') } }).catch(() => undefined) }, [])
  const toggleScheduledBackup = async (enabled: boolean) => {
    if (!backupSchedule) return
    setBackupScheduleBusy(true)
    try { await bridge.automationPlanEnabled(backupSchedule.planId, enabled); if (enabled && !backupSchedule.isEnabled) await bridge.automationSchedule(backupSchedule.id, { isEnabled: true, scheduleKind: 'daily', intervalMinutes: null, runAt: backupRunAt, daysOfWeekMask: 127 }); setBackupPlanEnabled(enabled); setBackupSchedule({ ...backupSchedule, isEnabled: enabled || backupSchedule.isEnabled, runAt: backupRunAt }); setNotice('定时备份设置已保存') }
    catch (reason) { setNotice(`定时备份保存失败：${(reason as Error).message}`) }
    finally { setBackupScheduleBusy(false) }
  }
  const saveScheduledBackup = async () => {
    if (!backupSchedule || !/^([01]\d|2[0-3]):[0-5]\d$/.test(backupRunAt)) return setNotice('请输入有效的备份时间，格式为 HH:mm。')
    setBackupScheduleBusy(true)
    try { await bridge.automationSchedule(backupSchedule.id, { isEnabled: backupSchedule.isEnabled, scheduleKind: 'daily', intervalMinutes: null, runAt: backupRunAt, daysOfWeekMask: 127 }); setBackupSchedule({ ...backupSchedule, scheduleKind: 'daily', runAt: backupRunAt }); setBackupScheduleOpen(false); setNotice('定时备份时间已保存') }
    catch (reason) { setNotice(`定时备份保存失败：${(reason as Error).message}`) }
    finally { setBackupScheduleBusy(false) }
  }
  const uploadBackup = async (file?: File) => {
    if (!file) return
    try {
      const result = await bridge.uploadBackup(file)
      setBackupPath(result.backupPath)
      setValidation(result)
      setNotice(result.valid ? '备份文件已上传并校验通过。' : result.errors.join('；'))
    } catch (reason) {
      setNotice((reason as Error).message)
    }
  }
  const chooseBackup = async () => {
    try {
      const selected = await selectFile('backup', '.zip,application/zip', overview.backupDirectory)
      if (!selected) return
      if (selected.file) {
        await uploadBackup(selected.file)
      } else if (selected.path) {
        setBackupPath(selected.path)
        const result = await bridge.validateBackup(selected.path)
        setValidation(result)
      }
    } catch (reason) {
      setNotice((reason as Error).message)
    }
  }
  const chooseBackupDirectory = async () => {
    try {
      if (clientCapabilities().isWeb) { setPickerOpen(true); return }
      const selected = await selectFolder({ purpose: 'local-directory', title: '选择备份目录' })
      if (selected) setDataBackup({ ...dataBackup, backupDirectory: selected.path })
    } catch (reason) {
      setNotice((reason as Error).message)
    }
  }
  const backupDirectory = dataBackup.backupDirectory || overview.backupDirectory
  useEffect(() => {
    if (!backupDirectory) { setVisibleBackupDirectory(''); return }
    if (!clientCapabilities().isWeb) { setVisibleBackupDirectory(backupDirectory); return }
    if (backupDirectory.startsWith('/media-roots/')) {
      let active = true
      void describeFolder(backupDirectory).then(value => { if (active) setVisibleBackupDirectory(value) }).catch(() => { if (active) setVisibleBackupDirectory('') })
      return () => { active = false }
    }
    if (backupDirectory.startsWith('/backup-storage')) {
      setVisibleBackupDirectory('应用备份目录' + backupDirectory.slice('/backup-storage'.length))
      return
    }
    setVisibleBackupDirectory(backupDirectory.replace(/\/media-roots\/[^/]+/i, '当前已授权媒体目录'))
  }, [backupDirectory])
  return <Stack spacing={2}>
    <AuthorizedDirectoryPicker open={pickerOpen} title="选择备份文件夹" onClose={() => setPickerOpen(false)} onSelect={path => setDataBackup({ ...dataBackup, backupDirectory: path })}/>
    <SurfaceSection title="自动备份" description="退出时备份和定时备份共用同一套安全备份能力，彼此独立保存。">
      <Stack spacing={1.5}>
        <SettingRow label="退出时自动备份" description="软件退出时按保留周期创建数据库与配置备份。" control={<SettingSwitch checked={dataBackup.enabled} onChange={event => setDataBackup({ ...dataBackup, enabled: event.target.checked })}/>}/>
        {backupSchedule && <SettingRow label="定时自动备份" description="每天按设定时间执行，自动备份最多保留最近 14 份有效备份。" control={<Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}><SettingSwitch checked={backupPlanEnabled && backupSchedule.isEnabled} disabled={backupScheduleBusy} onChange={(_, value) => void toggleScheduledBackup(value)}/><Button size="small" onClick={() => { setBackupRunAt(backupSchedule.runAt || '10:00'); setBackupScheduleOpen(true) }}>配置</Button></Stack>}/>}
        <SettingRow label="备份频率" description="自动备份数据库和配置的间隔。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={String(dataBackup.frequencyDays)} options={[{ value: '1', label: '每天' }, { value: '3', label: '每 3 天' }, { value: '7', label: '每 7 天' }]} onChange={next => setDataBackup({ ...dataBackup, frequencyDays: Number(next) as DataBackupSettings['frequencyDays'] })}/></Box>}/>
        <SettingRow label="保留数量" description="自动备份最多保留的份数。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={String(dataBackup.retentionCount)} options={[5, 10, 20].map(item => ({ value: String(item), label: String(item) }))} onChange={next => setDataBackup({ ...dataBackup, retentionCount: Number(next) as DataBackupSettings['retentionCount'] })}/></Box>}/>
        <SettingRow label="备份目录" description={clientCapabilities().isDesktop ? '新创建的备份保存到此目录；已有备份保持原位置不移动。' : '选择后保存，fnOS 会由应用中心更新 `/backup-storage` 挂载；已有备份不会自动搬迁。'} control={<Stack direction="row" spacing={1} sx={{ width: { xs: '100%', sm: 420 } }}><TextField size="small" fullWidth label="备份目录" value={visibleBackupDirectory || (backupDirectory ? '正在读取目录名称…' : '未返回')} slotProps={{ input: { readOnly: true } }}/><Button variant="outlined" onClick={chooseBackupDirectory}>选择</Button><Button variant="text" onClick={() => setDataBackup({ ...dataBackup, backupDirectory: '' })}>默认</Button></Stack>}/>
        <Typography variant="body2" color="text.secondary">已有备份文件：{overview.backupCount ?? 0} 个　最近备份：{overview.lastBackupAt ? new Date(overview.lastBackupAt).toLocaleString() : '暂无'}</Typography>
      </Stack>
    </SurfaceSection>
    <Dialog open={backupScheduleOpen} onClose={() => setBackupScheduleOpen(false)} fullWidth maxWidth="sm"><DialogTitle>配置定时自动备份</DialogTitle><DialogContent dividers><Stack spacing={1.5} sx={{ pt: .5 }}><Alert severity="info">每天创建并校验数据库与配置备份，不包含原始影片和原始图片。不会立即执行，保存后只更新后续调度；自动备份保留最近 14 份有效备份。</Alert><TextField label="执行时间" type="time" value={backupRunAt} onChange={event => setBackupRunAt(event.target.value)} fullWidth/></Stack></DialogContent><DialogActions><Button onClick={() => setBackupScheduleOpen(false)}>取消</Button><Button variant="contained" onClick={() => void saveScheduledBackup()} disabled={backupScheduleBusy}>保存</Button></DialogActions></Dialog>
    <SurfaceSection title="备份与恢复" description="立即备份会保存数据库和配置；恢复备份会先生成恢复计划，避免运行中替换数据库。">
      <Stack spacing={1} sx={{ alignItems: 'flex-end' }}>
        <Button variant="contained" startIcon={<BackupRoundedIcon/>} onClick={onBackup}>立即备份</Button>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
          <Button variant="outlined" onClick={chooseBackup}>选择备份文件</Button>
          <Button color="error" variant="outlined" startIcon={<RestoreRoundedIcon/>} disabled={!validation?.valid} onClick={onRestore}>恢复备份</Button>
        </Stack>
      </Stack>
      {backupPath && <Typography variant="body2" color="text.secondary" sx={{ mt: 1, overflowWrap: 'anywhere' }}>已选择：{backupPath.split(/[\\/]/).filter(Boolean).at(-1)}</Typography>}
      {validation && <Alert severity={validation.valid ? 'success' : 'error'} sx={{ mt: 1 }}>{validation.valid ? '备份校验通过' : validation.errors.join('；')}</Alert>}
    </SurfaceSection>
    <SurfaceSection title="个人数据保护" description="评分和收藏属于用户个人数据，不会被重新同步覆盖。">
      <SettingRow label="自动保留并恢复已删除影片评分" description="影片重新导入后自动恢复个人评分。" control={<SettingSwitch checked={ratingRetention.enabled} onChange={event => setRatingRetention({ enabled: event.target.checked })}/>}/>
    </SurfaceSection>
  </Stack>
}
function PerformanceDiagnosticsSection() {
  const [status, setStatus] = useState<PerformanceDiagnosticsStatus>()
  const [enabled, setEnabled] = useState(performanceDiagnosticsEnabled())
  const [hideMediaFileNames, setHideMediaFileNames] = useState(true)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const refresh = useCallback(() => bridge.performanceDiagnosticsStatus().then(setStatus).catch(reason => setMessage((reason as Error).message)), [])
  useEffect(() => { void refresh(); const timer = window.setInterval(refresh, 5000); return () => window.clearInterval(timer) }, [refresh])

  const toggle = async (next: boolean) => {
    setBusy(true); setMessage('')
    try {
      if (next) {
        savePerformanceDiagnosticsPreference(true)
        setEnabled(true)
        startBrowserPerformanceObservers()
        setStatus(await bridge.startPerformanceDiagnostics({ clientKind: clientPlatform(), clientVersion: buildInfo.version, browser: navigator.userAgent }))
        setMessage('性能诊断 Session 已开始。')
      } else {
        await flushPerformanceEvents()
        setStatus(await bridge.stopPerformanceDiagnostics())
        savePerformanceDiagnosticsPreference(false)
        setEnabled(false)
        setMessage('性能诊断已关闭，摘要已经生成。')
      }
    } catch (reason) {
      if (next) savePerformanceDiagnosticsPreference(false)
      setEnabled(!next)
      setMessage((reason as Error).message)
    } finally { setBusy(false) }
  }

  const run = async (work: () => Promise<unknown>, success: string) => {
    setBusy(true); setMessage('')
    try { await work(); setMessage(success); await refresh() } catch (reason) { setMessage((reason as Error).message) } finally { setBusy(false) }
  }

  return <Stack spacing={2}>
    <SurfaceSection title="性能诊断" description="按 Session 记录前端、API、数据库、文件与图片耗时；默认关闭，设置仅保存在本机。">
      <Stack spacing={1.5}>
        <SettingRow label={enabled ? '性能诊断模式已开启' : '性能诊断模式已关闭'} description="按 Session 记录前端、API、数据库、文件与图片耗时。" control={<SettingSwitch checked={enabled} disabled={busy} onChange={event => void toggle(event.target.checked)}/>}/>
        {message && <Alert severity={message.includes('失败') || message.includes('错误') ? 'warning' : 'info'}>{message}</Alert>}
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2,minmax(0,1fr))' }, gap: 1 }}>
          <DiagnosticValue label="当前 Session ID" value={status?.sessionId || '无'}/>
          <DiagnosticValue label="开始时间" value={status?.startedAt ? new Date(status.startedAt).toLocaleString() : '未开始'}/>
          <DiagnosticValue label="当前日志大小" value={size(status?.logBytes)}/>
          <DiagnosticValue label="操作 / 慢操作 / 错误" value={`${status?.operationCount ?? 0} / ${status?.slowOperationCount ?? 0} / ${status?.errorCount ?? 0}`}/>
        </Box>
        <Typography variant="caption" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>最近诊断文件：{status?.recentDiagnosticFile || '无'}</Typography>
        <SettingRow label="导出时隐藏媒体文件名" description="诊断包中不包含原始媒体文件名。" control={<SettingSwitch checked={hideMediaFileNames} onChange={event => setHideMediaFileNames(event.target.checked)}/>}/>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          <Button variant="outlined" startIcon={<FolderRoundedIcon/>} disabled={busy} onClick={() => void run(() => bridge.openPerformanceDiagnosticsDirectory(), '已打开日志目录')}>打开日志目录</Button>
          <Button variant="outlined" disabled={busy || !status?.enabled} onClick={() => void run(() => bridge.generatePerformanceSummary(), '诊断摘要已生成')}>生成诊断摘要</Button>
          <Button variant="contained" startIcon={<CloudDownloadRoundedIcon/>} disabled={busy || !status?.sessionId} onClick={() => void run(() => bridge.exportPerformanceDiagnostics(hideMediaFileNames), '诊断包已导出')}>导出诊断包</Button>
          <Button color="error" variant="outlined" disabled={busy} onClick={() => {
            if (window.confirm('只会清理旧的性能诊断 Session，不会删除数据库、普通日志或媒体文件。确定继续吗？'))
              void run(() => bridge.cleanupPerformanceDiagnostics(), '旧性能诊断日志已清理')
          }}>清理旧诊断日志</Button>
        </Stack>
        <Typography variant="caption" color="text.secondary">单文件 10 MB 滚动，总容量 100 MB，最多保留最近 3 个 Session。诊断包不包含数据库、Token、Cookie、密码、私钥、原始影片或图片。</Typography>
      </Stack>
    </SurfaceSection>
  </Stack>
}

function DiagnosticValue({ label, value }: { label: string; value: string }) {
  return <Paper variant="outlined" sx={{ p: 1.25, borderRadius: 1.5 }}><Typography variant="caption" color="text.secondary">{label}</Typography><Typography sx={{ fontWeight: 800, overflowWrap: 'anywhere' }}>{value}</Typography></Paper>
}

function LogsSection({ system, setSystem, diagnostics, logPreview, includeAll, setIncludeAll, runDiagnostics, previewLogs }: {
  system: SystemSettings
  setSystem: (value: SystemSettings) => void
  diagnostics?: SystemDiagnostic
  logPreview?: LogCleanupPreview
  includeAll: boolean
  setIncludeAll: (value: boolean) => void
  runDiagnostics: () => void
  previewLogs: () => void
}) {
  return <Stack spacing={2}>
    <SurfaceSection title="日志清理" description="只清理应用日志目录中的历史日志，不删除数据库、配置、任务记录或当前正在写入的日志。">
      <Stack spacing={1.5}>
        <SettingRow label="日志保留时间" description="自动清理历史日志的保留期限。" control={<TextField select size="small" fullWidth label="日志保留时间" value={system.logRetentionDays} onChange={event => setSystem({ ...system, logRetentionDays: Number(event.target.value) as SystemSettings['logRetentionDays'] })}>
          <MenuItem value={0}>永久保留</MenuItem>
          {[7, 14, 30, 90].map(days => <MenuItem key={days} value={days}>{days} 天</MenuItem>)}
        </TextField>}/>
        <SettingRow label="手动清理全部历史日志" description="清理所有可安全删除的历史日志。" control={<SettingSwitch checked={includeAll} onChange={event => setIncludeAll(event.target.checked)}/>}/>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          <Button variant="contained" onClick={previewLogs}>预览日志清理</Button>
          <Button startIcon={<RefreshRoundedIcon/>} variant="outlined" onClick={runDiagnostics}>执行基础诊断</Button>
        </Stack>
        {logPreview && <Alert severity={logPreview.deletableCount ? 'warning' : 'info'}>
          日志目录：{logPreview.logDirectory}。共 {logPreview.fileCount} 个日志，{size(logPreview.totalBytes)}；可删除 {logPreview.deletableCount} 个，预计释放 {size(logPreview.deletableBytes)}。活动日志保留：{logPreview.activeLogs.join('、') || '无'}。
        </Alert>}
      </Stack>
    </SurfaceSection>
    <SurfaceSection title="诊断" description="诊断包不包含影片、原始图片、Cookie、Token 或完整个人路径列表。">
      <Stack spacing={1}>{diagnostics?.checks.map(check => <DiagnosticRow key={check.key} check={check}/>)}</Stack>
    </SurfaceSection>
  </Stack>
}
function DiagnosticRow({ check }: { check: DiagnosticCheck }) {
  return <Card variant="outlined"><CardContent sx={{ py: 1, '&:last-child': { pb: 1 } }}><Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}><StatusBadge tone={check.status === 'success' ? 'success' : check.status === 'error' ? 'error' : 'warning'} label={check.label}/><Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>{check.detail}</Typography></Stack></CardContent></Card>
}
function GeneratedCoverSettingsSection({ value, setValue }: { value?: GeneratedCoverSettings; setValue: Dispatch<SetStateAction<GeneratedCoverSettings | undefined>> }) {
  if (!value) return null
  return <Box sx={{ mt: 1, pt: 1.5, borderTop: 1, borderColor: 'divider' }}>
    <Typography variant="h6" sx={{ fontWeight: 850 }}>AI / 封面生成</Typography>
    <Typography variant="body2" color="text.secondary" sx={{ mt: .5 }}>同步完成后如果没有正式海报，只从已有截图中选择一张作为展示图；没有截图就跳过，不会自动创建截图或封面生成任务。</Typography>
    <Stack spacing={.75} sx={{ mt: 1 }}>
      <SettingRow label="同步后复用已有截图" description="没有正式海报时，从当前影片已有截图中选择展示图。" control={<SettingSwitch checked={value.enabled} onChange={event => setValue({ ...value, enabled: event.target.checked })}/>}/>
    </Stack>
  </Box>
}

function providerReadinessLabel(value: ProviderDiagnosticResult['status']) {
  return ({ Available: '可用', Partial: '部分可用', Unavailable: '不可用', AuthenticationRequired: '需要认证', RateLimited: '已限速', PathMappingMissing: '缺少路径映射', ConfigurationError: '配置错误' } as const)[value] ?? value
}

function AboutSection({ overview, health, system, setSystem, updateResult, checkUpdates }: {
  overview: DataSafetyOverview
  health?: BridgeHealth
  system: SystemSettings
  setSystem: (value: SystemSettings) => void
  updateResult?: UpdateCheckResult
  checkUpdates: () => void
}) {
  return <Stack spacing={2}>
    <SurfaceSection title="关于" description="本地优先、可维护的现代媒体管理工具。"><Stack spacing={1}><BrandMark/><Typography>软件版本：{buildInfo.version}</Typography><Typography>构建时间：{buildInfo.buildTime}</Typography><HealthMeter label="数据库状态" value={overview.databaseBytes > 0 ? 100 : 0} detail={health?.writeEnabled ? '正常' : '只读'} tone={health?.writeEnabled ? 'success' : 'warning'}/></Stack></SurfaceSection>
    <SurfaceSection title="检查更新" description="当前仅检查 GitHub Release 并打开官方下载页面，不执行自动下载安装。网络失败不会影响应用启动。">
      <Stack spacing={1.5}>
        <FormControlLabel control={<SettingSwitch checked={system.autoCheckUpdates} onChange={event => setSystem({ ...system, autoCheckUpdates: event.target.checked })}/>} label="启动后自动检查更新"/>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          <Button variant="contained" onClick={checkUpdates}>检查更新</Button>
          <Button variant="outlined" onClick={() => window.open(updateResult?.releaseUrl || 'https://github.com/xiaoxuan19911030-commits/LocalMediaManager/releases', '_blank')}>打开发布页面</Button>
        </Stack>
        <Typography variant="body2" color="text.secondary">最近检查：{system.lastUpdateCheckAt ? new Date(system.lastUpdateCheckAt).toLocaleString() : '暂无'}</Typography>
        {updateResult && <Alert severity={updateResult.status === 'update-available' ? 'warning' : updateResult.status === 'network-error' ? 'info' : 'success'}>
          {updateResult.message}{updateResult.latestVersion ? ` 最新版本：${updateResult.latestVersion}` : ''}
        </Alert>}
        {updateResult?.releaseNotes && <TextField multiline minRows={4} label="更新说明" value={updateResult.releaseNotes} slotProps={{ input: { readOnly: true } }}/>}
      </Stack>
    </SurfaceSection>
  </Stack>
}
function confirmDescription(value?: string) {
  if (value === 'backup') return '将创建数据库和配置备份，默认不包含原始影片与原始图片。'
  if (value === 'cache') return '将清理应用生成的可重建图片缓存，不会删除源图。'
  if (value === 'restore') return '将创建恢复计划。数据库替换会在重启流程中完成。'
  if (value === 'thumbs') return '将创建全量 Thumbnail 重建任务。'
  return '将执行维护操作。'
}
function confirmWarnings(value?: string) {
  if (value === 'restore') return ['恢复前会先创建当前状态安全备份。', '应用可能需要重启。', '输入 CONFIRM 后才会创建计划。']
  if (value === 'cache') return ['只删除 .lmm-cache 中的生成缓存。', '不删除海报、背景图、预览图。']
  return []
}

function buildMediaStoragePreview(settings: MediaStorageSettings) {
  const movieFolder = renderMediaTemplate(settings.movieFolderTemplate)
  const fileName = renderMediaTemplate(settings.fileNameTemplate)
  const root = settings.rootPath || '<RootPath>'
  const join = (...parts: string[]) => parts.map(part => part.trim().replace(/^\\+|\\+$/g, '')).filter(Boolean).join('\\')
  return [
    { label: '卡图裁切', path: join(root, settings.wallCropsDirectory, movieFolder, `${fileName}.jpg`) },
    { label: '海报', path: join(root, settings.postersDirectory, movieFolder, `${fileName}.jpg`) },
    { label: '缩略图', path: join(root, settings.thumbnailsDirectory, movieFolder, `${fileName}.jpg`) },
    { label: '背景图', path: join(root, settings.fanartDirectory, movieFolder, `${fileName}.jpg`) },
    { label: '预览图', path: join(root, settings.previewsDirectory, movieFolder, `${fileName}.jpg`) },
    { label: '截图', path: join(root, settings.screenshotsDirectory, movieFolder, `${fileName}_001.jpg`) },
    { label: 'GIF', path: join(root, settings.gifDirectory, movieFolder, `${fileName}_001.gif`) },
    { label: 'NFO', path: join(root, settings.nfoDirectory, movieFolder, `${fileName}.nfo`) },
  ]
}

function renderMediaTemplate(template: string) {
  return (template || '')
    .replaceAll('{MovieCode}', 'ABC-123')
    .replaceAll('{MovieTitle}', 'Example Movie')
    .trim() || '<empty>'
}

function FfmpegSettingsDialog({ open, value, detection, onChange, onClose, onSave }: {
  open: boolean
  value?: FfmpegPluginSettings
  detection?: PersonDetectionStatus
  onChange: (value: FfmpegPluginSettings) => void
  onClose: () => void
  onSave: () => void
}) {
  const capabilities = clientCapabilities()
  const set = <K extends keyof FfmpegPluginSettings>(key: K, next: FfmpegPluginSettings[K]) => value && onChange({ ...value, [key]: next })
  const chooseExecutable = async () => {
    const selected = await selectFile('executable', '.exe')
    if (selected?.path) set('executablePath', selected.path)
  }
  return <Dialog open={open} onClose={onClose} fullWidth maxWidth="md">
    <DialogTitle>FFmpeg 插件设置</DialogTitle>
    <DialogContent dividers>
      {!value ? <Typography color="text.secondary">正在加载...</Typography> : <Stack spacing={2}>
        {capabilities.isWeb
          ? <Alert severity="info">FFmpeg 由 Server 容器自动检测和管理，Web 页面不暴露 Docker 内部路径。</Alert>
          : <Stack spacing={1}><TextField label="FFmpeg" value={value.executablePath.split(/[\\/]/).filter(Boolean).at(-1) || '自动检测'} slotProps={{ input: { readOnly: true } }} helperText="默认自动检测；只有需要覆盖时才指定 FFmpeg.exe。"/><Stack direction="row" spacing={1}><Button variant="outlined" onClick={() => void chooseExecutable()}>选择 FFmpeg.exe</Button><Button variant="text" onClick={() => set('executablePath', '')}>恢复自动检测</Button></Stack></Stack>}
        <Divider/><Typography variant="subtitle2">截图</Typography>
        <TextField type="number" label="截图任务并行数量" value={value.parallelCount} onChange={event => set('parallelCount', Number(event.target.value))} slotProps={{ htmlInput: { min: 1, max: 5, step: 1 } }} helperText="默认 1，范围 1–5；FFmpeg 自动管理单个任务的线程。"/>
        <FormControlLabel control={<SettingSwitch checked={value.autoScreenshotAfterLocalImport} onChange={event => set('autoScreenshotAfterLocalImport', event.target.checked)}/>} label="导入普通媒体后自动生成截图"/>
        <FormControlLabel control={<SettingSwitch checked={value.skipWhenScreenshotsExist} onChange={event => set('skipWhenScreenshotsExist', event.target.checked)}/>} label="已有截图时跳过"/>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2,minmax(0,1fr))' }, gap: 1.5 }}>
          <TextField type="number" label="候选截图数量" value={value.candidateCount} onChange={event => set('candidateCount', Number(event.target.value) || 10)} slotProps={{ htmlInput: { min: 10, max: 100, step: 1 } }} helperText="默认 30 张，支持 10-100。"/>
          <TextField type="number" label="保留最佳截图数量" value={value.retainedCount} onChange={event => set('retainedCount', Number(event.target.value) || 1)} slotProps={{ htmlInput: { min: 1, max: 30, step: 1 } }} helperText="默认 12 张，保存到详情页截图。"/>
        </Box>
        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: '1fr 140px 1fr 140px' }, gap: 1.5 }}>
          <TextField type="number" label="跳过开头" value={value.skipStartValue} onChange={event => set('skipStartValue', Number(event.target.value))}/>
          <TextField select label="单位" value={value.skipStartUnit} onChange={event => set('skipStartUnit', event.target.value as 'Percent' | 'Minutes')}><MenuItem value="Percent">百分比</MenuItem><MenuItem value="Minutes">分钟</MenuItem></TextField>
          <TextField type="number" label="跳过结尾" value={value.skipEndValue} onChange={event => set('skipEndValue', Number(event.target.value))}/>
          <TextField select label="单位" value={value.skipEndUnit} onChange={event => set('skipEndUnit', event.target.value as 'Percent' | 'Minutes')}><MenuItem value="Percent">百分比</MenuItem><MenuItem value="Minutes">分钟</MenuItem></TextField>
        </Box>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
          <FormControlLabel control={<SettingSwitch checked={value.filterBlackFrames} onChange={event => set('filterBlackFrames', event.target.checked)}/>} label="过滤黑屏"/>
          <FormControlLabel control={<SettingSwitch checked={value.filterDarkFrames} onChange={event => set('filterDarkFrames', event.target.checked)}/>} label="过滤过暗"/>
          <FormControlLabel control={<SettingSwitch checked={value.filterBlurredFrames} onChange={event => set('filterBlurredFrames', event.target.checked)}/>} label="过滤模糊"/>
          <FormControlLabel control={<SettingSwitch checked={value.filterDuplicateFrames} onChange={event => set('filterDuplicateFrames', event.target.checked)}/>} label="过滤重复截图"/>
          <FormControlLabel control={<SettingSwitch checked={value.filterNoPerson} onChange={event => set('filterNoPerson', event.target.checked)}/>} label="过滤无人场景"/>
        </Stack>
        <Alert severity={detection?.available ? 'success' : 'warning'}>{detection?.available ? '人物检测可用，检测完全在本机执行。' : detection?.unavailableReason || '人物检测不可用，将自动降级为基础画质过滤。'}</Alert>
      </Stack>}
    </DialogContent>
    <DialogActions><Button onClick={onClose}>取消</Button><Button variant="contained" disabled={!value} onClick={onSave}>保存插件设置</Button></DialogActions>
  </Dialog>
}

const renameTokens = [
  { token: '{VID}', label: '识别码' },
  { token: '{Label}', label: '标签' },
  { token: '{ActorNames}', label: '演员' },
  { token: '{Title}', label: '标题' },
  { token: '{VideoType}', label: '视频类型' },
  { token: '{Year}', label: '年份' },
  { token: '{Runtime}', label: '时长' },
  { token: '{Country}', label: '国家' },
  { token: '{Director}', label: '导演' },
  { token: '{Series}', label: '系列' },
  { token: '{Category}', label: '类别' },
  { token: '{Publisher}', label: '发行商' },
  { token: '{Rating}', label: '评分' },
  { token: '{ReleaseDate}', label: '发行日期' },
]
const renameSeparatorChoices = [
  { value: '+', label: '加号' },
  { value: ' - ', label: '减号' },
  { value: ' ', label: '空格' },
] as const
function renameTemplateDisplay(template: string, separator: string) {
  return renameTokens.reduce((text, item) => text.replaceAll(item.token, item.label), renameTemplateWithImplicitSeparators(template, separator))
}

function renameTemplateWithImplicitSeparators(template: string, separator: string) {
  return template.replace(/(\{[^}]+\})(?=\{[^}]+\})/g, `$1${separator}`)
}

function renameTemplateValue(display: string) {
  return renameTokens.reduce((text, item) => text.replaceAll(item.label, item.token), display)
}

function RenameSettingsSection({ value, setValue }: { value: RenameSettings; setValue: (value: RenameSettings) => void }) {
  const inputRef = useRef<HTMLInputElement>(null)
  const insert = (token: string) => {
    const template = value.template + token
    setValue({ ...value, template })
    requestAnimationFrame(() => { inputRef.current?.focus(); const end = renameTemplateDisplay(template, value.informationSeparator).length; inputRef.current?.setSelectionRange(end, end) })
  }
  const preview = renameTemplateWithImplicitSeparators(value.template, value.informationSeparator)
    .replaceAll('{VID}', 'SONE-454').replaceAll('{Label}', '收藏').replaceAll('{ActorNames}', `演员甲${value.informationSeparator}演员乙`)
    .replaceAll('{Title}', '示例标题').replaceAll('{VideoType}', 'MP4').replaceAll('{Year}', '2026')
    .replaceAll('{Runtime}', '120min').replaceAll('{Country}', '日本').replaceAll('{Director}', '导演甲')
    .replaceAll('{Series}', '系列甲').replaceAll('{Category}', '类别甲').replaceAll('{Publisher}', '发行商甲')
    .replaceAll('{Rating}', '8.5').replaceAll('{ReleaseDate}', '2026-07-23')
    .replace(/\s*\+\s*/g, value.informationSeparator).replace(/(?:\s+-\s+){2,}/g, value.informationSeparator).trim()
  return <Stack spacing={2}>
    <SurfaceSection title="基础" description="重命名继续使用 Dry Run、冲突预检和确认执行。">
      <Stack spacing={1}>
        <SettingRow label="去除标题两边空格" description="自动清理标题首尾空格。" control={<SettingSwitch checked={value.trimTitle} onChange={event => setValue({ ...value, trimTitle: event.target.checked })}/>}/>
        <SettingRow label="添加已收藏标签后自动重命名" description="收藏标签变化后按当前规则重命名。" control={<SettingSwitch checked={value.renameAfterFavorite} onChange={event => setValue({ ...value, renameAfterFavorite: event.target.checked })}/>}/>
      </Stack>
    </SurfaceSection>
    <SurfaceSection title="规则" description="Standard 的 VID 使用标准大写番号；Local 的 VID 为空并自动清理多余分隔符。">
      <Stack spacing={1.5}>
        <TextField label="重命名规则" value={renameTemplateDisplay(value.template, value.informationSeparator)} inputRef={inputRef} onChange={event => setValue({ ...value, template: renameTemplateValue(event.target.value) })}/>
        <SettingRow label="分隔符" description="统一用于字段之间以及标签、演员、类别列表内容之间。" control={<Box sx={{ width: { xs: '100%', sm: 220 } }}><SegmentedControl label="" value={renameSeparatorChoices.some(item => item.value === value.informationSeparator) ? value.informationSeparator : ' - '} options={renameSeparatorChoices.map(item => ({ value: item.value, label: item.label }))} onChange={separator => setValue({ ...value, informationSeparator: separator, listSeparator: separator })}/></Box>}/>
        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>{renameTokens.map(item => {
          const selected = value.template.includes(item.token)
          return <Button size="small" variant="outlined" color={selected ? 'primary' : 'inherit'} sx={selected ? { fontWeight: 800, borderWidth: 2 } : undefined} key={item.token} onClick={() => insert(item.token)}>{item.label}</Button>
        })}</Stack>
        <TextField label="改名预览" value={`${preview}.mp4`} slotProps={{ input: { readOnly: true } }}/>
      </Stack>
    </SurfaceSection>
  </Stack>
}
