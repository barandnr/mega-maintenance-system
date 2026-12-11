import { isTerminalId } from '@/api/terminals'
import {
  DEMO_TERMINALS,
  type DemoFillingIsland,
  type DemoTerminalSummary,
} from '@/terminals/demo-terminals'
import { getDemoEquipment, type DemoEquipmentEntry } from '@/terminals/demo-equipment'

export const ROUTES = {
  dashboard: '/',
  login: '/giris',
  terminals: '/terminaller',
  systemHealth: '/sistem-durumu',
} as const

const terminalPrefix = `${ROUTES.terminals}/` as const
const fillingIslandSegment = 'dolum-adalari'
const equipmentSegment = 'ekipmanlar'

export type TerminalSubpath = `${typeof terminalPrefix}${string}`

export type TerminalRoutePath = typeof ROUTES.terminals | TerminalSubpath
export type AppRoutePath = (typeof ROUTES)[keyof typeof ROUTES] | TerminalSubpath
export type AppRouteHref = AppRoutePath | `${TerminalRoutePath}?${string}`

type TerminalSubroute =
  | { kind: 'terminal'; terminal: DemoTerminalSummary | undefined }
  | { kind: 'islands'; terminal: DemoTerminalSummary }
  | { kind: 'island'; terminal: DemoTerminalSummary; island: DemoFillingIsland | undefined }
  | EquipmentSubroute

type EquipmentSubroute =
  | { kind: 'equipment-list'; terminal: DemoTerminalSummary; island: DemoFillingIsland | undefined }
  | {
      kind: 'equipment-detail'
      terminal: DemoTerminalSummary
      island: DemoFillingIsland | undefined
      equipment: DemoEquipmentEntry | undefined
    }

export function terminalDetailPath(id: string): TerminalSubpath {
  return `${terminalPrefix}${id}`
}

export function fillingIslandListPath(terminalId: string): TerminalSubpath {
  return `${terminalDetailPath(terminalId)}/${fillingIslandSegment}`
}

export function fillingIslandDetailPath(terminalId: string, islandId: string): TerminalSubpath {
  return `${fillingIslandListPath(terminalId)}/${islandId}`
}

export function equipmentListPath(terminalId: string, islandId?: string): TerminalSubpath {
  const parent = islandId === undefined
    ? terminalDetailPath(terminalId)
    : fillingIslandDetailPath(terminalId, islandId)
  return `${parent}/${equipmentSegment}`
}

export function equipmentDetailPath(terminalId: string, equipmentId: string, islandId?: string): TerminalSubpath {
  return `${equipmentListPath(terminalId, islandId)}/${equipmentId}`
}

export function isTerminalSubpath(pathname: string): pathname is TerminalSubpath {
  return pathname.startsWith(terminalPrefix)
}

export function resolvePilotFillingIslandRoute(pathname: string) {
  if (!isTerminalSubpath(pathname)) return null
  const [terminalId, section, islandId, ...extra] = pathname.slice(terminalPrefix.length).split('/')
  if (!isTerminalId(terminalId) || section !== fillingIslandSegment || extra.length ||
      (islandId !== undefined && !isTerminalId(islandId))) return null
  return { terminalId: terminalId.toLowerCase(), islandId: islandId?.toLowerCase() }
}

export function resolveTerminalSubroute(pathname: TerminalSubpath): TerminalSubroute {
  const segments = pathname.slice(terminalPrefix.length).split('/')
  const [terminalId, section, id, subsection, equipmentId] = segments
  const terminal = DEMO_TERMINALS.find(({ id }) => id === terminalId)

  if (segments.length === 1) return { kind: 'terminal', terminal }
  if (!terminal) return { kind: 'terminal', terminal: undefined }
  if (section === equipmentSegment && segments.length <= 3) {
    return resolveEquipmentSubroute(terminal, undefined, id)
  }
  if (section === fillingIslandSegment && (subsection === undefined || subsection === equipmentSegment) &&
      segments.length <= 5) {
    if (id === undefined) return { kind: 'islands', terminal }
    const island = terminal.islands.find((candidate) => candidate.id === id)
    if (subsection === undefined || island === undefined) return { kind: 'island', terminal, island }
    return resolveEquipmentSubroute(terminal, island, equipmentId)
  }
  return { kind: 'terminal', terminal: undefined }
}

function resolveEquipmentSubroute(
  terminal: DemoTerminalSummary,
  island: DemoFillingIsland | undefined,
  equipmentId: string | undefined,
): EquipmentSubroute {
  if (equipmentId === undefined) return { kind: 'equipment-list', terminal, island }
  const equipment = getDemoEquipment(terminal.id, island?.id).find(({ device }) => device.id === equipmentId)
  return { kind: 'equipment-detail', terminal, island, equipment }
}

function equipmentTitle(title: string, route: EquipmentSubroute, includeTerminal: boolean): string {
  if (!includeTerminal) return title
  const { island, terminal } = route
  return island ? `${title} · ${island.name} · ${terminal.name}` : `${title} · ${terminal.name}`
}

function getTerminalSubrouteTitle(route: TerminalSubroute, includeTerminal: boolean): string {
  switch (route.kind) {
    case 'terminal':
      return route.terminal?.name ?? 'Terminal bulunamadı'
    case 'islands':
    case 'island':
      return 'Dolum adası bulunamadı'
    case 'equipment-list':
      return equipmentTitle('Ekipmanlar', route, includeTerminal)
    case 'equipment-detail':
      if (!route.equipment) return 'Ekipman bulunamadı'
      return equipmentTitle(route.equipment.device.name, route, includeTerminal)
  }
}

export function getRouteTitle(pathname: string, { includeTerminal = false } = {}): string {
  switch (pathname) {
    case ROUTES.dashboard:
      return 'Ana Panel'
    case ROUTES.login:
      return 'Giriş'
    case ROUTES.terminals:
      return 'Terminaller'
    case ROUTES.systemHealth:
      return 'Sistem Durumu'
    default:
      if (isTerminalSubpath(pathname)) {
        return getTerminalSubrouteTitle(resolveTerminalSubroute(pathname), includeTerminal)
      }
      return 'Sayfa bulunamadı'
  }
}
