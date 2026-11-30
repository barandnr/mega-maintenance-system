import { ArrowLeft, FileQuestion, HardDrive, Layers, MapPin } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import type { DemoTerminalSummary } from './demo-terminals'
import { terminalListHref } from './terminal-filters'
import { TerminalStatusBadge } from './TerminalStatusBadge'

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

export function TerminalDetailPage({ terminal }: Readonly<{ terminal: DemoTerminalSummary | undefined }>) {
  if (!terminal) {
    return (
      <section className="surface p-5 sm:p-8">
        <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />
        <h1 tabIndex={-1} className="text-2xl font-semibold">Terminal bulunamadı</h1>
        <p className="mb-5 mt-2 text-sm leading-6 text-muted-foreground">
          Bu adrese ait bir örnek terminal kaydı yok. Listeden bir terminal seçebilirsiniz.
        </p>
        <BackToTerminals />
      </section>
    )
  }

  const summaries = [
    { label: 'Dolum Adaları', count: terminal.islandCount, icon: Layers },
    { label: 'Ekipmanlar', count: terminal.assetCount, icon: HardDrive },
  ]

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

      <dl aria-label="Terminal envanter özeti" className="mb-5 grid gap-4 sm:grid-cols-2">
        {summaries.map(({ label, count, icon: Icon }) => (
          <div key={label} className="surface p-5">
            <dt className="flex items-center gap-3 text-sm font-semibold text-muted-foreground">
              <span className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
                <Icon size={18} aria-hidden="true" />
              </span>
              {label}
            </dt>
            <dd className="mt-3 text-[30px] font-bold leading-none text-heading">{count}</dd>
          </div>
        ))}
      </dl>
      <BackToTerminals />
    </>
  )
}
