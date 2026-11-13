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
    className: 'bg-accent text-primary',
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
      className="overflow-hidden rounded-xl border bg-card shadow-[0_2px_8px_#10282003]"
    >
      <div className="flex items-center justify-between gap-3 border-b px-6 py-5 sm:px-7">
        <div className="flex items-center gap-3">
          <span className="flex size-10 items-center justify-center rounded-lg border bg-background">
            <PlugZap size={20} aria-hidden="true" />
          </span>
          <div>
            <h2 id="connection-title" className="text-[14px] font-semibold">
              Sistem bağlantısı
            </h2>
            <p className="mt-1 text-[11px] text-muted-foreground">
              Uygulama sunucusu sağlık kontrolü
            </p>
          </div>
        </div>
        <span className="rounded-md border bg-background px-2 py-1 text-[10px] font-medium text-muted-foreground">
          API
        </span>
      </div>

      <div className="px-6 py-8 sm:px-7 sm:py-10">
        <div
          role="status"
          aria-live="polite"
          aria-atomic="true"
          className="flex flex-col items-start gap-4 sm:flex-row sm:gap-5"
        >
          <span
            className={`flex size-14 shrink-0 items-center justify-center rounded-full ${current.className}`}
          >
            <StatusIcon
              size={25}
              strokeWidth={1.7}
              className={checking ? 'animate-spin motion-reduce:animate-none' : ''}
              aria-hidden="true"
            />
          </span>
          <div className="pt-0.5">
            <h3 className="text-[21px] font-semibold tracking-[-0.025em]">{current.title}</h3>
            <p className="mt-2 max-w-[430px] text-[13px] leading-6 text-muted-foreground">
              {current.description}
            </p>
          </div>
        </div>

        <dl className="mt-8 grid divide-y rounded-lg border bg-background/60 text-[12px] sm:grid-cols-2 sm:divide-x sm:divide-y-0">
          <div className="px-4 py-4">
            <dt className="text-muted-foreground">Kontrol adresi</dt>
            <dd className="mt-2 font-mono text-[12px]">/api/health</dd>
          </div>
          <div className="px-4 py-4">
            <dt className="text-muted-foreground">Kontrol kapsamı</dt>
            <dd className="mt-2 font-medium">Uygulamanın yanıt vermesi</dd>
          </div>
        </dl>

        <div className="mt-7 flex flex-wrap items-center justify-between gap-4">
          <Button
            onClick={() => void onRefresh()}
            disabled={checking}
            className="h-10 gap-2 rounded-lg px-4 text-[12px]"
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
