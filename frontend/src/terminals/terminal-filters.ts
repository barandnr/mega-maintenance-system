import { ROUTES, type AppRouteHref, type TerminalRoutePath } from '@/router/routes'
import { DEMO_TERMINAL_STATUS_LABELS, type DemoTerminalStatus } from './demo-terminals'

interface TerminalFilters {
  query: string
  status: DemoTerminalStatus | ''
}

export function parseTerminalStatus(value: string): TerminalFilters['status'] {
  return Object.hasOwn(DEMO_TERMINAL_STATUS_LABELS, value) ? (value as DemoTerminalStatus) : ''
}

export function readTerminalFilters(search: string): TerminalFilters {
  const params = new URLSearchParams(search)
  return {
    query: params.get('q') ?? '',
    status: parseTerminalStatus(params.get('durum') ?? ''),
  }
}

export function terminalPathWithFilters(path: TerminalRoutePath, { query, status }: TerminalFilters): AppRouteHref {
  const params = new URLSearchParams()
  if (query) params.set('q', query)
  if (status) params.set('durum', status)
  const search = params.toString()
  return search ? `${path}?${search}` : path
}

export function terminalListHref(search: string): AppRouteHref {
  return terminalPathWithFilters(ROUTES.terminals, readTerminalFilters(search))
}
