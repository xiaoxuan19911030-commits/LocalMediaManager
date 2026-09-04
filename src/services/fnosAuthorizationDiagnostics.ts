import { webServerOrigin } from '@/services/clientPlatform'

export interface FnosAuthorizationPathDiagnostic {
  path: string
  exists: boolean
  canEnter: boolean
  canList: boolean
  sampleFile: string | null
  canReadSampleFile: boolean | null
}

export interface FnosAuthorizationDiagnostics {
  schemaVersion: number
  diagnosticsOrigin: 'fnos-package-lifecycle'
  lifecycle: string
  generatedAt: string
  environment: { trimDataAccessiblePaths: string }
  process: {
    actualUsername: string
    actualUid: number | null
    actualGid: number | null
    trimUsername: string
    trimUid: number | null
    trimGid: number | null
    trimRunUsername: string
    trimRunUid: number | null
    trimRunGid: number | null
  }
  paths: FnosAuthorizationPathDiagnostic[]
}

export async function readFnosAuthorizationDiagnostics(): Promise<FnosAuthorizationDiagnostics> {
  const response = await fetch(`${webServerOrigin()}/authorization-diagnostics.json?t=${Date.now()}`, { cache: 'no-store' })
  if (!response.ok) {
    if (response.status === 404) throw new Error('尚无 fnOS 授权目录诊断结果。')
    throw new Error(`读取 fnOS 授权目录诊断失败（HTTP ${response.status}）。`)
  }
  const result = await response.json() as FnosAuthorizationDiagnostics
  if (result.diagnosticsOrigin !== 'fnos-package-lifecycle' || !Array.isArray(result.paths)) {
    throw new Error('fnOS 授权目录诊断结果格式无效。')
  }
  return result
}
