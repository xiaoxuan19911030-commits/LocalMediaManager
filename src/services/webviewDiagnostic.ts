import { buildInfo } from '@/buildInfo'

type DiagnosticApi = {
  stage: (name: string, detail?: Record<string, unknown>) => void
  hide: () => void
  show: (fatal?: boolean) => void
  state: { root: { exists: boolean; mounted: boolean; childCount: number; textLength: number } | null }
}

declare global {
  interface Window { __LMM_WEBVIEW_DIAGNOSTIC__?: DiagnosticApi }
}

export function installWebViewBootstrap() {
  window.__LMM_WEBVIEW_DIAGNOSTIC__?.stage('REACT_BOOT_START', { version: buildInfo.version, revision: buildInfo.revision })
}

export function markWebViewStage(name: string, detail?: unknown) {
  const api = window.__LMM_WEBVIEW_DIAGNOSTIC__
  if (!api) return
  if (name === 'REACT_ROOT_FOUND') {
    const root = document.getElementById('root')
    api.state.root = { exists: !!root, mounted: false, childCount: root?.children.length || 0, textLength: root?.textContent?.length || 0 }
  }
  api.stage(name, typeof detail === 'object' && detail ? detail as Record<string, unknown> : detail ? { message: String(detail) } : undefined)
  if (name === 'REACT_MOUNT_SUCCESS') {
    const root = document.getElementById('root')
    api.state.root = { exists: !!root, mounted: true, childCount: root?.children.length || 0, textLength: root?.textContent?.length || 0 }
    api.stage('FIRST_RENDER')
    api.hide()
  }
  if (name === 'REACT_MOUNT_FAILED') api.show(true)
}
