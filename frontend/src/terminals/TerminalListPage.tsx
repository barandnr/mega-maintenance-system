import { useRef } from 'react'
import { ArrowRight, Building2, Search } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { ROUTES, terminalDetailPath } from '@/router/routes'
import { parseTerminalStatus, readTerminalFilters, TERMINAL_STATUS_FILTERS, terminalPathWithFilters } from './terminal-filters'
import { usePilotTerminals } from './use-pilot-terminals'

const filterControl = 'min-h-11 w-full rounded-lg border bg-background px-3 text-sm text-heading'

function normalizeSearch(text: string) {
  return text.normalize('NFC').toLocaleLowerCase('tr-TR')
}

export function TerminalListPage() {
  const { navigate, search } = useRouter()
  const filters = readTerminalFilters(search)
  const { query, status } = filters
  const { state, retry } = usePilotTerminals()
  const searchInput = useRef<HTMLInputElement>(null)
  const normalizedQuery = normalizeSearch(query.trim())
  const terminals = state.kind === 'ready' && (!status || status === 'unknown')
    ? state.terminals.filter(({ displayName }) => normalizeSearch(displayName).includes(normalizedQuery))
    : []

  function clearFilters() {
    navigate(ROUTES.terminals, { replace: true })
    searchInput.current?.focus()
  }

  return (
    <>
      <header className="mb-6">
        <h1 tabIndex={-1} className="text-[30px] leading-tight sm:text-[38px]">Terminaller</h1>
        <p className="mt-2 max-w-xl text-sm leading-6 text-muted-foreground">
          Erişim yetkiniz olan terminalleri inceleyin.
        </p>
      </header>

      <section aria-label="Terminal filtreleri" className="surface mb-6 border-t-[3px] border-t-brand p-4 sm:p-5">
        <div className="grid gap-4 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
          <div>
            <label htmlFor="terminal-search" className="mb-2 block text-sm font-semibold text-heading">
              Terminal ara
            </label>
            <div className="relative">
              <Search size={16} className="pointer-events-none absolute left-3 top-3.5 text-muted-foreground" aria-hidden="true" />
              <input
                id="terminal-search"
                ref={searchInput}
                type="search"
                className={`${filterControl} pl-9 placeholder:text-muted-foreground`}
                value={query}
                onChange={(event) => navigate(
                  terminalPathWithFilters(ROUTES.terminals, { ...filters, query: event.currentTarget.value }),
                  { replace: true },
                )}
                placeholder="Terminal adı"
              />
            </div>
          </div>
          <div>
            <label htmlFor="terminal-status" className="mb-2 block text-sm font-semibold text-heading">
              Durum
            </label>
            <select
              id="terminal-status"
              className={filterControl}
              value={status}
              onChange={(event) => navigate(
                terminalPathWithFilters(ROUTES.terminals, { ...filters, status: parseTerminalStatus(event.currentTarget.value) }),
                { replace: true },
              )}
            >
              <option value="">Tüm durumlar</option>
              {Object.entries(TERMINAL_STATUS_FILTERS).map(([value, label]) => (
                <option key={value} value={value}>{label}</option>
              ))}
            </select>
          </div>
        </div>
      </section>

      {state.kind === 'loading' && <p role="status" className="surface p-5">Terminaller yükleniyor…</p>}
      {state.kind === 'error' && (
        <div className="surface p-5">
          <p role="alert" className="mb-3 font-semibold text-heading">Terminaller yüklenemedi.</p>
          <Button type="button" variant="outline" onClick={retry}>Yeniden dene</Button>
        </div>
      )}
      {state.kind === 'ready' && (
        <>
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <output htmlFor="terminal-search terminal-status" className="text-sm font-medium text-muted-foreground">
              {terminals.length} terminal
            </output>
            {(query || status) && (
              <Button type="button" variant="outline" onClick={clearFilters}>
                Filtreleri temizle
              </Button>
            )}
          </div>
          {terminals.length === 0 ? (
            <div className="surface p-5">
              <p className="font-semibold text-heading">
                {state.terminals.length === 0 ? 'Görüntüleyebileceğiniz terminal bulunamadı.' : 'Filtrelere uyan terminal bulunamadı.'}
              </p>
            </div>
          ) : (
            <ul aria-label="Terminal kayıtları" className="grid gap-3 xl:grid-cols-2">
              {terminals.map((terminal) => (
                <li key={terminal.id} className="min-w-0">
                  <RouteLink
                    href={terminalPathWithFilters(terminalDetailPath(terminal.id), filters)}
                    aria-labelledby={`terminal-name-${terminal.id}`}
                    aria-describedby={`terminal-status-${terminal.id}`}
                    className="surface group flex h-full gap-3 p-4 transition-colors hover:border-brand/60 sm:gap-4 sm:p-5"
                  >
                    <span className="hidden size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand sm:flex dark:text-primary">
                      <Building2 size={18} aria-hidden="true" />
                    </span>
                    <div className="min-w-0 flex-1">
                      <h2 id={`terminal-name-${terminal.id}`} className="text-base font-semibold leading-6 [overflow-wrap:anywhere] group-hover:underline">
                        {terminal.displayName}
                      </h2>
                      <p id={`terminal-status-${terminal.id}`} className="mt-1 text-sm text-muted-foreground">Durum bilgisi yok</p>
                    </div>
                    <ArrowRight size={16} className="mt-1 shrink-0 text-secondary-text" aria-hidden="true" />
                  </RouteLink>
                </li>
              ))}
            </ul>
          )}
        </>
      )}
    </>
  )
}
