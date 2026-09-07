export function shouldShowRemoteRecovery(
  canConfigureRuntime: boolean,
  runtime: { serverMode?: string } | undefined,
  error: string,
) {
  return canConfigureRuntime && runtime?.serverMode === 'Remote' && error.trim().length > 0
}
