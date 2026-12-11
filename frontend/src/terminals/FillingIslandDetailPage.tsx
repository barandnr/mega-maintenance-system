import { ArrowLeft, FileQuestion } from 'lucide-react'
import type { PilotTerminal } from '@/api/terminals'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import type { AppRouteHref } from '@/router/routes'

export function FillingIslandDetailPage({ terminal }: Readonly<{ terminal: PilotTerminal }>) {
  return (
    <dl className="border-t pt-4">
      <dt className="mb-1 text-xs font-semibold text-muted-foreground">Bağlı terminal</dt>
      <dd className="text-sm font-semibold text-heading [overflow-wrap:anywhere]">{terminal.displayName}</dd>
    </dl>
  )
}

export function UnavailableFillingIslandPage({ href, label }: Readonly<{ href: AppRouteHref; label: string }>) {
  return (
    <>
      <section className="surface mb-5 p-5 sm:p-8">
        <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />
        <h1 tabIndex={-1} className="text-2xl font-semibold">Dolum adası bulunamadı</h1>
        <p className="mt-2 text-sm text-muted-foreground">Bu adreste görüntüleyebileceğiniz dolum adası bulunamadı.</p>
      </section>
      <Button asChild variant="outline"><RouteLink href={href}><ArrowLeft aria-hidden="true" />{label}</RouteLink></Button>
    </>
  )
}
