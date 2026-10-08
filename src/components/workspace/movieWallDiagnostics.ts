export function movieWallDiagnostic(event: string, fields: Record<string, unknown> = {}) {
  console.info('[MovieWallDiagnostic]', {
    timestamp: new Date().toISOString(),
    event,
    route: window.location.hash,
    ...fields,
  })
}

export function movieWallDiagnosticError(error: unknown) {
  const value = error as { message?: unknown; stack?: unknown }
  return { message: String(value?.message ?? error), stack: String(value?.stack ?? '') }
}
