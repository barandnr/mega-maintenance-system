import { isPilotTerminal, type PilotTerminal } from './terminals'

export interface FillingIsland {
  readonly id: string
  readonly displayName: string
}

export interface FillingIslandResponse {
  readonly terminal: PilotTerminal
  readonly islands: readonly FillingIsland[]
}

export async function readFillingIslands(terminalId: string, islandId: string | undefined, signal: AbortSignal):
  Promise<FillingIslandResponse | null> {
  const endpoint = `/api/terminals/${terminalId}/filling-islands`
  const response = await fetch(islandId ? `${endpoint}/${islandId}` : endpoint, { cache: 'no-store', signal })
  if (response.status === 404) return null
  if (!response.ok) throw new Error('Filling island request failed')

  const body: unknown = await response.json()
  if (body === null || typeof body !== 'object' || !('terminal' in body) || !isPilotTerminal(body.terminal) ||
      body.terminal.id.toLowerCase() !== terminalId || !('islands' in body) ||
      !Array.isArray(body.islands) || !body.islands.every(isPilotTerminal) ||
      (islandId && (body.islands.length !== 1 || body.islands[0]?.id.toLowerCase() !== islandId))) {
    throw new Error('Invalid filling island response')
  }
  return { terminal: body.terminal, islands: body.islands }
}
