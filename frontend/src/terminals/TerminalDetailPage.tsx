import { useEffect } from 'react'
import { ArrowLeft, ArrowRight, FileQuestion, HardDrive, Layers, MapPin, type LucideIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { AppLayout } from '@/layout/AppLayout'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentListPath, fillingIslandListPath } from '@/router/routes'
import { getDemoEquipment } from './demo-equipment'
import type { DemoTerminalSummary } from './demo-terminals'
import { readTerminalFilters, terminalListHref, terminalPathWithFilters } from './terminal-filters'
import { TerminalStatusBadge } from './TerminalStatusBadge'
import { usePilotTerminals } from './use-pilot-terminals'

const missingTerminalMessage = 'Bu adrese ait erişilebilir bir terminal bulunamadı. Listeden bir terminal seçebilirsiniz.'

function BackToTerminals() {
  const { search } = useRouter()
  return (
    <Button asChild variant="outline">
      <RouteLink href={terminalListHref(search)}>
        <ArrowLeft aria-hidden="true" />
        Terminallere dön
      </RouteLink>
    </Button>
  )
}

function InventorySummary({ label, count, icon: Icon }: Readonly<{ label: string; count: number; icon: LucideIcon }>) {
  return (
    <dl>
      <dt className="flex items-center gap-3 text-sm font-semibold text-muted-foreground">
        <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
          <Icon size={18} aria-hidden="true" />
        </span>
        {label}
      </dt>
      <dd className="mt-3 text-[30px] font-bold leading-none text-heading">{count}</dd>
    </dl>
  )
}

export function PilotTerminalDetailPage({ id }: Readonly<{ id: string }>) {
  const { state, retry } = usePilotTerminals()
  const terminal = state.kind === 'ready' ? state.data.find((candidate) => candidate.id.toLowerCase() === id) : undefined
  const { search } = useRouter()
  const title = terminal?.displayName ?? (state.kind === 'ready' ? 'Terminal bulunamadı' : 'Terminal ayrıntıları')

  useEffect(() => {
    document.title = `${title} | MEGA Maintenance System`
  }, [title])

  return (
    <AppLayout pilotPageTitle={title}>
      <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7" aria-busy={state.kind === 'loading'}>
        {state.kind === 'ready' && !terminal && <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />}
        <h1 tabIndex={-1} className="text-[30px] leading-tight [overflow-wrap:anywhere] sm:text-[38px]">{title}</h1>
        {state.kind === 'loading' && <p role="status" className="mt-2 text-sm text-muted-foreground">Terminal yükleniyor…</p>}
        {state.kind === 'error' && (
          <div className="mt-4">
            <p role="alert" className="mb-3 text-sm font-semibold text-heading">Terminal yüklenemedi.</p>
            <Button type="button" variant="outline" onClick={retry}>Yeniden dene</Button>
          </div>
        )}
        {state.kind === 'ready' && !terminal && <p className="mt-2 text-sm text-muted-foreground">{missingTerminalMessage}</p>}
        {terminal && (
          <dl className="mt-5 border-t pt-4">
            <dt className="mb-1 text-xs font-semibold text-muted-foreground">Terminal kimliği</dt>
            <dd className="text-sm font-semibold text-heading [overflow-wrap:anywhere]">{terminal.id}</dd>
          </dl>
        )}
      </header>
      {terminal && (
        <div className="mb-5 grid gap-3 sm:grid-cols-2">
          <RouteLink
            href={terminalPathWithFilters(fillingIslandListPath(terminal.id), readTerminalFilters(search))}
            className="surface flex items-center gap-3 p-5 transition-colors hover:border-brand/60 hover:underline"
          >
            <Layers size={18} className="text-brand" aria-hidden="true" />
            <span className="flex-1 font-semibold">Dolum Adaları</span>
            <ArrowRight size={16} className="text-secondary-text" aria-hidden="true" />
          </RouteLink>
          <RouteLink
            href={terminalPathWithFilters(equipmentListPath(terminal.id), readTerminalFilters(search))}
            className="surface flex items-center gap-3 p-5 transition-colors hover:border-brand/60 hover:underline"
          >
            <HardDrive size={18} className="text-brand" aria-hidden="true" />
            <span className="flex-1 font-semibold">Ekipmanlar</span>
            <ArrowRight size={16} className="text-secondary-text" aria-hidden="true" />
          </RouteLink>
        </div>
      )}
      <BackToTerminals />
    </AppLayout>
  )
}

export function TerminalDetailPage({ terminal }: Readonly<{ terminal: DemoTerminalSummary | undefined }>) {
  const { search } = useRouter()
  if (!terminal) {
    return (
      <section className="surface p-5 sm:p-8">
        <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />
        <h1 tabIndex={-1} className="text-2xl font-semibold">Terminal bulunamadı</h1>
        <p className="mb-5 mt-2 text-sm leading-6 text-muted-foreground">
          {missingTerminalMessage}
        </p>
        <BackToTerminals />
      </section>
    )
  }

  const filters = readTerminalFilters(search)
  const equipment = getDemoEquipment(terminal.id)
  const unassignedCount = equipment.filter(({ placement }) => placement.kind === 'unassigned').length
  const unknownCount = equipment.filter(({ placement }) => placement.kind === 'unknown').length

  return (
    <>
      <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7">
        <h1 tabIndex={-1} className="text-[30px] leading-tight [overflow-wrap:anywhere] sm:text-[38px]">
          {terminal.name}
        </h1>
        <p className="mb-5 mt-2 text-sm leading-6 text-muted-foreground">
          Sentetik demo verisi. Bölge, durum ve envanter sayıları örnek olarak gösterilir.
        </p>
        <dl className="flex flex-wrap gap-x-8 gap-y-4 border-t pt-4">
          <div>
            <dt className="mb-1 text-xs font-semibold text-muted-foreground">Bölge</dt>
            <dd className="inline-flex items-center gap-1.5 text-sm font-semibold text-heading">
              <MapPin size={16} className="shrink-0 text-secondary-text" aria-hidden="true" />
              {terminal.region}
            </dd>
          </div>
          <div>
            <dt className="mb-1 text-xs font-semibold text-muted-foreground">Durum</dt>
            <dd><TerminalStatusBadge status={terminal.status} /></dd>
          </div>
        </dl>
      </header>

      <section aria-label="Terminal envanter özeti" className="mb-5 grid gap-4 sm:grid-cols-2">
        <RouteLink
          href={terminalPathWithFilters(fillingIslandListPath(terminal.id), filters)}
          className="surface flex items-start justify-between gap-3 p-5 transition-colors hover:border-brand/60 hover:underline"
        >
          <InventorySummary label="Dolum Adaları" count={terminal.islands.length} icon={Layers} />
          <ArrowRight size={18} className="mt-3 shrink-0 text-secondary-text" aria-hidden="true" />
        </RouteLink>
        <RouteLink
          href={terminalPathWithFilters(equipmentListPath(terminal.id), filters)}
          className="surface flex min-w-0 items-start justify-between gap-3 p-5 transition-colors hover:border-brand/60 hover:underline"
        >
          <div className="min-w-0">
            <InventorySummary label="Ekipmanlar" count={equipment.length} icon={HardDrive} />
            <p className="mt-3 text-xs leading-5 text-muted-foreground">
              {unassignedCount} cihazın ada ataması yok, {unknownCount} cihazın kurulum konumu bilinmiyor.
            </p>
          </div>
          <ArrowRight size={18} className="mt-3 shrink-0 text-secondary-text" aria-hidden="true" />
        </RouteLink>
      </section>
      <BackToTerminals />
    </>
  )
}
