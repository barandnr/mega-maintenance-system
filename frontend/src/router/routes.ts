import { isTerminalId } from '@/api/terminals'
import {
  DEMO_TERMINALS,
  type DemoTerminalSummary,
} from '@/terminals/demo-terminals'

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
  | { kind: 'island'; terminal: DemoTerminalSummary }
  | { kind: 'equipment-unavailable' }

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

export function resolvePilotEquipmentRoute(pathname: string) {
  if (!isTerminalSubpath(pathname)) return null
  const [terminalId, section, id, childSection, childId, ...extra] = pathname.slice(terminalPrefix.length).split('/')
  if (!isTerminalId(terminalId) || extra.length) return null
  if (section === equipmentSegment && childSection === undefined && (id === undefined || isTerminalId(id))) {
    return { terminalId: terminalId.toLowerCase(), assetId: id?.toLowerCase() }
  }
  if (section === fillingIslandSegment && isTerminalId(id) && childSection === equipmentSegment &&
      (childId === undefined || isTerminalId(childId))) {
    return { terminalId: terminalId.toLowerCase(), islandId: id.toLowerCase(), assetId: childId?.toLowerCase() }
  }
  return null
}

export function resolveTerminalSubroute(pathname: TerminalSubpath): TerminalSubroute {
  const segments = pathname.slice(terminalPrefix.length).split('/')
  const [terminalId, section, id, subsection] = segments
  const terminal = DEMO_TERMINALS.find(({ id }) => id === terminalId)

  if (segments.length === 1) return { kind: 'terminal', terminal }
  if ((section === equipmentSegment && segments.length <= 3) ||
      (section === fillingIslandSegment && subsection === equipmentSegment && segments.length <= 5)) {
    return { kind: 'equipment-unavailable' }
  }
  if (terminal && section === fillingIslandSegment && subsection === undefined) {
    if (id === undefined) return { kind: 'islands', terminal }
    return { kind: 'island', terminal }
  }
  return { kind: 'terminal', terminal: undefined }
}

function getTerminalSubrouteTitle(route: TerminalSubroute): string {
  switch (route.kind) {
    case 'terminal':
      return route.terminal?.name ?? 'Terminal bulunamadı'
    case 'islands':
    case 'island':
      return 'Dolum adası bulunamadı'
    case 'equipment-unavailable':
      return 'Ekipman bulunamadı'
  }
}

export function getRouteTitle(pathname: string): string {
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
        return getTerminalSubrouteTitle(resolveTerminalSubroute(pathname))
      }
      return 'Sayfa bulunamadı'
  }
}
