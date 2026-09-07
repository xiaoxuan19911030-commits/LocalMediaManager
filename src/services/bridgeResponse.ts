export async function readSuccessfulJson<T>(response: Response): Promise<T> {
  const body = await response.text()
  if (!body.trim()) return undefined as T
  return JSON.parse(body) as T
}
