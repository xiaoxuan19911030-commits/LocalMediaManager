import type { TrimApp } from '@trimjs/web-app'

let trimAppPromise: Promise<TrimApp> | undefined
const FNOS_NATIVE_TIMEOUT_MS = 4000

async function getTrimApp(): Promise<TrimApp> {
  if (!trimAppPromise) {
    trimAppPromise = import('@trimjs/web-app').then(({ TrimApp: TrimAppCtor }) => new TrimAppCtor())
  }
  return trimAppPromise
}

function withTimeout<T>(operation: Promise<T>, timeoutMs: number): Promise<T> {
  let timer: number | undefined
  return Promise.race([
    operation,
    new Promise<T>((_, reject) => {
      timer = window.setTimeout(() => reject(new Error('fnos native player timeout')), timeoutMs)
    }),
  ]).finally(() => {
    if (timer !== undefined) window.clearTimeout(timer)
  })
}

export function isFnosMobileApp(): boolean {
  if (typeof window === 'undefined' || typeof navigator === 'undefined') return false
  const win = window as Window & { flutter_inappwebview?: unknown }
  return /FNAppVer\/|FNOS\//i.test(navigator.userAgent) || Boolean(win.flutter_inappwebview)
}

export function isFnosIframeHost(): boolean {
  if (typeof window === 'undefined') return false
  return window.parent !== window && !isFnosMobileApp()
}

export async function tryOpenInFnosNativePlayer(hostPath?: string): Promise<boolean> {
  if (!hostPath || typeof window === 'undefined') return false
  try {
    const app = await getTrimApp()
    await withTimeout(app.ready(), 3500)
    if (app.isStandaloneWeb) return false
    await withTimeout(app.openFile(hostPath), FNOS_NATIVE_TIMEOUT_MS)
    return true
  } catch {
    return false
  }
}
