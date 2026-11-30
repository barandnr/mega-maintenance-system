import { ArrowLeft, FileQuestion } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { fillingIslandListPath } from '@/router/routes'
import type { DemoFillingIsland, DemoTerminalSummary } from './demo-terminals'
import { readTerminalFilters, terminalPathWithFilters } from './terminal-filters'

export function FillingIslandDetailPage({
  terminal,
  island,
}: Readonly<{ terminal: DemoTerminalSummary; island: DemoFillingIsland | undefined }>) {
  const { search } = useRouter()
  const listHref = terminalPathWithFilters(fillingIslandListPath(terminal.id), readTerminalFilters(search))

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
      <Button asChild variant="outline">
        <RouteLink href={listHref}>
          <ArrowLeft aria-hidden="true" />
          Dolum adalarına dön
        </RouteLink>
      </Button>
    </>
  )
}
