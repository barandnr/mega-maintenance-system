import { ArrowLeft, FileQuestion } from 'lucide-react'
import type { EquipmentRecord } from '@/api/equipment'
import { Button } from '@/components/ui/button'
import { RouteLink } from '@/router/RouteLink'
import type { AppRouteHref } from '@/router/routes'

export function EquipmentDetailPage({ terminalName, asset }: Readonly<{ terminalName: string; asset: EquipmentRecord }>) {
  const fields = [
    ['Ekipman kimliği', asset.id],
    ['Terminal', terminalName],
    ['Kurulum konumu', asset.location.displayName],
    ['Üretici', asset.manufacturer],
    ['Model', asset.model],
    ['Seri numarası', asset.serialNumber],
  ]

  return (
    <dl className="mt-5 grid gap-4 border-t pt-4 sm:grid-cols-2 lg:grid-cols-3">
      {fields.map(([label, value]) => (
        <div key={label}>
          <dt className="mb-1 text-xs font-semibold text-muted-foreground">{label}</dt>
          <dd className="text-sm font-semibold text-heading [overflow-wrap:anywhere]">{value ?? 'Bilgi yok'}</dd>
        </div>
      ))}
    </dl>
  )
}

export function UnavailableEquipmentPage({ href }: Readonly<{ href: AppRouteHref }>) {
  return (
    <>
      <section className="surface mb-5 p-5 sm:p-8">
        <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />
        <h1 tabIndex={-1} className="text-2xl font-semibold">Ekipman bulunamadı</h1>
        <p className="mt-2 text-sm text-muted-foreground">Bu adreste görüntüleyebileceğiniz ekipman bulunamadı.</p>
      </section>
      <Button asChild variant="outline"><RouteLink href={href}><ArrowLeft aria-hidden="true" />Terminallere dön</RouteLink></Button>
    </>
  )
}
