import {
  DEMO_TERMINALS,
  type DemoFillingIsland,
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

export type TerminalSubpath = `${typeof terminalPrefix}${string}`

export type TerminalRoutePath = typeof ROUTES.terminals | TerminalSubpath
export type AppRoutePath = (typeof ROUTES)[keyof typeof ROUTES] | TerminalSubpath
export type AppRouteHref = AppRoutePath | `${TerminalRoutePath}?${string}`

type TerminalSubroute =
  | { kind: 'terminal'; terminal: DemoTerminalSummary | undefined }
  | { kind: 'islands'; terminal: DemoTerminalSummary }
  | { kind: 'island'; terminal: DemoTerminalSummary; island: DemoFillingIsland | undefined }

export function terminalDetailPath(id: string): TerminalSubpath {
  return `${terminalPrefix}${id}`
}

export function fillingIslandListPath(terminalId: string): TerminalSubpath {
  return `${terminalDetailPath(terminalId)}/${fillingIslandSegment}`
}

export function fillingIslandDetailPath(terminalId: string, islandId: string): TerminalSubpath {
  return `${fillingIslandListPath(terminalId)}/${islandId}`
}

export function isTerminalSubpath(pathname: string): pathname is TerminalSubpath {
  return pathname.startsWith(terminalPrefix)
}

export function resolveTerminalSubroute(pathname: TerminalSubpath): TerminalSubroute {
  const segments = pathname.slice(terminalPrefix.length).split('/')
  const [terminalId, section, islandId] = segments
  const terminal = DEMO_TERMINALS.find(({ id }) => id === terminalId)

  if (segments.length === 1) return { kind: 'terminal', terminal }
  if (!terminal || section !== fillingIslandSegment || segments.length > 3) {
    return { kind: 'terminal', terminal: undefined }
  }
  if (islandId === undefined) return { kind: 'islands', terminal }

  const island = terminal.islands.find(({ id }) => id === islandId)
  return { kind: 'island', terminal, island }
}

function getTerminalSubrouteTitle(route: TerminalSubroute, includeTerminal: boolean): string {
  switch (route.kind) {
    case 'terminal':
      return route.terminal?.name ?? 'Terminal bulunamadı'
    case 'islands':
      return includeTerminal ? `Dolum Adaları · ${route.terminal.name}` : 'Dolum Adaları'
    case 'island':
      if (!route.island) return 'Dolum adası bulunamadı'
      return includeTerminal ? `${route.island.name} · ${route.terminal.name}` : route.island.name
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
