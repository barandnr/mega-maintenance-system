import { equipmentDetailPath, resolveTerminalSubroute } from '@/router/routes'
import { DEMO_EQUIPMENT, getDemoEquipment } from './demo-equipment'
import { DEMO_TERMINALS } from './demo-terminals'

it('preserves 64 unique device identities, terminal totals, and 56 assigned devices across all 18 islands', () => {
  expect(DEMO_EQUIPMENT).toHaveLength(64)
  expect(new Set(DEMO_EQUIPMENT.map(({ device }) => device.id)).size).toBe(64)
  expect(DEMO_TERMINALS.map(({ id }) => getDemoEquipment(id).length)).toEqual([22, 18, 14, 10])

  const islandLists = DEMO_TERMINALS.flatMap(({ id, islands }) =>
    islands.map((island) => getDemoEquipment(id, island.id)),
  )
  expect(islandLists).toHaveLength(18)
  expect(islandLists.every((list) => list.length > 0)).toBe(true)
  const islandEquipment = islandLists.flat()
  expect(islandEquipment).toHaveLength(56)
  expect(new Set(islandEquipment.map(({ device }) => device.id)).size).toBe(56)

  const unassigned = DEMO_EQUIPMENT.filter(({ placement }) => placement.kind === 'unassigned')
  const unknown = DEMO_EQUIPMENT.filter(({ placement }) => placement.kind === 'unknown')
  expect(unassigned).toHaveLength(4)
  expect(unknown).toHaveLength(4)
  for (const { device, placement } of [...unassigned, ...unknown]) {
    expect(placement).not.toHaveProperty('islandId')
    expect(islandEquipment.some((entry) => entry.device.id === device.id)).toBe(false)
  }
})

it('resolves every device under its terminal and each installed device under exactly its own island', () => {
  for (const record of DEMO_EQUIPMENT) {
    const { device, terminalId, placement } = record
    expect(resolveTerminalSubroute(equipmentDetailPath(terminalId, device.id)))
      .toMatchObject({ kind: 'equipment-detail', equipment: record })
    if (placement.kind === 'island') {
      expect(resolveTerminalSubroute(equipmentDetailPath(terminalId, device.id, placement.islandId)))
        .toMatchObject({ kind: 'equipment-detail', equipment: record })
    }
  }
})
