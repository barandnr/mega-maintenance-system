import { useRef } from 'react'
import { ArrowRight, HardDrive, Search } from 'lucide-react'
import type { EquipmentResponse } from '@/api/equipment'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentDetailPath, equipmentListPath } from '@/router/routes'
import { equipmentPathWithFilters, parseEquipmentPlacement, readEquipmentFilters } from './equipment-filters'

function normalize(value: string) {
  return value.normalize('NFC').toLocaleLowerCase('tr-TR')
}

export function EquipmentListPage({ terminal, island, equipment }: Readonly<EquipmentResponse>) {
  const { search, navigate } = useRouter()
  const filters = readEquipmentFilters(search)
  const input = useRef<HTMLInputElement>(null)
  const listPath = equipmentListPath(terminal.id, island?.id)
  const query = normalize(filters.query.trim())
  const matching = equipment.filter((asset) => {
    const searchable = [asset.displayName, asset.manufacturer, asset.model, asset.serialNumber, asset.location.displayName]
    return searchable.some((value) => value !== null && normalize(value).includes(query)) &&
      (!filters.placement || asset.location.isFillingIsland === (filters.placement === 'island'))
  })

  return (
    <>
      <section aria-label="Ekipman filtreleri" className="surface mb-5 grid gap-4 border-t-[3px] border-t-brand p-4 sm:grid-cols-2 sm:p-5">
        <div>
          <label htmlFor="equipment-search" className="mb-2 block text-sm font-semibold text-heading">Ekipman ara</label>
          <div className="relative">
            <Search size={16} className="pointer-events-none absolute left-3 top-3.5 text-muted-foreground" aria-hidden="true" />
            <input
              id="equipment-search"
              ref={input}
              type="search"
              className="min-h-11 w-full rounded-lg border bg-background pl-9 pr-3 text-sm text-heading"
              value={filters.query}
              onChange={(event) => navigate(equipmentPathWithFilters(listPath, search,
                { ...filters, query: event.currentTarget.value }), { replace: true })}
              placeholder="Ad, seri numarası veya konum"
            />
          </div>
        </div>
        <div>
          <label htmlFor="equipment-placement" className="mb-2 block text-sm font-semibold text-heading">Kurulum konumu</label>
          <select id="equipment-placement" className="min-h-11 w-full rounded-lg border bg-background px-3 text-sm text-heading"
            value={filters.placement} onChange={(event) => navigate(equipmentPathWithFilters(listPath, search,
              { ...filters, placement: parseEquipmentPlacement(event.currentTarget.value) }), { replace: true })}>
            <option value="">Tüm konumlar</option>
            <option value="island">Dolum adası</option>
            <option value="terminal">Diğer terminal konumu</option>
          </select>
        </div>
      </section>

      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <output htmlFor="equipment-search equipment-placement" className="text-sm font-medium text-muted-foreground">
          {matching.length} ekipman
        </output>
        {(filters.query || filters.placement) && (
          <Button type="button" variant="outline" onClick={() => {
            navigate(equipmentPathWithFilters(listPath, search, { query: '', placement: '' }), { replace: true })
            input.current?.focus()
          }}>Filtreleri temizle</Button>
        )}
      </div>
      {matching.length === 0 ? (
        <p className="surface mb-5 p-5 text-sm text-muted-foreground">
          {equipment.length ? 'Filtrelere uyan ekipman bulunamadı.' : 'Görüntüleyebileceğiniz ekipman bulunamadı.'}
        </p>
      ) : (
        <ul aria-label="Ekipman kayıtları" className="mb-5 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
          {matching.map((asset) => (
            <li key={asset.id} className="min-w-0">
              <RouteLink href={equipmentPathWithFilters(equipmentDetailPath(terminal.id, asset.id, island?.id), search)}
                aria-labelledby={'equipment-name-' + asset.id}
                className="surface group flex h-full items-center gap-3 p-4 transition-colors hover:border-brand/60">
                <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
                  <HardDrive size={18} aria-hidden="true" />
                </span>
                <div className="min-w-0 flex-1">
                  <h2 id={'equipment-name-' + asset.id} className="text-base font-semibold [overflow-wrap:anywhere] group-hover:underline">
                    {asset.displayName}
                  </h2>
                  <p className="mt-1 text-xs leading-5 text-muted-foreground [overflow-wrap:anywhere]">{asset.location.displayName}</p>
                </div>
                <ArrowRight size={16} className="shrink-0 text-secondary-text" aria-hidden="true" />
              </RouteLink>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
