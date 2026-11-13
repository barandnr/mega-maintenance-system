export type HealthResult = 'healthy' | 'unreachable' | 'unexpected'

export async function checkHealth(signal: AbortSignal): Promise<HealthResult> {
  let response: Response
  try {
    response = await fetch('/api/health', {
      method: 'GET',
      cache: 'no-store',
      headers: { Accept: 'application/json' },
      signal,
    })
  } catch (error) {
    if (signal.aborted) throw error
    return 'unreachable'
  }

  if (!response.ok) return 'unreachable'
  if (
    response.headers.get('content-type')?.split(';')[0]?.trim().toLowerCase() !== 'application/json'
  ) {
    return 'unexpected'
  }

  try {
    const body: unknown = await response.json()
    if (
      typeof body === 'object' &&
      body !== null &&
      'status' in body &&
      body.status === 'healthy'
    ) {
      return 'healthy'
    }
  } catch (error) {
    if (signal.aborted) throw error
  }
  return 'unexpected'
}
