import { ArrowLeft, ArrowRight, Layers } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { fillingIslandDetailPath, terminalDetailPath } from '@/router/routes'
import type { DemoTerminalSummary } from './demo-terminals'
import { readTerminalFilters, terminalPathWithFilters } from './terminal-filters'

export function FillingIslandListPage({ terminal }: Readonly<{ terminal: DemoTerminalSummary }>) {
  const { search } = useRouter()
  const filters = readTerminalFilters(search)
  const { id, name, islands } = terminal

  return (
    <>
      <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7">
        <h1 tabIndex={-1} className="text-[30px] leading-tight sm:text-[38px]">Dolum Adaları</h1>
        <p className="mt-2 text-sm font-semibold text-heading [overflow-wrap:anywhere]">{name}</p>
        <p className="mt-2 text-sm leading-6 text-muted-foreground">Sentetik demo verisi.</p>
      </header>

      <p className="mb-3 text-sm font-medium text-muted-foreground">{islands.length} dolum adası</p>
      {islands.length === 0 ? (
        <p className="surface mb-5 p-5 text-sm text-muted-foreground">Bu terminalde örnek dolum adası yok.</p>
      ) : (
        <ul aria-label="Dolum adası kayıtları" className="mb-5 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
          {islands.map((island) => (
            <li key={island.id} className="min-w-0">
              <RouteLink
                href={terminalPathWithFilters(fillingIslandDetailPath(id, island.id), filters)}
                className="surface group flex h-full items-center gap-3 p-4 transition-colors hover:border-brand/60"
              >
                <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
                  <Layers size={18} aria-hidden="true" />
                </span>
                <h2 className="min-w-0 flex-1 text-base font-semibold [overflow-wrap:anywhere] group-hover:underline">
                  {island.name}
                </h2>
                <ArrowRight size={16} className="shrink-0 text-secondary-text" aria-hidden="true" />
              </RouteLink>
            </li>
          ))}
        </ul>
      )}

      <Button asChild variant="outline">
        <RouteLink href={terminalPathWithFilters(terminalDetailPath(id), filters)}>
          <ArrowLeft aria-hidden="true" />
          Terminal detayına dön
        </RouteLink>
      </Button>
    </>
  )
}
