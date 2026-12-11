import { isPilotTerminal, type PilotTerminal } from './terminals'

export interface EquipmentRecord {
  readonly id: string
  readonly displayName: string
  readonly manufacturer: string | null
  readonly model: string | null
  readonly serialNumber: string | null
  readonly location: PilotTerminal & { readonly isFillingIsland: boolean }
}

export interface EquipmentResponse {
  readonly terminal: PilotTerminal
  readonly island: PilotTerminal | null
  readonly equipment: readonly EquipmentRecord[]
}

function nullableText(value: unknown): value is string | null {
  return value === null || typeof value === 'string'
}

function isEquipment(value: unknown): value is EquipmentRecord {
  return isPilotTerminal(value) && 'manufacturer' in value && nullableText(value.manufacturer) &&
    'model' in value && nullableText(value.model) && 'serialNumber' in value && nullableText(value.serialNumber) &&
    'location' in value && isPilotTerminal(value.location) && 'isFillingIsland' in value.location &&
    typeof value.location.isFillingIsland === 'boolean'
}

export async function readEquipment(terminalId: string, islandId: string | undefined, assetId: string | undefined,
  signal: AbortSignal): Promise<EquipmentResponse | null> {
  const scope = islandId ? `/filling-islands/${islandId}` : ''
  const detail = assetId ? `/${assetId}` : ''
  const response = await fetch(`/api/terminals/${terminalId}${scope}/equipment${detail}`, { cache: 'no-store', signal })
  if (response.status === 404) return null
  if (!response.ok) throw new Error('Equipment request failed')

  const body: unknown = await response.json()
  if (body === null || typeof body !== 'object' || !('terminal' in body) || !isPilotTerminal(body.terminal) ||
      body.terminal.id.toLowerCase() !== terminalId || !('island' in body) ||
      !('equipment' in body) || !Array.isArray(body.equipment) || !body.equipment.every(isEquipment)) {
    throw new Error('Invalid equipment response')
  }
  const island = body.island
  if ((islandId ? !isPilotTerminal(island) || island.id.toLowerCase() !== islandId : island !== null) ||
      (islandId && !body.equipment.every((asset) => asset.location.id.toLowerCase() === islandId && asset.location.isFillingIsland)) ||
      (assetId && (body.equipment.length !== 1 || body.equipment[0]?.id.toLowerCase() !== assetId))) {
    throw new Error('Invalid equipment scope')
  }
  return { terminal: body.terminal, island: isPilotTerminal(island) ? island : null, equipment: body.equipment }
}
