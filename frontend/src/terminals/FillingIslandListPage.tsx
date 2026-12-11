import { useRef } from 'react'
import { ArrowRight, Layers, Search } from 'lucide-react'
import type { FillingIslandResponse } from '@/api/filling-islands'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { fillingIslandDetailPath, fillingIslandListPath } from '@/router/routes'
import { islandPathWithFilters, readIslandQuery } from './terminal-filters'

function normalize(value: string) {
  return value.normalize('NFC').toLocaleLowerCase('tr-TR')
}

export function FillingIslandListPage({ terminal, islands }: Readonly<FillingIslandResponse>) {
  const { search, navigate } = useRouter()
  const query = readIslandQuery(search)
  const searchInput = useRef<HTMLInputElement>(null)
  const listPath = fillingIslandListPath(terminal.id)
  const matching = islands.filter((island) => normalize(island.displayName).includes(normalize(query.trim())))

  return (
    <>
      <section aria-label="Dolum adası filtreleri" className="surface mb-5 border-t-[3px] border-t-brand p-4 sm:p-5">
        <label htmlFor="island-search" className="mb-2 block text-sm font-semibold text-heading">Dolum adası ara</label>
        <div className="relative max-w-xl">
          <Search size={16} className="pointer-events-none absolute left-3 top-3.5 text-muted-foreground" aria-hidden="true" />
          <input
            id="island-search"
            ref={searchInput}
            type="search"
            className="min-h-11 w-full rounded-lg border bg-background pl-9 pr-3 text-sm text-heading"
            value={query}
            onChange={(event) => navigate(islandPathWithFilters(listPath, search, event.currentTarget.value), { replace: true })}
            placeholder="Dolum adası adı"
          />
        </div>
      </section>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <output htmlFor="island-search" className="text-sm font-medium text-muted-foreground">{matching.length} dolum adası</output>
        {query && <Button type="button" variant="outline" onClick={() => {
          navigate(islandPathWithFilters(listPath, search, ''), { replace: true })
          searchInput.current?.focus()
        }}>Filtreyi temizle</Button>}
      </div>
      {matching.length === 0 ? (
        <p className="surface mb-5 p-5 text-sm text-muted-foreground">
          {islands.length ? 'Aramaya uyan dolum adası bulunamadı.' : 'Görüntüleyebileceğiniz dolum adası bulunamadı.'}
        </p>
      ) : (
        <ul aria-label="Dolum adası kayıtları" className="mb-5 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
          {matching.map((island) => (
            <li key={island.id} className="min-w-0">
              <RouteLink
                href={islandPathWithFilters(fillingIslandDetailPath(terminal.id, island.id), search)}
                className="surface group flex h-full items-center gap-3 p-4 transition-colors hover:border-brand/60"
              >
                <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
                  <Layers size={18} aria-hidden="true" />
                </span>
                <h2 className="min-w-0 flex-1 text-base font-semibold [overflow-wrap:anywhere] group-hover:underline">
                  {island.displayName}
                </h2>
                <ArrowRight size={16} className="shrink-0 text-secondary-text" aria-hidden="true" />
              </RouteLink>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
