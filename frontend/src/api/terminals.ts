export interface PilotTerminal {
  readonly id: string
  readonly displayName: string
}

export function isTerminalId(value: unknown): value is string {
  return typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
}

export function isPilotTerminal(value: unknown): value is PilotTerminal {
  return typeof value === 'object' && value !== null && 'id' in value && isTerminalId(value.id) &&
    'displayName' in value && typeof value.displayName === 'string' && value.displayName.trim() !== ''
}

export async function readTerminals(signal: AbortSignal): Promise<readonly PilotTerminal[]> {
  const response = await fetch('/api/terminals', { cache: 'no-store', signal })
  if (!response.ok) throw new Error('Terminal request failed')
  const body: unknown = await response.json()
  if (!Array.isArray(body) || !body.every(isPilotTerminal)) throw new Error('Invalid terminal list')
  return body
}
