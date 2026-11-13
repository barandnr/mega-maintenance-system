import { Activity, CircleAlert, Clock3, Info } from 'lucide-react'
import { useHealth } from './use-health'
import { HealthConnectionCard } from './HealthConnectionCard'
import { ConnectionFlow } from './ConnectionFlow'

export function HealthPage() {
  const { status, checkedAt, refresh } = useHealth()

  return (
    <>
      <div className="mb-8 flex flex-wrap items-end justify-between gap-5">
        <div>
          <p className="mb-2 flex items-center gap-2 text-[11px] font-medium uppercase tracking-[0.12em] text-muted-foreground">
            <Activity size={14} aria-hidden="true" /> SİSTEM DURUMU
          </p>
          <h1 className="text-[28px] font-semibold tracking-[-0.035em] sm:text-[32px]">
            Genel Bakış
          </h1>
          <p className="mt-2 text-[13px] leading-6 text-muted-foreground">
            Çalışma alanınızın uygulama sunucusu bağlantısını kontrol edin.
          </p>
        </div>
        <div className="flex items-center gap-2 text-[11px] text-muted-foreground">
          <Clock3 size={14} aria-hidden="true" />
          <span>
            Son kontrol{' '}
            {checkedAt
              ? new Intl.DateTimeFormat('tr-TR', {
                  hour: '2-digit',
                  minute: '2-digit',
                  second: '2-digit',
                }).format(checkedAt)
              : 'bekleniyor'}
          </span>
        </div>
      </div>

      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_296px]">
        <HealthConnectionCard status={status} onRefresh={refresh} />

        <aside aria-labelledby="scope-title" className="rounded-xl border bg-card p-6">
          <span className="mb-4 flex size-9 items-center justify-center rounded-lg bg-muted">
            <Info size={18} aria-hidden="true" />
          </span>
          <h2 id="scope-title" className="text-[14px] font-semibold">
            Çalışma alanı hakkında
          </h2>
          <p className="mt-3 text-[12px] leading-[1.9] text-muted-foreground">
            Bu ilk arayüz, sistem bağlantısını izlemek için hazırlandı. İş modülleri geliştirme
            aşamasında.
          </p>
          <div className="my-5 border-t" />
          <p className="flex items-start gap-2 text-[12px] leading-6 text-muted-foreground">
            <CircleAlert className="mt-1 size-3.5 shrink-0" aria-hidden="true" />
            Pasif menü öğeleri kullanılabilir sayfa açmaz.
          </p>
        </aside>
      </div>

      <ConnectionFlow />
    </>
  )
}
