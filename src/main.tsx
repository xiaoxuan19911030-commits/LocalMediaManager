import React from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router'
import { router } from '@/app/router'
import { LmmThemeProvider } from '@/themes/ThemeContext'
import { AppConfirmDialogHost } from '@/components/AppConfirmDialog'
import { BrandSplash } from '@/components/BrandSplash'
import { bridge, initializeClientRuntime } from '@/services/bridge'
import { clientPlatform, isWebClient } from '@/services/clientPlatform'
import { buildInfo } from '@/buildInfo'
import { performanceDiagnosticsEnabled, startBrowserPerformanceObservers } from '@/services/performanceDiagnostics'
import './styles.css'
import { installWebViewBootstrap, markWebViewStage } from '@/services/webviewDiagnostic'

installWebViewBootstrap()
markWebViewStage('REACT_BOOT_START')
const root = document.getElementById('root')
markWebViewStage(root ? 'REACT_ROOT_FOUND' : 'REACT_ROOT_MISSING')
if (!root) throw new Error('Missing root element')

class BootErrorBoundary extends React.Component<React.PropsWithChildren, { hasError: boolean }> {
  state = { hasError: false }
  static getDerivedStateFromError() { return { hasError: true } }
  componentDidCatch(error: unknown) {
    console.error('WEB_REACT_STARTUP_ERROR', error)
  }
  render() {
    if (this.state.hasError) return <div style={{ padding: 24 }}>应用加载失败，请刷新后重试。</div>
    return this.props.children
  }
}

const renderApp = () => {
  markWebViewStage('REACT_MOUNT_ATTEMPT')
  try {
    createRoot(root).render(
      <React.StrictMode>
        <BootErrorBoundary>
          <LmmThemeProvider>
            <BrandSplash />
            <AppConfirmDialogHost />
            <RouterProvider router={router} />
          </LmmThemeProvider>
        </BootErrorBoundary>
      </React.StrictMode>,
    )
    markWebViewStage('REACT_RENDER_REQUESTED')
  } catch (error) {
    markWebViewStage('REACT_MOUNT_FAILED', error)
    throw error
  }
}

const initializePerformanceDiagnostics = async () => {
  if (!performanceDiagnosticsEnabled()) return
  startBrowserPerformanceObservers()
  const status = await bridge.performanceDiagnosticsStatus()
  if (!status.enabled) await bridge.startPerformanceDiagnostics({
    clientKind: clientPlatform(), clientVersion: buildInfo.version, browser: navigator.userAgent,
  })
}

// Web must render its shell even when the Gateway/runtime is temporarily unavailable.
if (isWebClient()) {
  renderApp()
  void initializeClientRuntime().then(initializePerformanceDiagnostics).catch(error => console.error('WEB_RUNTIME_INIT_ERROR', error))
} else {
  void initializeClientRuntime().catch(() => undefined).finally(() => {
    renderApp()
    void initializePerformanceDiagnostics().catch(() => undefined)
  })
}
