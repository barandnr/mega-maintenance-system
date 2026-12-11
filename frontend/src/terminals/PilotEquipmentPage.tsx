import { useCallback, useEffect, useState } from 'react'
import { ArrowLeft, FileQuestion } from 'lucide-react'
import { canReviseEquipment, readEquipment } from '@/api/equipment'
import { Button } from '@/components/ui/button'
import { AppLayout } from '@/layout/AppLayout'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import { equipmentListPath, fillingIslandDetailPath, fillingIslandListPath, terminalDetailPath } from '@/router/routes'
import { EquipmentDetailPage } from './EquipmentDetailPage'
import { EquipmentListPage } from './EquipmentListPage'
import { EquipmentRevisionAction } from './EquipmentRevisionAction'
import { equipmentPathWithFilters } from './equipment-filters'
import { islandPathWithFilters, readTerminalFilters, terminalPathWithFilters } from './terminal-filters'
import { usePilotResource } from './use-pilot-terminals'

export function PilotEquipmentPage({ terminalId, islandId, assetId }: {
  terminalId: string; islandId?: string; assetId?: string
}) {
  const { search } = useRouter()
  const load = useCallback((signal: AbortSignal) => readEquipment(terminalId, islandId, assetId, signal),
    [terminalId, islandId, assetId])
  const { state, retry } = usePilotResource(load)
  const [savedAssetId, setSavedAssetId] = useState<string | null>(null)
  const data = state.kind === 'ready' ? state.data : null
  const asset = assetId ? data?.equipment[0] : undefined
  const missing = state.kind === 'ready' && data === null
  const title = missing ? 'Ekipman bulunamadı' : asset?.displayName ?? (assetId ? 'Ekipman ayrıntıları' : 'Ekipmanlar')
  const terminalHref = terminalPathWithFilters(terminalDetailPath(terminalId), readTerminalFilters(search))
  const islandHref = islandId ? islandPathWithFilters(fillingIslandDetailPath(terminalId, islandId), search) : undefined
  const listHref = equipmentPathWithFilters(equipmentListPath(terminalId, islandId), search)
  const backLabel = assetId ? 'Ekipmanlara dön' : islandId ? 'Dolum adası detayına dön' : 'Terminal detayına dön'
  const ancestors = data ? [{ href: terminalHref, label: data.terminal.displayName }] : []
  if (data?.island && islandHref) {
    ancestors.push({ href: islandPathWithFilters(fillingIslandListPath(terminalId), search), label: 'Dolum Adaları' })
    ancestors.push({ href: islandHref, label: data.island.displayName })
  }
  if (assetId) ancestors.push({ href: listHref, label: 'Ekipmanlar' })

  useEffect(() => {
    const pageTitle = [title, data?.island?.displayName, data?.terminal.displayName].filter(Boolean).join(' · ')
    document.title = `${pageTitle} | MEGA Maintenance System`
  }, [data, title])

  return (
    <AppLayout pilotPageTitle={title} pilotAncestors={ancestors}>
      <header className="surface mb-5 border-t-[3px] border-t-brand p-5 sm:p-7">
        {missing && <FileQuestion className="mb-4 text-muted-foreground" aria-hidden="true" />}
        <div className="flex flex-wrap items-start justify-between gap-3">
          <h1 tabIndex={-1} className="min-w-0 text-[30px] leading-tight [overflow-wrap:anywhere] sm:text-[38px]">{title}</h1>
          {asset && canReviseEquipment(asset) && (
            <EquipmentRevisionAction key={asset.id} terminalId={terminalId} asset={asset} onRefresh={(saved) => {
              setSavedAssetId(saved ? asset.id : null)
              retry()
            }} />
          )}
        </div>
        {savedAssetId === assetId && <p role="status" className="mt-2 text-sm">Ekipman bilgileri güncellendi.</p>}
        {data && !assetId && (
          <p className="mt-2 text-sm font-semibold text-heading [overflow-wrap:anywhere]">
            {data.terminal.displayName}{data.island && ` · ${data.island.displayName}`}
          </p>
        )}
        {data && asset && <EquipmentDetailPage terminalName={data.terminal.displayName} asset={asset} />}
        {state.kind === 'loading' && <p role="status" className="mt-2 text-sm">Ekipman yükleniyor…</p>}
        {state.kind === 'error' && (
          <div className="mt-4">
            <p role="alert" className="mb-3 text-sm font-semibold text-heading">Ekipman yüklenemedi.</p>
            <Button type="button" variant="outline" onClick={retry}>Yeniden dene</Button>
          </div>
        )}
        {missing && <p className="mt-2 text-sm text-muted-foreground">Bu adreste görüntüleyebileceğiniz ekipman bulunamadı.</p>}
      </header>
      {data && !assetId && <EquipmentListPage {...data} />}
      <Button asChild variant="outline">
        <RouteLink href={assetId ? listHref : islandHref ?? terminalHref}>
          <ArrowLeft aria-hidden="true" />
          {backLabel}
        </RouteLink>
      </Button>
    </AppLayout>
  )
}
