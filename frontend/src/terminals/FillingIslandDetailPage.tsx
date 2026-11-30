import { ArrowLeft, ArrowRight, FileQuestion, HardDrive } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentListPath, fillingIslandListPath } from '@/router/routes'
import { getDemoEquipment } from './demo-equipment'
import type { DemoFillingIsland, DemoTerminalSummary } from './demo-terminals'
import { readTerminalFilters, terminalPathWithFilters } from './terminal-filters'

export function FillingIslandDetailPage({
  terminal,
  island,
}: Readonly<{ terminal: DemoTerminalSummary; island: DemoFillingIsland | undefined }>) {
  const { search } = useRouter()
  const filters = readTerminalFilters(search)
  const listHref = terminalPathWithFilters(fillingIslandListPath(terminal.id), filters)

  return (
    <>
      {island ? (
        <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7">
          <h1 tabIndex={-1} className="text-[30px] leading-tight [overflow-wrap:anywhere] sm:text-[38px]">
            {island.name}
          </h1>
          <p className="mb-5 mt-2 text-sm leading-6 text-muted-foreground">Sentetik demo verisi.</p>
          <dl className="border-t pt-4">
            <dt className="mb-1 text-xs font-semibold text-muted-foreground">Bağlı terminal</dt>
            <dd className="text-sm font-semibold text-heading [overflow-wrap:anywhere]">{terminal.name}</dd>
          </dl>
        </header>
      ) : (
        <section className="surface mb-5 p-5 sm:p-8">
          <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />
          <h1 tabIndex={-1} className="text-2xl font-semibold">Dolum adası bulunamadı</h1>
          <p className="mt-2 text-sm leading-6 text-muted-foreground">
            Bu terminalde adresle eşleşen örnek ada kaydı yok.
          </p>
        </section>
      )}
      {island && (
        <RouteLink
          href={terminalPathWithFilters(equipmentListPath(terminal.id, island.id), filters)}
          className="surface mb-5 flex max-w-md items-center gap-3 p-5 transition-colors hover:border-brand/60 hover:underline"
        >
          <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
            <HardDrive size={18} aria-hidden="true" />
          </span>
          <dl className="min-w-0 flex-1">
            <dt className="text-sm font-semibold text-muted-foreground">Ekipmanlar</dt>
            <dd className="mt-1 text-2xl font-bold leading-none text-heading">
              {getDemoEquipment(terminal.id, island.id).length}
            </dd>
          </dl>
          <ArrowRight size={18} className="shrink-0 text-secondary-text" aria-hidden="true" />
        </RouteLink>
      )}
      <Button asChild variant="outline">
        <RouteLink href={listHref}>
          <ArrowLeft aria-hidden="true" />
          Dolum adalarına dön
        </RouteLink>
      </Button>
    </>
  )
}
