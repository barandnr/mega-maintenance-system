import { ArrowLeft, ArrowRight, HardDrive } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentDetailPath, fillingIslandDetailPath, terminalDetailPath } from '@/router/routes'
import { getDemoEquipment, getEquipmentPlacementLabel } from './demo-equipment'
import type { DemoFillingIsland, DemoTerminalSummary } from './demo-terminals'
import { readTerminalFilters, terminalPathWithFilters } from './terminal-filters'

export function EquipmentListPage({ terminal, island }: Readonly<{
  terminal: DemoTerminalSummary
  island: DemoFillingIsland | undefined
}>) {
  const { search } = useRouter()
  const filters = readTerminalFilters(search)
  const equipment = getDemoEquipment(terminal.id, island?.id)
  const parent = island ? fillingIslandDetailPath(terminal.id, island.id) : terminalDetailPath(terminal.id)

  return (
    <>
      <header className="surface mb-5 flex flex-wrap items-start justify-between gap-4 border-t-[3px] border-t-brand p-5 sm:p-7">
        <div className="min-w-0">
          <h1 tabIndex={-1} className="text-[30px] leading-tight sm:text-[38px]">Ekipmanlar</h1>
          <p className="mt-2 text-sm font-semibold text-heading [overflow-wrap:anywhere]">
            {terminal.name}{island && ` · ${island.name}`}
          </p>
          <p className="mt-2 text-sm leading-6 text-muted-foreground">Sentetik demo verisi.</p>
        </div>
        <Button asChild variant="outline">
          <RouteLink href={terminalPathWithFilters(parent, filters)}>
            <ArrowLeft aria-hidden="true" />
            {island ? 'Dolum adası detayına dön' : 'Terminal detayına dön'}
          </RouteLink>
        </Button>
      </header>

      <p className="mb-3 text-sm font-medium text-muted-foreground">{equipment.length} ekipman</p>
      {equipment.length === 0 ? (
        <p className="surface mb-5 p-5 text-sm text-muted-foreground">Bu kapsamda örnek ekipman kaydı yok.</p>
      ) : (
        <ul aria-label="Ekipman kayıtları" className="mb-5 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
          {equipment.map(({ device, placement }) => (
            <li key={device.id} className="min-w-0">
              <RouteLink
                href={terminalPathWithFilters(equipmentDetailPath(terminal.id, device.id, island?.id), filters)}
                className="surface group flex h-full items-center gap-3 p-4 transition-colors hover:border-brand/60"
              >
                <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
                  <HardDrive size={18} aria-hidden="true" />
                </span>
                <div className="min-w-0 flex-1">
                  <h2 className="text-base font-semibold [overflow-wrap:anywhere] group-hover:underline">{device.name}</h2>
                  {!island && (
                    <p className="mt-1 text-xs leading-5 text-muted-foreground">{getEquipmentPlacementLabel(placement, terminal)}</p>
                  )}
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
