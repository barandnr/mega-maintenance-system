import { Activity, CircleAlert, Clock3, Info } from 'lucide-react'
import { useHealth } from './use-health'
import { HealthConnectionCard } from './HealthConnectionCard'
import { ConnectionFlow } from './ConnectionFlow'

export function HealthPage() {
  const { status, checkedAt, refresh } = useHealth()

  return (
    <>
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4 lg:mb-8">
        <div>
          <p className="mb-2 flex items-center gap-2 text-[11px] font-bold tracking-[0.12em] text-secondary-text">
            <Activity size={14} aria-hidden="true" /> SİSTEM DURUMU
          </p>
          <h1 tabIndex={-1} className="text-[30px] leading-tight sm:text-[38px]">Sistem Bağlantısı</h1>
          <p className="mt-2 max-w-[560px] text-sm leading-6 text-muted-foreground">
            Çalışma alanınızın uygulama sunucusu bağlantısını kontrol edin.
          </p>
        </div>
        <div className="flex items-center gap-2 rounded-lg border bg-card px-3 py-2.5 text-[11px] text-muted-foreground">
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

      <div className="grid min-w-0 items-start gap-5 xl:grid-cols-[minmax(0,1fr)_288px]">
        <HealthConnectionCard status={status} onRefresh={refresh} />

        <aside aria-labelledby="scope-title" className="surface min-w-0 p-6">
          <span className="mb-5 flex size-10 items-center justify-center rounded-lg bg-accent text-brand dark:text-primary">
            <Info size={18} aria-hidden="true" />
          </span>
          <h2 id="scope-title" className="text-base">
            Bağlantı kapsamı hakkında
          </h2>
          <p className="mt-3 text-[13px] leading-6 text-muted-foreground">
            Bu ekran, ASP.NET Core sunucusunun canlı /api/health yanıtını doğrular. İş verisi
            yetkileri bu aşamada kapalı tutulur.
          </p>
          <div className="my-5 border-t" />
          <p className="flex items-start gap-2 text-[12px] leading-6 text-muted-foreground">
            <CircleAlert className="mt-1 size-3.5 shrink-0" aria-hidden="true" />
            Pasif menü öğeleri sonraki adımlarda açılacaktır.
          </p>
        </aside>
      </div>

      <ConnectionFlow />
    </>
  )
}
