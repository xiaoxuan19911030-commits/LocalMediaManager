import React from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router'
import { router } from '@/app/router'
import { LmmThemeProvider } from '@/themes/ThemeContext'
import { BrandSplash } from '@/components/BrandSplash'
import { initializeClientRuntime } from '@/services/bridge'
import { isWebClient } from '@/services/clientPlatform'
import './styles.css'

const root = document.getElementById('root')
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

const renderApp = () => createRoot(root).render(
  <React.StrictMode>
    <BootErrorBoundary>
      <LmmThemeProvider>
        <BrandSplash />
        <RouterProvider router={router} />
      </LmmThemeProvider>
    </BootErrorBoundary>
  </React.StrictMode>,
)

// Web must render its shell even when the Gateway/runtime is temporarily unavailable.
if (isWebClient()) {
  renderApp()
  void initializeClientRuntime().catch(error => console.error('WEB_RUNTIME_INIT_ERROR', error))
} else {
  void initializeClientRuntime().finally(renderApp)
}
