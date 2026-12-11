import type { AppRouteHref, TerminalRoutePath } from '@/router/routes'
import { islandPathWithFilters } from './terminal-filters'

export function parseEquipmentPlacement(value: string | null) {
  return value === 'island' || value === 'terminal' ? value : ''
}

export function readEquipmentFilters(search: string) {
  const params = new URLSearchParams(search)
  return { query: params.get('ekipman') ?? '', placement: parseEquipmentPlacement(params.get('konum')) }
}

export function equipmentPathWithFilters(path: TerminalRoutePath, search: string,
  { query, placement } = readEquipmentFilters(search)): AppRouteHref {
  const parent = islandPathWithFilters(path, search)
  const params = new URLSearchParams(parent.slice(path.length))
  if (query) params.set('ekipman', query)
  if (placement) params.set('konum', placement)
  return params.size ? `${path}?${params}` : path
}
