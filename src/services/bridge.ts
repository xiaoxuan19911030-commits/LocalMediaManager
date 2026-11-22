import { invoke } from '@tauri-apps/api/core'
import { isDesktopClient, webServerOrigin } from '@/services/clientPlatform'
import { selectLocalSaveLocation, writeLocalDownload } from '@/services/desktopFileDialogs'
import { readSuccessfulJson } from '@/services/bridgeResponse'
import { configurePerformanceEventSink, performanceDiagnosticsEnabled, performanceOperationHeaders, recordPerformanceEvent, type PerformanceEvent } from '@/services/performanceDiagnostics'
import type { ActorDetail, ActorProfileCandidate, ActorProfileCompleteLaunchResult, ActorProfilePreview, ActorRepairPreview, AdvancedSearchFilters, AllEntitiesPageResult, BridgeHealth, CoverCrop, DashboardResponse, DiagnosticsResult, DuplicateDeleteGroupCommand, DuplicateDeletePreview, DuplicateResults, EntityPageResult, FilteredMovieSyncPreview, FilteredMovieSyncResult, GlobalSearchResult, ImageAsset, ImageCacheCleanupResult, ImageCachePreview, ImageCacheRebuildLaunchResult, ImageCenterStatus, ImageCropCommand, ImageDeletePreview, ImageDisplaySelectionResult, ImageMutationResult, ImageTaskLaunchResult, ImpactPreview, LibraryDeletePreview, LibraryInput, LibraryMissingCleanupPreview, LibraryMissingCleanupResult, LibraryMutationResult, LibrarySummary, MaintenanceReport, MediaItem, MediaLibrary, MediaPageResult, MetadataCompletionExportResult, MetadataCompletionLaunchResult, MetadataCompletionPreview, MetadataCompletionScanCommand, MetadataOverview, MetadataRepairExportResult, MetadataRepairLaunchResult, MetadataRepairPreview, MetadataRepairScanCommand, MovieDeletePreview, MovieDetail, MovieNumberUpdateResult, MutationResult, NeighborResult, NfoMutationResult, NfoPreview, OrganizerLaunchResult, OrganizerPreview, PlatformOpenResult, PlaybackRecordCommand, PlaybackSource, RandomMovieResult, SafeDeleteLaunchResult, SafeDeletePreview, SafeDeletePreviewCommand, ScanLaunchResult, ServerInfo, SmartOrganizationCategoryKey, SmartOrganizationReport, TaskCleanupResult, TaskItem, TaskLogItem, TaskMutationResult } from '@/types/media'
import type { SyncBatchLaunchResult, SyncBatchProgress } from '@/types/media'
import type { JavBusSettings } from '@/types/settings'
import type { MediaStorageAvailability, MetadataHealthAnalysisState, MetadataHealthSummary } from '@/types/media'
import type { AmaneSettings, AmaneToolStatus, AutomationCleanupItem, AutomationPlan, AutomationPlanRun, AutomationScheduleUpdate, BackupCreateCommand, BackupResult, BackupValidation, CustomAutomationPlan, CustomAutomationPlanRequest, DataSafetyOverview, DiagnosticScanStatus, FfmpegPluginSettings, FfmpegToolStatus, FnosMediaPathSelection, GeneratedCoverSettings, HealthCheckSnapshot, LogCleanupPreview, LogCleanupResult, MetaTubeSettings, MediaDirectoryListing, PerformanceDiagnosticsStart, PerformanceDiagnosticsStatus, PersonDetectionStatus, ProviderConnectionResult, ProviderDiagnosticResult, RenameSettings, RestorePlan, RuntimeStorageInfo, SettingsExport, SettingsImportPreview, SettingsSnapshot, SystemDiagnostic, UnifiedSettings, UnifiedSettingsSaveResult, UpdateCheckResult } from '@/types/settings'
import type { ProviderDashboardItem, ProviderPlaygroundResult } from '@/types/providerEngine'

export const DEFAULT_SERVER_ORIGIN = 'http://127.0.0.1:47831'
let configuredServerOrigin: string | undefined
export interface ClientRuntimeSettings { serverMode: 'Local' | 'Remote'; serverUrl: string }
export interface ClientPlaybackSettings { playerPath: string; useSystemDefault: boolean }
let clientRuntime: ClientRuntimeSettings | undefined

export async function initializeClientRuntime() {
  if (!isDesktopClient()) {
    configuredServerOrigin = webServerOrigin()
    const localPreview = import.meta.env.DEV
      && typeof window !== 'undefined'
      && window.location.hostname === '127.0.0.1'
      && window.location.port === '1423'
    clientRuntime = { serverMode: localPreview ? 'Local' : 'Remote', serverUrl: configuredServerOrigin }
    return clientRuntime
  }
  try {
    const value = await invoke<ClientRuntimeSettings>('get_client_runtime')
    clientRuntime = value
    configuredServerOrigin = value.serverMode === 'Remote' ? value.serverUrl.trim().replace(/\/$/, '') : DEFAULT_SERVER_ORIGIN
  } catch {
    configuredServerOrigin = import.meta.env.VITE_LMM_SERVER_ORIGIN?.trim().replace(/\/$/, '') || DEFAULT_SERVER_ORIGIN
    clientRuntime = { serverMode: 'Local', serverUrl: DEFAULT_SERVER_ORIGIN }
  }
  return clientRuntime
}

export function configureServerOrigin(origin?: string) {
  const value = origin?.trim().replace(/\/$/, '')
  configuredServerOrigin = value || DEFAULT_SERVER_ORIGIN
}

function normalizeRuntimeUrl(value: string) {
  const normalized = value.trim().replace(/\/$/, '')
  if (!/^https?:\/\/[^\s]+$/i.test(normalized)) throw new Error('请输入有效的 http/https Server 地址。')
  const parsed = new URL(normalized)
  if (!parsed.hostname) throw new Error('Server 地址必须包含主机名。')
  return normalized
}

export async function saveClientRuntime(settings: ClientRuntimeSettings) {
  const next: ClientRuntimeSettings = settings.serverMode === 'Local'
    ? { serverMode: 'Local', serverUrl: DEFAULT_SERVER_ORIGIN }
    : { serverMode: 'Remote', serverUrl: normalizeRuntimeUrl(settings.serverUrl) }
  const saved = isDesktopClient() ? await invoke<ClientRuntimeSettings>('save_client_runtime', { settings: next }) : next
  clientRuntime = saved
  configuredServerOrigin = saved.serverMode === 'Remote' ? saved.serverUrl : DEFAULT_SERVER_ORIGIN
  tokenPromise = undefined
  invalidateBridgeCache()
  if (typeof window !== 'undefined' && typeof window.dispatchEvent === 'function') {
    window.dispatchEvent(new CustomEvent('lmm:runtime-changed', { detail: saved }))
  }
  return saved
}

export function serverOrigin() {
  if (!isDesktopClient()) return webServerOrigin()
  if (configuredServerOrigin) return configuredServerOrigin
  configuredServerOrigin = DEFAULT_SERVER_ORIGIN
  return configuredServerOrigin
}

export function currentClientRuntime() { return clientRuntime }

/** Backwards-compatible alias for existing image URL callers. */
export const BRIDGE_ORIGIN = DEFAULT_SERVER_ORIGIN
export const LMM_DATA_CHANGED_EVENT = 'lmm:data-changed'

const bridgeRequestTimeoutMs = 15_000
const inFlightGets = new Map<string, Promise<unknown>>()
const responseCache = new Map<string, { value: unknown; expiresAt: number }>()
const MAX_RESPONSE_CACHE = 96

export function invalidateBridgeCache(prefix?: string) {
  if (!prefix) {
    responseCache.clear()
    return
  }
  for (const key of Array.from(responseCache.keys())) {
    if (key.startsWith(prefix) || key.includes(`|${prefix}`)) responseCache.delete(key)
  }
}

if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
  const clearAll = () => invalidateBridgeCache()
  window.addEventListener(LMM_DATA_CHANGED_EVENT, clearAll)
  window.addEventListener('lmm:deletion-changed', clearAll)
  window.addEventListener('lmm:user-state-updated', clearAll)
  window.addEventListener('lmm:cover-display-updated', clearAll)
  window.addEventListener('lmm:movie-wall-display-updated', clearAll)
}

function cachedGet<T>(key: string, ttlMs: number, loader: () => Promise<T>): Promise<T> {
  const cacheKey = `${serverOrigin()}|${key}`
  const hit = responseCache.get(cacheKey)
  if (hit && hit.expiresAt > Date.now()) {
    return Promise.resolve(hit.value as T)
  }
  if (hit) responseCache.delete(cacheKey)
  return sharedGet(cacheKey, async () => {
    const value = await loader()
    responseCache.delete(cacheKey)
    responseCache.set(cacheKey, { value, expiresAt: Date.now() + ttlMs })
    while (responseCache.size > MAX_RESPONSE_CACHE) {
      const oldest = responseCache.keys().next().value
      if (oldest === undefined) break
      responseCache.delete(oldest)
    }
    return value
  })
}

function sharedGet<T>(key: string, loader: () => Promise<T>): Promise<T> {
  const existing = inFlightGets.get(key)
  if (existing) return existing as Promise<T>
  const pending = loader().finally(() => {
    if (inFlightGets.get(key) === pending) inFlightGets.delete(key)
  })
  inFlightGets.set(key, pending)
  return pending
}

let tokenPromise: Promise<string> | undefined
const sessionToken = (refresh = false) => {
  if (refresh) tokenPromise = undefined
  if (clientRuntime?.serverMode === 'Remote') return Promise.resolve('')
  if (!isDesktopClient()) return Promise.resolve(import.meta.env.VITE_LMM_BRIDGE_TOKEN || '')
  return tokenPromise ??= invoke<string>('bridge_session_token')
    .then(token => token || import.meta.env.VITE_LMM_BRIDGE_TOKEN || '')
    .catch(() => import.meta.env.VITE_LMM_BRIDGE_TOKEN || '')
}

function parseBridgeError(body: string, status: number) {
  try {
    const parsed = JSON.parse(body) as { code?: string; message?: string }
    return {
      code: parsed.code,
      message: parsed.message || body || `Bridge request failed (${status})`,
    }
  } catch {
    return { message: body || `Bridge request failed (${status})` }
  }
}

async function request<T>(path: string, init?: RequestInit, retrySession = true, timeoutMs = bridgeRequestTimeoutMs, externalSignal?: AbortSignal, notifyGlobal = true, transientRetries = 2): Promise<T> {
  const startedAt = performanceDiagnosticsEnabled() ? performance.now() : 0
  const headers = new Headers(init?.headers)
  Object.entries(performanceOperationHeaders()).forEach(([key, value]) => headers.set(key, value))
  const method = (init?.method ?? 'GET').toUpperCase()
  if (path !== '/health') {
    if (clientRuntime?.serverMode !== 'Remote') {
      const token = await sessionToken()
      if (token) headers.set('X-LMM-Session', token)
    }
  }
  if (init?.body && !(init.body instanceof FormData)) headers.set('Content-Type', 'application/json')
  const controller = new AbortController()
  const abortFromCaller = () => controller.abort(externalSignal?.reason)
  if (externalSignal?.aborted) abortFromCaller()
  else externalSignal?.addEventListener('abort', abortFromCaller, { once: true })
  const timeout = window.setTimeout(() => controller.abort(), timeoutMs)
  try {
    const response = await fetch(`${serverOrigin()}${path}`, { ...init, headers, signal: controller.signal })
    if (!response.ok) {
    if (method === 'GET' && transientRetries > 0 && [429, 502, 503, 504].includes(response.status)) {
      const retryAfterSeconds = response.status === 429 ? Number(response.headers.get('retry-after')) : Number.NaN
      const retryDelayMs = Number.isFinite(retryAfterSeconds) && retryAfterSeconds > 0
        ? Math.min(10_000, Math.round(retryAfterSeconds * 1000))
        : (3 - transientRetries) * 500 + 500
      await waitForBridgeRetry(retryDelayMs, externalSignal)
      return request<T>(path, init, retrySession, timeoutMs, externalSignal, notifyGlobal, transientRetries - 1)
    }
    const body = await response.text()
    const error = parseBridgeError(body, response.status)
    if (response.status === 401 && retrySession && error.code === 'INVALID_SESSION') {
      console.warn('[bridge] Session token was rejected; refreshing once and retrying.', { path, method, status: response.status })
      await sessionToken(true)
      return request<T>(path, init, false, timeoutMs, externalSignal, notifyGlobal)
    }
    if (response.status === 401 && error.code === 'INVALID_SESSION') {
      throw new Error('本地服务会话已失效。请关闭残留的 Local Media Manager 进程后重新打开。')
    }
    throw new Error(error.message)
    }
    const result = await readSuccessfulJson<T>(response)
    if (startedAt && !path.startsWith('/api/performance-diagnostics/')) recordPerformanceEvent({
      category: 'Frontend', action: 'ApiRequest', stage: 'API_RESPONSE', durationMs: performance.now() - startedAt,
      result: 'Success', extra: { route: path.split('?')[0], method, statusCode: response.status, responseBytes: Number(response.headers.get('content-length') || 0) },
    })
    const isNonDataMutation = path.startsWith('/api/performance-diagnostics/')
      || path.startsWith('/api/delete/')
      || path.startsWith('/api/orphan-resources')
      || path.startsWith('/api/metadata/health/analysis')
      || path.startsWith('/api/developer/providers')
      || path.startsWith('/api/platform/')
      || path.startsWith('/api/settings/providers/')
      || path.startsWith('/api/settings/playback/preferences')
      || path.startsWith('/api/system/update/')
      || path.startsWith('/api/resources/')
      || path.endsWith('/preview')
      || path.endsWith('/preview-delete')
      || path.endsWith('/playback-position')
      || path.endsWith('/stream-ticket-state')
    if (notifyGlobal && method !== 'GET' && !isNonDataMutation) {
      if (path.endsWith('/playback-record')) {
        invalidateBridgeCache('/api/search/advanced')
        invalidateBridgeCache('/api/dashboard')
        invalidateBridgeCache('/api/collections/')
      } else {
        invalidateBridgeCache()
      }
      window.dispatchEvent(new CustomEvent(LMM_DATA_CHANGED_EVENT, { detail: { path, method } }))
    }
    return result
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') {
      if (externalSignal?.aborted) throw error
      throw new Error('服务连接超时，请稍后重试。')
    }
    throw error
  } finally {
    window.clearTimeout(timeout)
    externalSignal?.removeEventListener('abort', abortFromCaller)
  }
}

async function download(path: string, fileName: string): Promise<void> {
  const headers = new Headers()
  if (clientRuntime?.serverMode !== 'Remote') {
    const token = await sessionToken()
    if (token) headers.set('X-LMM-Session', token)
  }
  const response = await fetch(`${serverOrigin()}${path}`, { headers })
  if (!response.ok) {
    const error = parseBridgeError(await response.text(), response.status)
    throw new Error(error.message)
  }
  const blob = await response.blob()
  if (isDesktopClient()) {
    const path = await selectLocalSaveLocation(fileName)
    if (!path) return
    await writeLocalDownload(path, new Uint8Array(await blob.arrayBuffer()))
    return
  }
  const url = URL.createObjectURL(blob)
  try {
    const anchor = document.createElement('a')
    anchor.href = url
    anchor.download = fileName
    anchor.style.display = 'none'
    document.body.appendChild(anchor)
    anchor.click()
    anchor.remove()
  } finally {
    window.setTimeout(() => URL.revokeObjectURL(url), 0)
  }
}

function searchParams(filters: AdvancedSearchFilters, includePaging = true) {
  const query = new URLSearchParams({ q: filters.query, sort: filters.sort ?? 'newest', metadata: filters.metadata ?? 'all', fileStatus: filters.fileStatus ?? 'all', metadataStatus: filters.metadataStatus ?? 'all', ratingMin: String(filters.ratingMin ?? 0), ratingFilter: filters.ratingFilter ?? 'all' })
  if (filters.imageStatus && filters.imageStatus !== 'all') query.set('imageStatus', filters.imageStatus)
  if (includePaging) {
    query.set('limit', String(filters.limit ?? 48))
    query.set('offset', String(filters.offset ?? 0))
  }
  if (filters.actorId) query.set('actorId', String(filters.actorId)); if (filters.tagId) query.set('tagId', String(filters.tagId)); if (filters.directorId) query.set('directorId', String(filters.directorId)); if (filters.movieTagId) query.set('movieTagId', String(filters.movieTagId)); if (filters.customTagId) query.set('customTagId', String(filters.customTagId)); if (filters.genreId) query.set('genreId', String(filters.genreId)); if (filters.seriesId) query.set('seriesId', String(filters.seriesId)); if (filters.studioId) query.set('studioId', String(filters.studioId)); if (filters.favorite !== undefined) query.set('favorite', String(filters.favorite)); if (filters.watched !== undefined) query.set('watched', String(filters.watched)); if (filters.libraryId) query.set('libraryId', String(filters.libraryId))
  return query
}

type SmartOrganizationPending = {
  status: 'pending'
  message?: string
  retryAfterMilliseconds?: number
}

function isSmartOrganizationPending(value: SmartOrganizationReport | SmartOrganizationPending): value is SmartOrganizationPending {
  return 'status' in value && value.status === 'pending'
}

function waitForBridgeRetry(milliseconds: number, signal?: AbortSignal) {
  return new Promise<void>((resolve, reject) => {
    if (signal?.aborted) {
      reject(signal.reason ?? new DOMException('The operation was aborted.', 'AbortError'))
      return
    }
    const timer = window.setTimeout(() => {
      signal?.removeEventListener('abort', abort)
      resolve()
    }, milliseconds)
    const abort = () => {
      window.clearTimeout(timer)
      signal?.removeEventListener('abort', abort)
      reject(signal?.reason ?? new DOMException('The operation was aborted.', 'AbortError'))
    }
    signal?.addEventListener('abort', abort, { once: true })
  })
}

async function readSmartOrganization(category?: SmartOrganizationCategoryKey, limit = 200, signal?: AbortSignal, refresh = false) {
  const query = new URLSearchParams({ category: category ?? 'all', limit: String(limit) })
  if (refresh) query.set('refresh', 'true')
  while (true) {
    const value = await request<SmartOrganizationReport | SmartOrganizationPending>(`/api/smart-organization?${query}`, undefined, true, 15_000, signal)
    if (!isSmartOrganizationPending(value)) return value
    query.delete('refresh')
    await waitForBridgeRetry(Math.min(5000, Math.max(250, value.retryAfterMilliseconds ?? 1500)), signal)
  }
}

export const bridge = {
  serverInfo: () => request<ServerInfo>('/api/server-info'),
  health: () => request<BridgeHealth>('/health'),
  metadataHealth: () => request<MetadataHealthSummary>('/api/metadata/health', undefined, true, 30_000),
  metadataHealthAnalysis: () => request<MetadataHealthAnalysisState>('/api/metadata/health/analysis'),
  startMetadataHealthAnalysis: () => request<MetadataHealthAnalysisState>('/api/metadata/health/analysis', { method: 'POST' }),
  cancelMetadataHealthAnalysis: () => request<MetadataHealthAnalysisState>('/api/metadata/health/analysis/cancel', { method: 'POST' }),
  metadataHealthStorage: () => request<MediaStorageAvailability>('/api/metadata/health/storage'),
  pathExists: (path: string) => request<{ path: string; exists: boolean }>(`/api/platform/path-exists?${new URLSearchParams({ path })}`),
  summary: () => request<LibrarySummary>('/api/library/summary'),
  dashboard: (refresh = false, signal?: AbortSignal, userStateOnly = false) => request<DashboardResponse>(`/api/dashboard${userStateOnly ? '?userStateOnly=true' : refresh ? '?refresh=true' : ''}`, undefined, true, 30_000, signal),
  videos: (limit = 24, offset = 0, search = '', sort = 'newest') => {
    const query = new URLSearchParams({ limit: String(limit), offset: String(offset), search, sort })
    return request<MediaPageResult>(`/api/videos?${query}`)
  },
  videoCards: (ids: number[]) => request<MediaItem[]>(`/api/videos/cards?${new URLSearchParams({ ids: ids.join(',') })}`),
  movieGroups: (movieId?: number) => request<import('@/types/media').MovieGroup[]>(`/api/movie-groups${movieId ? `?movieId=${movieId}` : ''}`),
  createMovieGroup: (movieIds: number[], canonicalMovieId?: number) => request<{ message: string; groupId: number }>('/api/movie-groups', { method: 'POST', body: JSON.stringify({ movieIds, canonicalMovieId }) }),
  addMovieGroupMembers: (groupId: number, movieIds: number[], canonicalMovieId?: number) => request<{ message: string; groupId: number }>(`/api/movie-groups/${groupId}/members`, { method: 'POST', body: JSON.stringify({ movieIds, canonicalMovieId }) }),
  removeMovieGroupMember: (groupId: number, movieId: number) => request<{ message: string }>(`/api/movie-groups/${groupId}/members/${movieId}`, { method: 'DELETE' }),
  deleteMovieGroup: (groupId: number) => request<{ message: string }>(`/api/movie-groups/${groupId}`, { method: 'DELETE' }),
  settings: (signal?: AbortSignal) => request<SettingsSnapshot>('/api/settings', undefined, true, bridgeRequestTimeoutMs, signal),
  allSettings: () => cachedGet('/api/settings/all', 30_000, () => request<UnifiedSettings>('/api/settings/all')),
  defaultSettings: () => request<UnifiedSettings>('/api/settings/defaults'),
  saveAllSettings: (value: UnifiedSettings, createMissingMediaStorageRoot = false) => request<UnifiedSettingsSaveResult>(`/api/settings/all?${new URLSearchParams({ createMissingMediaStorageRoot: String(createMissingMediaStorageRoot) })}`, { method: 'PUT', body: JSON.stringify(value) }),
  dataSafetyOverview: (signal?: AbortSignal) => request<DataSafetyOverview>('/api/settings/data-safety/overview', undefined, true, bridgeRequestTimeoutMs, signal),
  automationPlans: () => request<AutomationPlan[]>('/api/automation/plans'),
  automationCleanupItems: () => request<AutomationCleanupItem[]>('/api/automation/cleanup/items'),
  automationPlanEnabled: (id: number, enabled: boolean) => request<AutomationPlan>(`/api/automation/plans/${id}/enabled`, { method: 'PUT', body: JSON.stringify({ enabled }) }),
  automationSchedule: (id: number, value: AutomationScheduleUpdate) => request<AutomationPlan[]>('/api/automation/schedules/' + id, { method: 'PUT', body: JSON.stringify(value) }),
  automationRuns: (planId: number, scheduleId?: number) => request<AutomationPlanRun[]>(`/api/automation/plans/${planId}/runs${scheduleId ? `?scheduleId=${scheduleId}` : ''}`),
  automationAllRuns: (limit = 200) => request<AutomationPlanRun[]>(`/api/automation/runs?limit=${limit}`),
  healthCheckLatest: () => request<HealthCheckSnapshot | null>('/api/health-check/latest'),
  runHealthCheck: (full = true) => request<HealthCheckSnapshot>('/api/health-check/run', { method: 'POST', body: JSON.stringify({ full }) }, true, 10 * 60_000),
  customAutomationPlans: () => request<CustomAutomationPlan[]>('/api/automation/custom-plans'),
  createCustomAutomationPlan: (value: CustomAutomationPlanRequest) => request<CustomAutomationPlan>('/api/automation/custom-plans', { method: 'POST', body: JSON.stringify(value) }),
  updateCustomAutomationPlan: (id: number, value: CustomAutomationPlanRequest) => request<CustomAutomationPlan>(`/api/automation/custom-plans/${id}`, { method: 'PUT', body: JSON.stringify(value) }),
  customAutomationPlanEnabled: (id: number, enabled: boolean) => request<CustomAutomationPlan[]>(`/api/automation/custom-plans/${id}/enabled`, { method: 'PUT', body: JSON.stringify({ enabled }) }),
  deleteCustomAutomationPlan: (id: number) => request<void>(`/api/automation/custom-plans/${id}`, { method: 'DELETE' }),
  createBackup: (value: BackupCreateCommand) => request<BackupResult>('/api/settings/data-safety/backup', { method: 'POST', body: JSON.stringify(value) }, true, 5 * 60_000),
  uploadBackup: (file: File) => {
    const form = new FormData()
    form.append('file', file, file.name)
    return request<BackupValidation>('/api/settings/data-safety/backup/upload', { method: 'POST', body: form }, true, 10 * 60_000)
  },
  validateBackup: (path: string) => request<BackupValidation>(`/api/settings/data-safety/backup/validate?${new URLSearchParams({ path })}`, undefined, true, 5 * 60_000),
  createRestorePlan: (backupPath: string, mode: string) => request<RestorePlan>('/api/settings/data-safety/restore-plan', { method: 'POST', body: JSON.stringify({ backupPath, mode }) }, true, 5 * 60_000),
  exportSettings: () => request<SettingsExport>('/api/settings/export'),
  previewSettingsImport: (value: unknown) => request<SettingsImportPreview>('/api/settings/import-preview', { method: 'POST', body: JSON.stringify(value) }),
  settingsDiagnostics: () => request<SystemDiagnostic>('/api/settings/diagnostics'),
  logCleanupPreview: (retentionDays: number, includeAllHistory = false) => request<LogCleanupPreview>(`/api/system/logs/cleanup-preview?${new URLSearchParams({ retentionDays: String(retentionDays), includeAllHistory: String(includeAllHistory) })}`),
  cleanupLogs: (retentionDays: number, includeAllHistory: boolean, confirmationToken: string) => request<LogCleanupResult>('/api/system/logs/cleanup', { method: 'POST', body: JSON.stringify({ retentionDays, includeAllHistory, confirmationToken }) }),
  performanceDiagnosticsStatus: () => request<PerformanceDiagnosticsStatus>('/api/performance-diagnostics/status'),
  startPerformanceDiagnostics: (value: PerformanceDiagnosticsStart) => request<PerformanceDiagnosticsStatus>('/api/performance-diagnostics/start', { method: 'POST', body: JSON.stringify(value) }),
  stopPerformanceDiagnostics: () => request<PerformanceDiagnosticsStatus>('/api/performance-diagnostics/stop', { method: 'POST' }),
  generatePerformanceSummary: () => request<PerformanceDiagnosticsStatus>('/api/performance-diagnostics/summary', { method: 'POST' }),
  openPerformanceDiagnosticsDirectory: () => request<PlatformOpenResult>('/api/performance-diagnostics/open-directory', { method: 'POST' }),
  cleanupPerformanceDiagnostics: () => request<{ deletedSessions: number; logDirectory: string }>('/api/performance-diagnostics/cleanup', { method: 'POST' }),
  exportPerformanceDiagnostics: (hideMediaFileNames = true) => download(`/api/performance-diagnostics/export?${new URLSearchParams({ hideMediaFileNames: String(hideMediaFileNames) })}`, `performance-diagnostics-${new Date().toISOString().replace(/[:.]/g, '-')}.zip`),
  diagnosticScanStatus: () => request<DiagnosticScanStatus>('/api/sqlite-diagnostic-scan/status'),
  startDiagnosticScan: (libraryId: number) => request<DiagnosticScanStatus>(`/api/libraries/${libraryId}/diagnostic-scan`, { method: 'POST' }),
  exportDiagnosticScan: (hideMediaFileNames = true) => download(`/api/sqlite-diagnostic-scan/export?${new URLSearchParams({ hideMediaFileNames: String(hideMediaFileNames) })}`, `performance-diagnostics-${new Date().toISOString().replace(/[:.]/g, '-')}.zip`),
  checkUpdates: () => request<UpdateCheckResult>('/api/system/update/check', { method: 'POST' }),
  testAmane: (value: AmaneSettings) => request<ProviderConnectionResult>('/api/settings/providers/amane/test', { method: 'POST', body: JSON.stringify(value) }, true, 60_000),
  testMetaTube: (value: MetaTubeSettings) => request<ProviderConnectionResult>('/api/settings/providers/metatube/test', { method: 'POST', body: JSON.stringify(value) }, true, 60_000),
  testJavBus: (value: JavBusSettings) => request<ProviderConnectionResult>('/api/settings/providers/javbus/test', { method: 'POST', body: JSON.stringify(value) }, true, 60_000),
  providerDiagnostics: () => request<ProviderDiagnosticResult[]>('/api/settings/providers/diagnostics', { method: 'POST' }, true, 60_000),
  providerDashboard: () => request<ProviderDashboardItem[]>('/api/developer/providers'),
  providerHistory: (limit = 20) => request<ProviderPlaygroundResult[]>(`/api/developer/providers/history?${new URLSearchParams({ limit: String(limit) })}`),
  testProvider: (provider: string, code: string, bypassCache = false) => request<ProviderPlaygroundResult>('/api/developer/providers/test', { method: 'POST', body: JSON.stringify({ provider, code, bypassCache }) }, true, 120_000),
  clearProviderCache: () => request<{ clearedEntries: number; clearedAt: string }>('/api/developer/providers/cache/clear', { method: 'POST' }),
  ffmpegStatus: () => request<FfmpegToolStatus>('/api/plugins/ffmpeg/status'),
  ffmpegSettings: () => request<FfmpegPluginSettings>('/api/plugins/ffmpeg/settings'),
  saveFfmpegSettings: (value: FfmpegPluginSettings) => request<FfmpegPluginSettings>('/api/plugins/ffmpeg/settings', { method: 'PUT', body: JSON.stringify(value) }),
  generatedCoverSettings: () => request<GeneratedCoverSettings>('/api/movie-wall/generated-cover/settings'),
  saveGeneratedCoverSettings: (value: GeneratedCoverSettings) => request<GeneratedCoverSettings>('/api/movie-wall/generated-cover/settings', { method: 'PUT', body: JSON.stringify(value) }),
  personDetectionStatus: () => request<PersonDetectionStatus>('/api/plugins/ffmpeg/person-detection'),
  renameSettings: () => request<RenameSettings>('/api/settings/rename'),
  saveRenameSettings: (value: RenameSettings) => request<RenameSettings>('/api/settings/rename', { method: 'PUT', body: JSON.stringify(value) }),
  amaneStatus: () => request<AmaneToolStatus>('/api/plugins/amane/status'),
  movie: (id: number, signal?: AbortSignal) => request<MovieDetail>(`/api/videos/${id}`, undefined, true, bridgeRequestTimeoutMs, signal),
  reidentifyMovieNumber: (id: number) => request<MovieNumberUpdateResult>(`/api/videos/${id}/number/reidentify`, { method: 'POST' }),
  updateMovieNumber: (id: number, number: string) => request<MovieNumberUpdateResult>(`/api/videos/${id}/number`, { method: 'PUT', body: JSON.stringify({ number }) }),
  movieImages: (id: number, signal?: AbortSignal) => request<ImageAsset[]>(`/api/videos/${id}/images`, undefined, true, bridgeRequestTimeoutMs, signal),
  movieImageStatus: (id: number) => request<ImageCenterStatus>(`/api/videos/${id}/images/status`),
  imageTicket: (resourceType: 'movie' | 'asset' | 'actor', resourceId: number) => request<{ token?: string; expiresAt?: string; hasImage?: boolean }>(`/api/resources/${resourceType}/${resourceId}/image-ticket`),
  movieImageTickets: (ids: number[]) => request<Record<string, { token?: string; expiresAt?: string }>>('/api/resources/movie/image-tickets', { method: 'POST', body: JSON.stringify({ ids }) }, true, bridgeRequestTimeoutMs, undefined, false),
  actorImageTickets: (ids: number[]) => request<Record<string, { token?: string; expiresAt?: string; hasImage?: boolean }>>('/api/resources/actor/image-tickets', { method: 'POST', body: JSON.stringify({ ids }) }, true, bridgeRequestTimeoutMs, undefined, false),
  assetImageTickets: (ids: number[]) => request<Record<string, { token?: string; expiresAt?: string }>>('/api/resources/asset/image-tickets', { method: 'POST', body: JSON.stringify({ ids }) }, true, bridgeRequestTimeoutMs, undefined, false),
  setImageLock: (imageId: number, locked: boolean) => request<ImageMutationResult>(`/api/image-assets/${imageId}/lock`, { method: 'PUT', body: JSON.stringify({ locked }) }),
  replaceMovieImage: (movieId: number, type: string, path: string) => request<ImageMutationResult>(`/api/videos/${movieId}/images/${encodeURIComponent(type)}/replace`, { method: 'POST', body: JSON.stringify({ path }) }),
  uploadMovieImage: (movieId: number, type: string, file: Blob, fileName: string) => { const form = new FormData(); form.append('file', file, fileName); return request<ImageMutationResult>(`/api/videos/${movieId}/images/${encodeURIComponent(type)}/upload`, { method: 'POST', body: form }, true, 120_000) },
  cropMovieCard: (movieId: number, command: ImageCropCommand) => request<ImageMutationResult>(`/api/videos/${movieId}/images/crop-card`, { method: 'POST', body: JSON.stringify(command) }),
  setScreenshotAsDisplay: (movieId: number, imageId: number, confirmed = false) => request<ImageDisplaySelectionResult>(`/api/videos/${movieId}/images/${imageId}/set-display`, { method: 'POST', body: JSON.stringify({ confirmed }) }),
  coverCrop: (movieId: number) => request<CoverCrop>(`/api/videos/${movieId}/cover-crop`),
  coverCrops: (movieIds: number[], signal?: AbortSignal) => request<Record<string, CoverCrop>>(`/api/videos/cover-crops?ids=${movieIds.join(',')}`, undefined, true, bridgeRequestTimeoutMs, signal),
  setCoverCrop: (movieId: number, mode: CoverCrop['mode']) => request<CoverCrop>(`/api/videos/${movieId}/cover-crop`, { method: 'PUT', body: JSON.stringify({ mode }) }),
  generateMovieImage: (movieId: number, type: string, notifyGlobal = true) => request<ImageTaskLaunchResult>(`/api/videos/${movieId}/images/${encodeURIComponent(type)}/generate`, { method: 'POST' }, true, bridgeRequestTimeoutMs, undefined, notifyGlobal),
  previewDeleteImage: (imageId: number) => request<ImageDeletePreview>(`/api/image-assets/${imageId}/delete-preview`),
  deleteImage: (imageId: number, confirmationToken: string) => request<ImageMutationResult>(`/api/image-assets/${imageId}/delete`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  revealImage: (imageId: number) => request<PlatformOpenResult>(`/api/image-assets/${imageId}/reveal`, { method: 'POST' }),
  openImageDirectory: (imageId: number) => request<PlatformOpenResult>(`/api/image-assets/${imageId}/open-directory`, { method: 'POST' }),
  imageCachePreview: () => request<ImageCachePreview>('/api/images/cache/cleanup-preview'),
  cleanupImageCache: (confirmationToken: string) => request<ImageCacheCleanupResult>('/api/images/cache/cleanup', { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  rebuildImageCache: () => request<ImageCacheRebuildLaunchResult>('/api/images/cache/rebuild', { method: 'POST' }),
  previewNfoExport: (movieId: number) => request<NfoPreview>(`/api/videos/${movieId}/nfo/export-preview`),
  exportNfo: (movieId: number, confirmationToken: string, separateWhenLocked = false) => request<NfoMutationResult>(`/api/videos/${movieId}/nfo/export?separateWhenLocked=${separateWhenLocked}`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  previewNfoImport: (movieId: number) => request<NfoPreview>(`/api/videos/${movieId}/nfo/import-preview`),
  importNfo: (movieId: number, confirmationToken: string) => request<NfoMutationResult>(`/api/videos/${movieId}/nfo/import`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  organizerDryRun: (movieIds: number[], fileNameTemplate: string, destinationDirectory?: string, rename?: RenameSettings) => request<OrganizerPreview>('/api/organizer/dry-run', { method: 'POST', body: JSON.stringify({ movieIds, fileNameTemplate, destinationDirectory: destinationDirectory || null, informationSeparator: rename?.informationSeparator, listSeparator: rename?.listSeparator, trimTitle: rename?.trimTitle }) }),
  organizerPreview: (taskId: number) => request<OrganizerPreview>(`/api/organizer/${taskId}/preview`),
  executeOrganizer: (taskId: number, confirmationToken: string) => request<OrganizerLaunchResult>(`/api/organizer/${taskId}/execute`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  startMetadataRepairDryRun: (value: MetadataRepairScanCommand) => request<MetadataRepairLaunchResult>('/api/metadata/repair/dry-run', { method: 'POST', body: JSON.stringify(value) }),
  metadataRepair: (taskId: number, signal?: AbortSignal) => request<MetadataRepairPreview>(`/api/metadata/repair/${taskId}`, undefined, true, 30_000, signal),
  executeMetadataRepair: (taskId: number, confirmationToken: string) => request<MetadataRepairLaunchResult>(`/api/metadata/repair/${taskId}/execute`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  cancelMetadataRepair: (taskId: number) => request<TaskMutationResult>(`/api/metadata/repair/${taskId}/cancel`, { method: 'POST' }),
  rollbackMetadataRepair: (taskId: number) => request<MetadataRepairLaunchResult>(`/api/metadata/repair/${taskId}/rollback`, { method: 'POST' }),
  exportMetadataRepair: (taskId: number) => request<MetadataRepairExportResult>(`/api/metadata/repair/${taskId}/export`, { method: 'POST' }),
  downloadMetadataRepair: (taskId: number) => download(`/api/metadata/repair/${taskId}/export/download`, `metadata-repair-${taskId}.csv`),
  startMetadataCompletionDryRun: (value: MetadataCompletionScanCommand) => request<MetadataCompletionLaunchResult>('/api/metadata/completion/dry-run', { method: 'POST', body: JSON.stringify(value) }),
  metadataCompletion: (taskId: number, signal?: AbortSignal) => request<MetadataCompletionPreview>(`/api/metadata/completion/${taskId}`, undefined, true, 30_000, signal),
  executeMetadataCompletion: (taskId: number, confirmationToken: string) => request<MetadataCompletionLaunchResult>(`/api/metadata/completion/${taskId}/execute`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  pauseMetadataCompletion: (taskId: number) => request<MetadataCompletionLaunchResult>(`/api/metadata/completion/${taskId}/pause`, { method: 'POST' }),
  resumeMetadataCompletion: (taskId: number) => request<MetadataCompletionLaunchResult>(`/api/metadata/completion/${taskId}/resume`, { method: 'POST' }),
  rollbackMetadataCompletion: (taskId: number) => request<MetadataCompletionLaunchResult>(`/api/metadata/completion/${taskId}/rollback`, { method: 'POST' }),
  exportMetadataCompletion: (taskId: number) => request<MetadataCompletionExportResult>(`/api/metadata/completion/${taskId}/export`, { method: 'POST' }),
  downloadMetadataCompletion: (taskId: number) => download(`/api/metadata/completion/${taskId}/export/download`, `metadata-completion-${taskId}.csv`),
  downloadMetadataManualTemplate: (taskId: number) => download(`/api/metadata/completion/${taskId}/manual-template/download`, `metadata-manual-${taskId}.csv`),
  downloadMetadataManualCatalog: () => download('/api/metadata/completion/manual-catalog/download', 'metadata-manual-catalog.csv'),
  previewMetadataManualCatalog: (csv: string) => request<import('@/types/media').MetadataManualImportPreview>('/api/metadata/completion/manual-catalog/preview', { method: 'POST', body: JSON.stringify({ csv }) }),
  executeMetadataManualCatalog: (csv: string, confirmationToken: string) => request<import('@/types/media').MetadataManualImportPreview>('/api/metadata/completion/manual-catalog/execute', { method: 'POST', body: JSON.stringify({ csv, confirmationToken }) }, true, 120_000),
  previewMetadataManualImport: (taskId: number, csv: string) => request<import('@/types/media').MetadataManualImportPreview>(`/api/metadata/completion/${taskId}/manual-import/preview`, { method: 'POST', body: JSON.stringify({ csv }) }),
  executeMetadataManualImport: (taskId: number, csv: string, confirmationToken: string) => request<import('@/types/media').MetadataManualImportPreview>(`/api/metadata/completion/${taskId}/manual-import/execute`, { method: 'POST', body: JSON.stringify({ csv, confirmationToken }) }, true, 120_000),
  previewDuplicateDelete: (groups: DuplicateDeleteGroupCommand[], mode: 'metadata' | 'media' | 'permanent' = 'permanent', deleteDatabaseInfo = true) =>
    request<DuplicateDeletePreview>('/api/organizer/duplicates/preview-delete', { method: 'POST', body: JSON.stringify({ groups, mode, deleteDatabaseInfo }) }, true, 60_000),
  executeDuplicateDelete: (groups: DuplicateDeleteGroupCommand[], mode: 'metadata' | 'media' | 'permanent', deleteDatabaseInfo: boolean, confirmationToken: string, confirmOriginalMedia = false, confirmCount?: number) =>
    request<SafeDeleteLaunchResult>('/api/organizer/duplicates/execute-delete', { method: 'POST', body: JSON.stringify({ groups, mode, deleteDatabaseInfo, confirmationToken, confirmOriginalMedia, confirmCount }) }),
  syncMovie: (id: number, source?: 'Amane' | 'MetaTube' | 'JavBus' | 'MDC-NG') => request<ScanLaunchResult>(`/api/videos/${id}/sync${source ? `?${new URLSearchParams({ source })}` : ''}`, { method: 'POST' }),
  rescrapeMovie: (id: number) => request<ScanLaunchResult>(`/api/videos/${id}/rescrape`, { method: 'POST' }),
  previewHealthRepair: (metadataStatus: string, targetFields: string[]) => request<FilteredMovieSyncPreview>('/api/videos/filter-sync/preview', { method: 'POST', body: JSON.stringify({ metadataStatus, targetFields }) }),
  launchHealthRepair: (metadataStatus: string, targetFields: string[]) => request<FilteredMovieSyncResult>('/api/videos/filter-sync', { method: 'POST', body: JSON.stringify({ metadataStatus, targetFields }) }),
  neighbors: (id: number, filters: AdvancedSearchFilters = { query: '' }, signal?: AbortSignal) => request<NeighborResult>(`/api/videos/${id}/neighbors?${searchParams(filters, false)}`, undefined, true, bridgeRequestTimeoutMs, signal),
  search: (query: string, limit = 12, entitiesOnly = false, signal?: AbortSignal) => {
    const params = new URLSearchParams({ q: query, limit: String(limit) })
    if (entitiesOnly) params.set('entitiesOnly', 'true')
    return request<GlobalSearchResult>(`/api/search?${params}`, undefined, true, bridgeRequestTimeoutMs, signal)
  },
  libraries: () => cachedGet('/api/libraries', 30_000, () => request<MediaLibrary[]>('/api/libraries')),
  runtimeStorage: (signal?: AbortSignal) => request<RuntimeStorageInfo>('/api/runtime/storage', undefined, true, bridgeRequestTimeoutMs, signal),
  describeFnosMediaFolder: (path: string) => request<FnosMediaPathSelection>(`/api/platform/fnos/media-folder?${new URLSearchParams({ path })}`),
  resolveFnosMediaFolder: (path: string) => request<FnosMediaPathSelection>('/api/platform/fnos/media-folder/resolve', { method: 'POST', body: JSON.stringify({ path }) }),
  mediaDirectories: (path = '/media') => request<MediaDirectoryListing>(`/api/media-directories?${new URLSearchParams({ path })}`),
  createLibrary: (value: LibraryInput) => request<LibraryMutationResult>('/api/libraries', { method: 'POST', body: JSON.stringify(value) }),
  updateLibrary: (libraryId: number, value: LibraryInput) => request<LibraryMutationResult>(`/api/libraries/${libraryId}`, { method: 'PUT', body: JSON.stringify(value) }),
  previewDeleteLibrary: (libraryId: number) => request<LibraryDeletePreview>(`/api/libraries/${libraryId}/delete-preview`),
  deleteLibrary: (libraryId: number, confirmationToken: string) => request<LibraryMutationResult>(`/api/libraries/${libraryId}/delete`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  previewLibraryMissingCleanup: (libraryId: number) => request<LibraryMissingCleanupPreview>(`/api/libraries/${libraryId}/missing-cleanup-preview`),
  cleanupLibraryMissing: (libraryId: number, confirmationToken: string) => request<LibraryMissingCleanupResult>(`/api/libraries/${libraryId}/missing-cleanup`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  scanLibrary: (libraryId: number, fullScan = false, autoSync = true) => request<ScanLaunchResult>(`/api/libraries/${libraryId}/scan`, { method: 'POST', body: JSON.stringify({ fullScan, autoSync }) }),
  tasks: (limit?: number, signal?: AbortSignal) => request<TaskItem[]>(limit && limit > 0 ? `/api/tasks?limit=${limit}` : '/api/tasks', undefined, true, bridgeRequestTimeoutMs, signal),
  task: (taskId: number, signal?: AbortSignal) => request<TaskItem>(`/api/tasks/${taskId}`, undefined, true, bridgeRequestTimeoutMs, signal),
  tasksPage: (limit = 50, offset = 0, status = 'all', types = '', signal?: AbortSignal) => request<{ items: TaskItem[]; total: number; limit: number; offset: number; counts: { type: string; status: string; count: number }[] }>(`/api/tasks/page?${new URLSearchParams({ limit: String(limit), offset: String(offset), status, types })}`, undefined, true, bridgeRequestTimeoutMs, signal),
  taskLogs: (taskId: number, limit = 200, signal?: AbortSignal, beforeId?: number) => request<TaskLogItem[]>(`/api/tasks/${taskId}/logs?limit=${limit}${beforeId ? `&beforeId=${beforeId}` : ''}`, undefined, true, bridgeRequestTimeoutMs, signal),
  pauseTask: (taskId: number, localUpdate = false) => request<TaskMutationResult>(`/api/tasks/${taskId}/pause`, { method: 'POST' }, true, bridgeRequestTimeoutMs, undefined, !localUpdate),
  resumeTask: (taskId: number, localUpdate = false) => request<TaskMutationResult>(`/api/tasks/${taskId}/resume`, { method: 'POST' }, true, bridgeRequestTimeoutMs, undefined, !localUpdate),
  cancelTask: (taskId: number, localUpdate = false) => request<TaskMutationResult>(`/api/tasks/${taskId}/cancel`, { method: 'POST' }, true, bridgeRequestTimeoutMs, undefined, !localUpdate),
  cancelTasks: (taskIds: number[]) => request<{ count: number; message: string }>('/api/tasks/batch/cancel', { method: 'POST', body: JSON.stringify(taskIds) }),
  resumeTasks: (taskIds: number[]) => request<{ count: number; message: string }>('/api/tasks/batch/resume', { method: 'POST', body: JSON.stringify(taskIds) }),
  retryTasks: (taskIds: number[]) => request<{ count: number; message: string }>('/api/tasks/batch/retry', { method: 'POST', body: JSON.stringify(taskIds) }),
  cancelSyncTasks: (taskIds: number[]) => request<{ count: number; message: string }>('/api/tasks/batch/cancel-sync', { method: 'POST', body: JSON.stringify(taskIds) }),
  retryTask: (taskId: number, localUpdate = false) => request<ScanLaunchResult>(`/api/tasks/${taskId}/retry`, { method: 'POST' }, true, bridgeRequestTimeoutMs, undefined, !localUpdate),
  deleteTask: (taskId: number) => request<TaskCleanupResult>(`/api/tasks/${taskId}`, { method: 'DELETE' }),
  cleanupTasks: (status: string, types?: string) => request<TaskCleanupResult>('/api/tasks/cleanup', { method: 'POST', body: JSON.stringify({ status, types }) }),
  pauseQueuedTasks: () => request<TaskCleanupResult>('/api/tasks/pause-queued', { method: 'POST' }),
  resumePausedTasks: () => request<TaskCleanupResult>('/api/tasks/resume-paused', { method: 'POST' }),
  openDirectory: (path: string) => request<PlatformOpenResult>('/api/platform/open-directory', { method: 'POST', body: JSON.stringify({ path }) }),
  revealFile: (path: string) => request<PlatformOpenResult>('/api/platform/reveal-file', { method: 'POST', body: JSON.stringify({ path }) }),
  openUrl: (url: string) => request<PlatformOpenResult>('/api/platform/open-url', { method: 'POST', body: JSON.stringify({ url }) }),
  entitiesAll: (search = '', sort = 'count', limit = 48, offset = 0, libraryId?: number, types?: string) => {
    const query = new URLSearchParams({ search, sort, limit: String(limit), offset: String(offset) })
    if (libraryId) query.set('libraryId', String(libraryId))
    if (types) query.set('types', types)
    const path = `/api/entities/all?${query}`
    return cachedGet(path, 15_000, () => request<AllEntitiesPageResult>(path))
  },
  entities: (type: 'actors' | 'directors' | 'series' | 'studios' | 'genres' | 'tags' | 'custom-tags' | 'movie-tags', search = '', sort = 'count', limit = 48, offset = 0, libraryId?: number, categoryId?: number) => {
    const query = new URLSearchParams({ search, sort, limit: String(limit), offset: String(offset) })
    if (libraryId) query.set('libraryId', String(libraryId))
    if (categoryId) query.set('categoryId', String(categoryId))
    const path = `/api/entities/${type}?${query}`
    return cachedGet(path, 15_000, () => request<EntityPageResult>(path))
  },
  actor: (id: number) => request<ActorDetail>(`/api/actors/${id}`),
  actorProfilePreview: (id: number, source?: 'Minnano' | 'Wikipedia JP') => request<ActorProfilePreview>(`/api/actors/${id}/profile-preview${source ? `?${new URLSearchParams({ source })}` : ''}`),
  applyActorProfile: (id: number, candidate: ActorProfileCandidate) => request<{ actorId: number; updatedFields: string[]; conflicts: string[] }>(`/api/actors/${id}/profile-apply`, { method: 'POST', body: JSON.stringify(candidate) }),
  completeActorProfiles: (allActors = false, search = '', limit = 24) => request<ActorProfileCompleteLaunchResult>('/api/actors/profile-complete', { method: 'POST', body: JSON.stringify({ search, limit, allActors }) }),
  entityMovies: (type: 'actors' | 'directors' | 'series' | 'studios' | 'genres' | 'tags' | 'custom-tags' | 'movie-tags', id: number, limit = 48, offset = 0) => request<MediaPageResult>(`/api/entities/${type}/${id}/movies?${new URLSearchParams({ limit: String(limit), offset: String(offset) })}`),
  collection: (kind: 'favorites' | 'history', limit = 48, offset = 0) => request<MediaPageResult>(`/api/collections/${kind}?${new URLSearchParams({ limit: String(limit), offset: String(offset) })}`),
  advancedSearch: (filters: AdvancedSearchFilters, signal?: AbortSignal) => {
    const path = `/api/search/advanced?${searchParams(filters)}`
    const cacheKey = `${serverOrigin()}|${path}`
    const hit = responseCache.get(cacheKey)
    if (hit && hit.expiresAt > Date.now() && !signal?.aborted) {
      return Promise.resolve(hit.value as MediaPageResult)
    }
    return request<MediaPageResult>(path, undefined, true, bridgeRequestTimeoutMs, signal).then((result) => {
      if (!signal?.aborted) {
        responseCache.delete(cacheKey)
        responseCache.set(cacheKey, { value: result, expiresAt: Date.now() + 15_000 })
        while (responseCache.size > MAX_RESPONSE_CACHE) {
          const oldest = responseCache.keys().next().value
          if (oldest === undefined) break
          responseCache.delete(oldest)
        }
      }
      return result
    })
  },
  folderPage: (libraryId: number, path = '', sort = 'folderNameAsc', limit = 48, offset = 0, signal?: AbortSignal) => request<import('@/types/media').FolderPageResult>(`/api/libraries/${libraryId}/folder-page?${new URLSearchParams({ path, sort, limit: String(limit), offset: String(offset) })}`, undefined, true, bridgeRequestTimeoutMs, signal),
  randomMovie: (filters: AdvancedSearchFilters) => request<RandomMovieResult>(`/api/search/random?${searchParams(filters)}`),
  metadataOverview: () => request<MetadataOverview>('/api/metadata/overview'),
  diagnostics: () => request<DiagnosticsResult>('/api/diagnostics'),
  duplicates: (rule: 'all' | 'code' | 'path' | 'hash' = 'all', limit = 100) => request<DuplicateResults>(`/api/duplicates?${new URLSearchParams({ rule, limit: String(limit) })}`),
  maintenanceReport: (limit = 50, offset = 0) => request<MaintenanceReport>(`/api/maintenance/report?${new URLSearchParams({ limit: String(limit), offset: String(offset) })}`),
  actorProfileIssues: (signal?: AbortSignal) => request<import('@/types/media').MaintenanceIssue[]>('/api/maintenance/actor-profile-issues', undefined, true, bridgeRequestTimeoutMs, signal),
  movieIssues: (signal?: AbortSignal) => request<import('@/types/media').MaintenanceIssue[]>('/api/maintenance/movie-issues', undefined, true, bridgeRequestTimeoutMs, signal),
  smartOrganization: (category?: SmartOrganizationCategoryKey, limit = 200, signal?: AbortSignal, refresh = false) => readSmartOrganization(category, limit, signal, refresh),
  repairSmartImages: (movieIds: number[], all = false) => request<import('@/types/media').SmartImageRepairTask[]>('/api/smart-organization/images/repair', { method: 'POST', body: JSON.stringify({ movieIds, all }) }, true, bridgeRequestTimeoutMs, undefined, false),
  smartImageRepairStates: (taskIds: number[], signal?: AbortSignal) => request<import('@/types/media').SmartImageRepairTask[]>('/api/smart-organization/images/repair-state', { method: 'POST', body: JSON.stringify(taskIds) }, true, bridgeRequestTimeoutMs, signal, false),
  controlQueuedImageRepairs: (taskIds: number[], action: 'pause' | 'resume' | 'cancel') => request<{ count: number; message: string }>('/api/smart-organization/images/repair-control', { method: 'POST', body: JSON.stringify({ taskIds, action }) }, true, bridgeRequestTimeoutMs, undefined, false),
  play: (dataId: number) =>
    request<{ started: boolean; path: string }>(`/api/videos/${dataId}/play`, {
      method: 'POST',
    }),
  playSource: (dataId: number) => request<PlaybackSource>(`/api/videos/${dataId}/play-source`),
  playSourceFile: (dataId: number, mediaFileId: number) => request<PlaybackSource>(`/api/videos/${dataId}/media-files/${mediaFileId}/play-source`),
  streamTicket: (dataId: number) => request<{ token: string; expiresAt: string; url: string }>(`/api/videos/${dataId}/stream-ticket`),
  streamTicketFile: (dataId: number, mediaFileId: number) => request<{ token: string; expiresAt: string; url: string }>(`/api/videos/${dataId}/media-files/${mediaFileId}/stream-ticket`),
  streamTicketState: (token: string, resourceId: number) => request<{ requested: boolean }>('/api/videos/stream-ticket-state',
    { method: 'POST', body: JSON.stringify({ token, resourceId }) }, true, 5000, undefined, false, 0),
  clientPlaybackSettings: () => invoke<ClientPlaybackSettings>('get_client_playback'),
  saveClientPlaybackSettings: (settings: ClientPlaybackSettings) => invoke<ClientPlaybackSettings>('save_client_playback', { settings }),
  playbackSettings: () => request<UnifiedSettings['playback']>('/api/settings/playback'),
  savePlaybackSettings: (settings: UnifiedSettings['playback']) => request<UnifiedSettings['playback']>('/api/settings/playback/preferences', { method: 'PUT', body: JSON.stringify(settings) }),
  saveClientRuntime,
  openMedia: (playerPath: string, source: string, extension = '.mp4', remote = false) => invoke<void>('open_media', { playerPath, source, extension, remote }),
  recordPlayback: (dataId: number, value: PlaybackRecordCommand) => request<{ recorded: boolean }>(`/api/videos/${dataId}/playback-record`, { method: 'POST', body: JSON.stringify(value) }),
  savePlaybackPosition: (dataId: number, positionSeconds: number) => request<{ saved: boolean }>(`/api/videos/${dataId}/playback-position`, { method: 'PUT', body: JSON.stringify({ positionSeconds }) }),
  setUserState: (movieId: number, value: { favorite?: boolean; rating?: number; clearRating?: boolean }) =>
    request<MutationResult>(`/api/videos/${movieId}/state`, { method: 'PATCH', body: JSON.stringify(value) }),
  setBatchFavorite: (movieIds: number[], favorite: boolean) => request<MutationResult>('/api/videos/batch/favorite', { method: 'POST', body: JSON.stringify({ movieIds, favorite }) }),
  setBatchRating: (movieIds: number[], rating?: number, clearRating = false) => request<MutationResult>('/api/videos/batch/rating', { method: 'POST', body: JSON.stringify({ movieIds, rating: rating ?? null, clearRating }) }),
  createBatchSync: (movieIds: number[]) => request<SyncBatchLaunchResult>('/api/videos/batch/sync', { method: 'POST', body: JSON.stringify(movieIds) }),
  syncBatchProgress: (taskIds: number[], signal?: AbortSignal) => request<SyncBatchProgress>('/api/videos/batch/sync-progress', { method: 'POST', body: JSON.stringify({ taskIds }) }, true, bridgeRequestTimeoutMs, signal, false),
  createLibrarySync: (libraryId?: number) => request<{ count: number; message: string }>('/api/videos/library/sync', { method: 'POST', body: JSON.stringify({ libraryId: libraryId ?? null }) }),
  previewFilteredSync: (filters: AdvancedSearchFilters) => request<FilteredMovieSyncPreview>('/api/videos/filter-sync/preview', { method: 'POST', body: JSON.stringify(filters) }),
  createFilteredSync: (filters: AdvancedSearchFilters) => request<FilteredMovieSyncResult>('/api/videos/filter-sync', { method: 'POST', body: JSON.stringify(filters) }),
  createFilteredScreenshots: (filters: AdvancedSearchFilters) => request<FilteredMovieSyncResult>('/api/videos/filter-images/screenshot', { method: 'POST', body: JSON.stringify(filters) }),
  orphanSummary: () => request<import('@/types/media').OrphanResourceSummary>('/api/orphan-resources/summary'),
  orphanResources: (kind = '', classification = 'Confirmed', limit = 200, offset = 0) => request<import('@/types/media').OrphanResourcePage>(`/api/orphan-resources?${new URLSearchParams({kind, classification, limit: String(limit), offset: String(offset)})}`),
  scanOrphans: () => request<SafeDeleteLaunchResult>('/api/orphan-resources/scan', { method: 'POST' }),
  previewOrphanCleanup: (resourceIds: number[], allMatching = false, kind = '', excludedIds: number[] = []) => request<import('@/types/media').OrphanCleanPreview>('/api/orphan-resources/preview', { method: 'POST', body: JSON.stringify({resourceIds, allMatching, kind, excludedIds}) }, true, allMatching ? 120_000 : bridgeRequestTimeoutMs),
  executeOrphanCleanup: (confirmationToken: string, confirmCount: number) => request<SafeDeleteLaunchResult>('/api/orphan-resources/execute', { method: 'POST', body: JSON.stringify({confirmationToken, confirmCount}) }),
  orphanTask: (id: number, signal?: AbortSignal) => request<TaskItem>(`/api/orphan-resources/tasks/${id}`, undefined, true, bridgeRequestTimeoutMs, signal),
  deleteWallCount: (filters: AdvancedSearchFilters, excludedMovieIds: number[], signal?: AbortSignal) => request<{total: number}>('/api/delete/wall-count', {method: 'POST', body: JSON.stringify({filters, excludedMovieIds})}, true, bridgeRequestTimeoutMs, signal),
  activeDeleteStates: (signal?: AbortSignal) => request<import('@/types/media').DeleteTaskState[]>('/api/delete/tasks/active', undefined, true, bridgeRequestTimeoutMs, signal),
  deleteTaskState: (id: number, signal?: AbortSignal) => request<import('@/types/media').DeleteTaskState>(`/api/delete/tasks/${id}/state`, undefined, true, bridgeRequestTimeoutMs, signal),
  previewSafeDelete: (value: SafeDeletePreviewCommand) => request<SafeDeletePreview>('/api/delete/preview', { method: 'POST', body: JSON.stringify(value) }, true, 60_000),
  executeSafeDelete: (preview: SafeDeletePreviewCommand, confirmationToken: string, confirmOriginalMedia = false) =>
    request<SafeDeleteLaunchResult>('/api/delete/execute', { method: 'POST', body: JSON.stringify({ ...preview, confirmationToken, confirmOriginalMedia, allowPermanentDelete: preview.mode === 'permanent' && confirmOriginalMedia, confirmCount: new Set(preview.movieIds).size }) }),
  tagGroups: () => cachedGet('/api/tags/groups', 30_000, () => request<import('@/types/media').TagCategory[]>('/api/tags/groups')),
  createTagCategory: (name: string) => request<MutationResult & { id: number }>('/api/tag-categories', { method: 'POST', body: JSON.stringify({ name }) }),
  updateTagCategory: (id: number, name: string) => request<MutationResult>(`/api/tag-categories/${id}`, { method: 'PUT', body: JSON.stringify({ name }) }),
  moveTagCategory: (id: number, direction: 'up' | 'down') => request<MutationResult>(`/api/tag-categories/${id}/move`, { method: 'POST', body: JSON.stringify({ direction }) }),
  reorderTagCategory: (id: number, sortOrder: number) => request<MutationResult>(`/api/tag-categories/${id}/order`, { method: 'PUT', body: JSON.stringify({ sortOrder }) }),
  deleteTagCategory: (id: number) => request<MutationResult>(`/api/tag-categories/${id}`, { method: 'DELETE', body: JSON.stringify({ confirm: true }) }),
  moveTag: (tagId: number, categoryId: number) => request<MutationResult>(`/api/tags/${tagId}/category`, { method: 'PUT', body: JSON.stringify({ categoryId }) }),
  mergeTags: (sourceTagIds: number[], targetName: string, categoryId: number) => request<MutationResult & { targetId: number; movieCount: number }>('/api/tags/merge', { method: 'POST', body: JSON.stringify({ sourceTagIds, targetName, categoryId }) }),
  createTag: (value: { name: string; description?: string; color?: string; categoryId?: number }) => request<MutationResult & { id: number }>('/api/tags', { method: 'POST', body: JSON.stringify(value) }),
  updateTag: (tagId: number, value: { name: string; description?: string; color?: string }) => request<MutationResult>(`/api/tags/${tagId}`, { method: 'PUT', body: JSON.stringify(value) }),
  previewDeleteTag: (tagId: number) => request<ImpactPreview>(`/api/tags/${tagId}/delete-preview`),
  deleteTag: (tagId: number, confirmationToken: string) => request<MutationResult>(`/api/tags/${tagId}/delete`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  updateMovieTags: (movieId: number, addTagIds: number[], removeTagIds: number[]) => request<MutationResult>(`/api/videos/${movieId}/tags`, { method: 'PATCH', body: JSON.stringify({ addTagIds, removeTagIds }) }),
  tagSuggestions: (movieId: number) => request<import('@/types/media').TagSuggestion[]>(`/api/videos/${movieId}/tag-suggestions`),
  updateBatchTags: (movieIds: number[], addTagIds: number[], removeTagIds: number[]) => request<MutationResult>('/api/videos/batch/tags', { method: 'POST', body: JSON.stringify({ movieIds, addTagIds, removeTagIds }) }),
  updateActor: (actorId: number, value: { name: string; alias?: string; gender?: number; birthDate?: string; description?: string }) => request<MutationResult>(`/api/actors/${actorId}`, { method: 'PUT', body: JSON.stringify(value) }),
  setMovieActors: (movieId: number, actorIds: number[]) => request<MutationResult>(`/api/videos/${movieId}/actors`, { method: 'PUT', body: JSON.stringify({ actorIds }) }),
  previewActorRepair: () => request<ActorRepairPreview>('/api/actors/repair-preview'),
  applyActorRepair: (confirmationToken: string) => request<MutationResult>('/api/actors/repair', { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
  rollbackOperation: (auditId: number) => request<MutationResult>(`/api/operations/${auditId}/rollback`, { method: 'POST' }),
  previewDeleteMovie: (movieId: number) => request<MovieDeletePreview>(`/api/videos/${movieId}/delete-preview`),
  deleteMovie: (movieId: number, confirmationToken: string) => request<MutationResult>(`/api/videos/${movieId}/delete`, { method: 'POST', body: JSON.stringify({ confirmationToken }) }),
}

configurePerformanceEventSink((events: PerformanceEvent[]) => request<PerformanceDiagnosticsStatus>('/api/performance-diagnostics/events', {
  method: 'POST', body: JSON.stringify(events),
}, true, 30000, undefined, false))

// Counts and delete-specific views subscribe separately; never reload MovieWall.
export const LMM_DELETION_CHANGED_EVENT = 'lmm:deletion-changed'
