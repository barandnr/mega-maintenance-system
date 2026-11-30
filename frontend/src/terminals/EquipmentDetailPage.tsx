import { ArrowLeft, FileQuestion } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentListPath } from '@/router/routes'
import { getEquipmentPlacementLabel, type DemoEquipmentEntry } from './demo-equipment'
import type { DemoFillingIsland, DemoTerminalSummary } from './demo-terminals'
import { readTerminalFilters, terminalPathWithFilters } from './terminal-filters'

export function EquipmentDetailPage({ terminal, island, equipment }: Readonly<{
  terminal: DemoTerminalSummary
  island: DemoFillingIsland | undefined
  equipment: DemoEquipmentEntry | undefined
}>) {
  const { search } = useRouter()
  const listHref = terminalPathWithFilters(equipmentListPath(terminal.id, island?.id), readTerminalFilters(search))

  return (
    <>
      {equipment ? (
        <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7">
          <h1 tabIndex={-1} className="text-[30px] leading-tight [overflow-wrap:anywhere] sm:text-[38px]">
            {equipment.device.name}
          </h1>
          <p className="mb-5 mt-2 text-sm leading-6 text-muted-foreground">Sentetik demo verisi.</p>
          <dl className="grid gap-4 border-t pt-4 sm:grid-cols-2 lg:grid-cols-3">
            <div>
              <dt className="mb-1 text-xs font-semibold text-muted-foreground">Demo cihaz kimliği</dt>
              <dd className="font-mono text-sm font-semibold text-heading">{equipment.device.id}</dd>
            </div>
            <div>
              <dt className="mb-1 text-xs font-semibold text-muted-foreground">Terminal envanteri</dt>
              <dd className="text-sm font-semibold text-heading [overflow-wrap:anywhere]">{terminal.name}</dd>
            </div>
            <div>
              <dt className="mb-1 text-xs font-semibold text-muted-foreground">Kurulum konumu</dt>
              <dd className="text-sm font-semibold text-heading [overflow-wrap:anywhere]">
                {getEquipmentPlacementLabel(equipment.placement, terminal)}
              </dd>
            </div>
          </dl>
        </header>
      ) : (
        <section className="surface mb-5 p-5 sm:p-8">
          <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />
          <h1 tabIndex={-1} className="text-2xl font-semibold">Ekipman bulunamadı</h1>
          <p className="mt-2 text-sm leading-6 text-muted-foreground">
            Bu listede adresle eşleşen örnek ekipman kaydı yok.
          </p>
        </section>
      )}
      <Button asChild variant="outline">
        <RouteLink href={listHref}>
          <ArrowLeft aria-hidden="true" />
          Ekipmanlara dön
        </RouteLink>
      </Button>
    </>
  )
}
