import { useCallback, useEffect } from 'react'
import { ArrowLeft, ArrowRight, FileQuestion, HardDrive } from 'lucide-react'
import { readFillingIslands } from '@/api/filling-islands'
import { Button } from '@/components/ui/button'
import { AppLayout } from '@/layout/AppLayout'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentListPath, fillingIslandListPath, terminalDetailPath } from '@/router/routes'
import { FillingIslandDetailPage } from './FillingIslandDetailPage'
import { FillingIslandListPage } from './FillingIslandListPage'
import { islandPathWithFilters, readTerminalFilters, terminalPathWithFilters } from './terminal-filters'
import { usePilotResource } from './use-pilot-terminals'

export function PilotFillingIslandPage({ terminalId, islandId }: { terminalId: string; islandId?: string }) {
  const { search } = useRouter()
  const load = useCallback((signal: AbortSignal) => readFillingIslands(terminalId, islandId, signal), [terminalId, islandId])
  const { state, retry } = usePilotResource(load)
  const data = state.kind === 'ready' ? state.data : null
  const missing = state.kind === 'ready' && !data
  const title = missing ? 'Dolum adası bulunamadı' : islandId
    ? data?.islands[0]?.displayName ?? 'Dolum adası ayrıntıları'
    : 'Dolum Adaları'
  const terminalHref = terminalPathWithFilters(terminalDetailPath(terminalId), readTerminalFilters(search))
  const listHref = islandPathWithFilters(fillingIslandListPath(terminalId), search)
  const ancestors = data ? [{ href: terminalHref, label: data.terminal.displayName }] : []
  if (islandId) ancestors.push({ href: listHref, label: 'Dolum Adaları' })

  useEffect(() => {
    const pageTitle = data ? `${title} · ${data.terminal.displayName}` : title
    document.title = `${pageTitle} | MEGA Maintenance System`
  }, [data, title])

  return (
    <AppLayout pilotPageTitle={title} pilotAncestors={ancestors}>
      <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7">
        {missing && <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />}
        <h1 tabIndex={-1} className="text-[30px] leading-tight [overflow-wrap:anywhere] sm:text-[38px]">{title}</h1>
        {data && (islandId ? (
          <div className="mt-4"><FillingIslandDetailPage terminal={data.terminal} /></div>
        ) : (
          <p className="mt-2 text-sm font-semibold text-heading [overflow-wrap:anywhere]">{data.terminal.displayName}</p>
        ))}
        {state.kind === 'loading' && <p role="status" className="mt-2 text-sm">Dolum adaları yükleniyor…</p>}
        {state.kind === 'error' && (
          <div className="mt-4">
            <p role="alert" className="mb-3 text-sm font-semibold text-heading">Dolum adaları yüklenemedi.</p>
            <Button type="button" variant="outline" onClick={retry}>Yeniden dene</Button>
          </div>
        )}
        {missing && <p className="mt-2 text-sm text-muted-foreground">Bu adreste görüntüleyebileceğiniz dolum adası bulunamadı.</p>}
      </header>
      {data && !islandId && <FillingIslandListPage {...data} />}
      {data && islandId && (
        <RouteLink href={islandPathWithFilters(equipmentListPath(terminalId, islandId), search)}
          className="surface mb-5 flex max-w-md items-center gap-3 p-5 transition-colors hover:border-brand/60 hover:underline">
          <HardDrive size={18} className="text-brand" aria-hidden="true" />
          <span className="flex-1 font-semibold">Ekipmanlar</span>
          <ArrowRight size={16} className="text-secondary-text" aria-hidden="true" />
        </RouteLink>
      )}
      <Button asChild variant="outline">
        <RouteLink href={islandId ? listHref : terminalHref}>
          <ArrowLeft aria-hidden="true" />
          {islandId ? 'Dolum adalarına dön' : 'Terminal detayına dön'}
        </RouteLink>
      </Button>
    </AppLayout>
  )
}
