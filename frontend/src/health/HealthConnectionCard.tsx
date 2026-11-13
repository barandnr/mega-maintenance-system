import {
  CheckCircle2,
  CircleHelp,
  Info,
  LoaderCircle,
  PlugZap,
  RefreshCw,
  Unplug,
} from 'lucide-react'
import { Button } from '@/components/ui/button'
import type { ConnectionStatus } from './use-health'

const statusContent = {
  checking: {
    title: 'Kontrol ediliyor',
    description: 'Uygulama sunucusundan yanıt bekleniyor.',
    icon: LoaderCircle,
    className: 'bg-muted text-muted-foreground',
  },
  healthy: {
    title: 'Bağlantı başarılı',
    description: 'Uygulama sunucusu sağlık kontrolüne başarıyla yanıt verdi.',
    icon: CheckCircle2,
    className: 'bg-accent text-brand dark:text-primary',
  },
  unreachable: {
    title: "Backend'e ulaşılamıyor",
    description:
      'Uygulama sunucusuna bağlantı kurulamadı. Sunucunun çalıştığını kontrol edip yeniden deneyin.',
    icon: Unplug,
    className: 'bg-red-50 text-red-700 dark:bg-red-950/40 dark:text-red-300',
  },
  unexpected: {
    title: 'Beklenmeyen yanıt',
    description:
      'Sunucu beklenen sağlık yanıtını vermedi. Bağlantıyı yeniden kontrol edebilirsiniz.',
    icon: CircleHelp,
    className: 'bg-amber-50 text-amber-800 dark:bg-amber-950/40 dark:text-amber-200',
  },
}

export function HealthConnectionCard({
  status,
  onRefresh,
}: {
  status: ConnectionStatus
  onRefresh: () => Promise<void>
}) {
  const current = statusContent[status]
  const StatusIcon = current.icon
  const checking = status === 'checking'
  return (
    <section
      aria-labelledby="connection-title"
      className="surface min-w-0 overflow-hidden border-t-[3px] border-t-brand"
    >
      <div className="flex items-center justify-between gap-3 border-b px-6 py-5 sm:px-7">
        <div className="flex min-w-0 items-center gap-3">
          <span className="flex size-11 shrink-0 items-center justify-center rounded-xl bg-muted text-heading">
            <PlugZap size={20} aria-hidden="true" />
          </span>
          <div>
            <h2 id="connection-title" className="text-base">
              Sistem bağlantısı
            </h2>
            <p className="mt-1 text-[11px] text-muted-foreground">
              Uygulama sunucusu sağlık kontrolü
            </p>
          </div>
        </div>
        <span className="rounded-md bg-accent px-2.5 py-1.5 text-[10px] font-bold tracking-wide text-secondary-text">
          API
        </span>
      </div>

      <div className="px-6 py-7 sm:px-7 sm:py-8">
        <div
          role="status"
          aria-live="polite"
          aria-atomic="true"
          className="flex min-h-[126px] flex-col items-start gap-4 rounded-xl bg-background/70 p-5 sm:flex-row sm:items-center sm:gap-5 sm:p-6"
        >
          <span
            className={`flex size-14 shrink-0 items-center justify-center rounded-2xl ${current.className}`}
          >
            <StatusIcon
              size={25}
              strokeWidth={1.7}
              className={checking ? 'animate-spin motion-reduce:animate-none' : ''}
              aria-hidden="true"
            />
          </span>
          <div className="min-w-0 break-words pt-0.5">
            <h3 className="text-[22px] leading-7">{current.title}</h3>
            <p className="mt-2 max-w-[430px] text-[13px] leading-6 text-muted-foreground">
              {current.description}
            </p>
          </div>
        </div>

        <dl className="mt-6 grid divide-y border-y text-[12px] sm:grid-cols-2 sm:divide-x sm:divide-y-0">
          <div className="py-5 sm:pr-5">
            <dt className="text-muted-foreground">Kontrol adresi</dt>
            <dd className="mt-2 font-mono text-[12px]">/api/health</dd>
          </div>
          <div className="py-5 sm:pl-5">
            <dt className="text-muted-foreground">Kontrol kapsamı</dt>
            <dd className="mt-2 font-medium">Uygulamanın yanıt vermesi</dd>
          </div>
        </dl>

        <div className="mt-7 flex flex-wrap items-center justify-between gap-4">
          <Button
            onClick={() => void onRefresh()}
            disabled={checking}
            className="gap-2 text-[13px]"
          >
            <RefreshCw
              size={15}
              className={checking ? 'animate-spin motion-reduce:animate-none' : ''}
              aria-hidden="true"
            />
            {checking ? 'Kontrol ediliyor…' : 'Yeniden kontrol et'}
          </Button>
          <span className="flex items-center gap-1.5 text-[11px] text-muted-foreground">
            <Info size={13} aria-hidden="true" />
            Her kontrol güncel yanıtı alır.
          </span>
        </div>
      </div>
    </section>
  )
}
