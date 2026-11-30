import type { DemoTerminalSummary } from './demo-terminals'

type DemoEquipmentPlacement =
  | { readonly kind: 'island'; readonly islandId: string }
  | { readonly kind: 'unassigned' }
  | { readonly kind: 'unknown' }

export interface DemoEquipmentEntry {
  readonly device: { readonly id: string; readonly name: string }
  readonly terminalId: string
  readonly placement: DemoEquipmentPlacement
}

interface DemoEquipmentGroup {
  readonly terminalId: string
  readonly placement: DemoEquipmentPlacement
  readonly ids: readonly string[]
}

// IDs are fixed independently of their grouping in this synthetic inventory.
const groups: readonly DemoEquipmentGroup[] = [
  { terminalId: 'term-marmara', placement: { kind: 'island', islandId: 'marmara-ada-01' }, ids: ['eq-001', 'eq-002', 'eq-003', 'eq-004'] },
  { terminalId: 'term-marmara', placement: { kind: 'island', islandId: 'marmara-ada-02' }, ids: ['eq-005', 'eq-006', 'eq-007', 'eq-008'] },
  { terminalId: 'term-marmara', placement: { kind: 'island', islandId: 'marmara-ada-03' }, ids: ['eq-009', 'eq-010', 'eq-011'] },
  { terminalId: 'term-marmara', placement: { kind: 'island', islandId: 'marmara-ada-04' }, ids: ['eq-012', 'eq-013', 'eq-014'] },
  { terminalId: 'term-marmara', placement: { kind: 'island', islandId: 'marmara-ada-05' }, ids: ['eq-015', 'eq-016', 'eq-017'] },
  { terminalId: 'term-marmara', placement: { kind: 'island', islandId: 'marmara-ada-06' }, ids: ['eq-018', 'eq-019', 'eq-020'] },
  { terminalId: 'term-marmara', placement: { kind: 'unassigned' }, ids: ['eq-021'] },
  { terminalId: 'term-marmara', placement: { kind: 'unknown' }, ids: ['eq-022'] },

  { terminalId: 'term-ege', placement: { kind: 'island', islandId: 'ege-ada-01' }, ids: ['eq-023', 'eq-024', 'eq-025', 'eq-026'] },
  { terminalId: 'term-ege', placement: { kind: 'island', islandId: 'ege-ada-02' }, ids: ['eq-027', 'eq-028', 'eq-029'] },
  { terminalId: 'term-ege', placement: { kind: 'island', islandId: 'ege-ada-03' }, ids: ['eq-030', 'eq-031', 'eq-032'] },
  { terminalId: 'term-ege', placement: { kind: 'island', islandId: 'ege-ada-04' }, ids: ['eq-033', 'eq-034', 'eq-035'] },
  { terminalId: 'term-ege', placement: { kind: 'island', islandId: 'ege-ada-05' }, ids: ['eq-036', 'eq-037', 'eq-038'] },
  { terminalId: 'term-ege', placement: { kind: 'unassigned' }, ids: ['eq-039'] },
  { terminalId: 'term-ege', placement: { kind: 'unknown' }, ids: ['eq-040'] },

  { terminalId: 'term-karadeniz', placement: { kind: 'island', islandId: 'karadeniz-ada-01' }, ids: ['eq-041', 'eq-042', 'eq-043'] },
  { terminalId: 'term-karadeniz', placement: { kind: 'island', islandId: 'karadeniz-ada-02' }, ids: ['eq-044', 'eq-045', 'eq-046'] },
  { terminalId: 'term-karadeniz', placement: { kind: 'island', islandId: 'karadeniz-ada-03' }, ids: ['eq-047', 'eq-048', 'eq-049'] },
  { terminalId: 'term-karadeniz', placement: { kind: 'island', islandId: 'karadeniz-ada-04' }, ids: ['eq-050', 'eq-051', 'eq-052'] },
  { terminalId: 'term-karadeniz', placement: { kind: 'unassigned' }, ids: ['eq-053'] },
  { terminalId: 'term-karadeniz', placement: { kind: 'unknown' }, ids: ['eq-054'] },

  { terminalId: 'term-anadolu', placement: { kind: 'island', islandId: 'anadolu-ada-01' }, ids: ['eq-055', 'eq-056', 'eq-057'] },
  { terminalId: 'term-anadolu', placement: { kind: 'island', islandId: 'anadolu-ada-02' }, ids: ['eq-058', 'eq-059', 'eq-060'] },
  { terminalId: 'term-anadolu', placement: { kind: 'island', islandId: 'anadolu-ada-03' }, ids: ['eq-061', 'eq-062'] },
  { terminalId: 'term-anadolu', placement: { kind: 'unassigned' }, ids: ['eq-063'] },
  { terminalId: 'term-anadolu', placement: { kind: 'unknown' }, ids: ['eq-064'] },
]

export const DEMO_EQUIPMENT: readonly DemoEquipmentEntry[] = groups.flatMap(({ terminalId, placement, ids }) =>
  ids.map((id) => ({
    device: { id, name: `Örnek Ekipman ${id.slice(3)}` },
    terminalId,
    placement,
  })),
)

export function getDemoEquipment(terminalId: string, islandId?: string): readonly DemoEquipmentEntry[] {
  return DEMO_EQUIPMENT.filter((entry) =>
    entry.terminalId === terminalId &&
    (islandId === undefined || (entry.placement.kind === 'island' && entry.placement.islandId === islandId)),
  )
}

export function getEquipmentPlacementLabel(placement: DemoEquipmentPlacement, terminal: DemoTerminalSummary): string {
  switch (placement.kind) {
    case 'island':
      return terminal.islands.find(({ id }) => id === placement.islandId)?.name ?? 'Kurulum konumu bilinmiyor'
    case 'unassigned':
      return 'Ada ataması yok'
    case 'unknown':
      return 'Kurulum konumu bilinmiyor'
  }
}
