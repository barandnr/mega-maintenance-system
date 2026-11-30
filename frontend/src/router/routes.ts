import { DEMO_TERMINALS } from '@/terminals/demo-terminals'

export const ROUTES = {
  dashboard: '/',
  login: '/giris',
  terminals: '/terminaller',
  systemHealth: '/sistem-durumu',
} as const

const terminalDetailsPrefix = `${ROUTES.terminals}/` as const

type TerminalDetailPath = `${typeof terminalDetailsPrefix}${string}`

export type TerminalRoutePath = typeof ROUTES.terminals | TerminalDetailPath
export type AppRoutePath = (typeof ROUTES)[keyof typeof ROUTES] | TerminalDetailPath
export type AppRouteHref = AppRoutePath | `${TerminalRoutePath}?${string}`

export function terminalDetailPath(id: string): TerminalDetailPath {
  return `${terminalDetailsPrefix}${id}`
}

export function isTerminalDetailPath(pathname: string): pathname is TerminalDetailPath {
  return pathname.startsWith(terminalDetailsPrefix)
}

export function findDemoTerminalForPath(pathname: TerminalDetailPath) {
  const id = pathname.slice(terminalDetailsPrefix.length)
  return DEMO_TERMINALS.find((terminal) => terminal.id === id)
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
      if (isTerminalDetailPath(pathname)) {
        return findDemoTerminalForPath(pathname)?.name ?? 'Terminal bulunamadı'
      }
      return 'Sayfa bulunamadı'
  }
}
