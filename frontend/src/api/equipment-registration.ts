import { requestAntiforgeryToken } from './auth'
import { isPilotTerminal, isTerminalId, type PilotTerminal } from './terminals'

export interface RegistrationLocation {
  readonly terminal: PilotTerminal
  readonly location: PilotTerminal
}

export type SerialNumberPresence = 'Unknown' | 'Provided' | 'Absent'

interface EquipmentRegistration {
  displayName: string
  manufacturer: string | null
  model: string | null
  serialNumber: string | null
  serialNumberPresence: SerialNumberPresence
}

export class EquipmentRegistrationError extends Error {
  constructor(readonly status: number) {
    super(`Equipment registration failed (${status})`)
  }
}

function isRegistrationLocation(value: unknown): value is RegistrationLocation {
  return value !== null && typeof value === 'object' && 'terminal' in value && 'location' in value &&
    isPilotTerminal(value.terminal) && isPilotTerminal(value.location)
}

export async function readRegistrationLocations(signal: AbortSignal): Promise<readonly RegistrationLocation[]> {
  const response = await fetch('/api/equipment-registration/locations', { cache: 'no-store', signal })
  if (response.status === 404) return []
  if (!response.ok) throw new Error('Registration locations request failed')

  const locations: unknown = await response.json()
  if (!Array.isArray(locations) || !locations.every(isRegistrationLocation)) {
    throw new Error('Invalid registration locations response')
  }
  return locations
}

function hex(bytes: Uint8Array) {
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('').toUpperCase()
}

export async function registerEquipment(accountId: string, scope: RegistrationLocation,
  values: EquipmentRegistration, signal: AbortSignal): Promise<{ assetId: string; installationId: string }> {
  const terminal = scope.terminal.id.toLowerCase()
  const location = scope.location.id.toLowerCase()
  const body = JSON.stringify(values)
  const bytes = new TextEncoder().encode(body)
  if (bytes.length > 4096) throw new EquipmentRegistrationError(400)

  // Persist the key for an uncertain outcome, including a reload in this tab. Never store form values.
  const digest = hex(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes)))
  const attempt = `mega-pilot-equipment-attempt:${accountId}:${terminal}:${location}:${digest}`
  const prefix = `v1:personnel.asset.create-and-install:${terminal.replaceAll('-', '')}:${location.replaceAll('-', '')}:`
  const savedKey = sessionStorage.getItem(attempt)
  const key = savedKey ?? prefix + hex(crypto.getRandomValues(new Uint8Array(32)))
  sessionStorage.setItem(attempt, key)

  const token = await requestAntiforgeryToken(signal)
  const response = await fetch(`/api/terminals/${terminal}/locations/${location}/equipment`, {
    method: 'POST',
    cache: 'no-store',
    headers: {
      'Content-Type': 'application/json',
      'X-CSRF-TOKEN': token,
      'Idempotency-Key': key,
    },
    body,
    signal,
  })
  if (!response.ok) throw new EquipmentRegistrationError(response.status)

  const { assetId, installationId } = await response.json()
  if (!isTerminalId(assetId) || !isTerminalId(installationId)) {
    throw new Error('Invalid equipment registration result')
  }
  sessionStorage.removeItem(attempt)
  return { assetId: assetId.toLowerCase(), installationId: installationId.toLowerCase() }
}
