import { requestAntiforgeryToken } from './auth'
import { isPilotTerminal, type PilotTerminal } from './terminals'

export type SerialNumberPresence = 'Unknown' | 'Provided' | 'Absent'

export interface EquipmentMetadata {
  readonly displayName: string
  readonly manufacturer: string | null
  readonly model: string | null
  readonly serialNumber: string | null
  readonly serialNumberPresence: SerialNumberPresence
}

export interface EquipmentRecord extends Omit<EquipmentMetadata, 'serialNumberPresence'> {
  readonly id: string
  readonly location: PilotTerminal & { readonly isFillingIsland: boolean }
  readonly revision?: number
  readonly canEdit?: boolean
  readonly serialNumberPresence?: SerialNumberPresence
}

export interface EquipmentResponse {
  readonly terminal: PilotTerminal
  readonly island: PilotTerminal | null
  readonly equipment: readonly EquipmentRecord[]
}

export type RevisableEquipment = EquipmentRecord & { revision: number; serialNumberPresence: SerialNumberPresence }

export function canReviseEquipment(asset: EquipmentRecord): asset is RevisableEquipment {
  return asset.canEdit === true && typeof asset.revision === 'number' &&
    Number.isSafeInteger(asset.revision) && asset.revision >= 0 &&
    (asset.serialNumberPresence === 'Unknown' || asset.serialNumberPresence === 'Provided' ||
      asset.serialNumberPresence === 'Absent')
}

export class EquipmentRevisionError extends Error {
  constructor(readonly status: number) {
    super(`Equipment revision failed (${status})`)
  }
}

export async function reviseEquipment(terminalId: string, assetId: string, expectedRevision: number,
  values: EquipmentMetadata, signal: AbortSignal): Promise<void> {
  const requestToken = await requestAntiforgeryToken(signal)
  const response = await fetch(`/api/terminals/${terminalId}/equipment/${assetId}/revision`, {
    method: 'PUT',
    cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': requestToken },
    body: JSON.stringify({ expectedRevision, ...values }),
    signal,
  })
  if (response.status !== 204) throw new EquipmentRevisionError(response.status)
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
