import {
  Activity,
  ArrowRight,
  Building2,
  CalendarClock,
  CheckCircle2,
  CircleAlert,
  CircleHelp,
  FlaskConical,
  HardDrive,
  Layers,
  LoaderCircle,
  RefreshCw,
  Unplug,
  Wrench,
} from 'lucide-react'
import { Button } from '@/components/ui/button'
import { useDemoAuth } from '@/auth/demo-auth-context'
import { useHealth } from '@/health/use-health'
import { useRouter } from '@/router/router-context'
import { ROUTES } from '@/router/routes'
import {
  DEMO_KPIS,
  DEMO_MAINTENANCE_RECORDS,
  DEMO_TERMINALS,
  type DemoTerminalSummary,
} from './demo-data'

const healthSummary = {
  checking: {
    label: 'Kontrol ediliyor',
    detail: 'Uygulama sunucusundan sağlık yanıtı bekleniyor.',
    icon: LoaderCircle,
    badgeClass: 'bg-muted text-heading',
  },
  healthy: {
    label: 'Bağlantı başarılı',
    detail: 'ASP.NET Core sunucusu /api/health ucuna yanıt verdi.',
    icon: CheckCircle2,
    badgeClass: 'bg-accent text-secondary-text',
  },
  unreachable: {
    label: "Backend'e ulaşılamıyor",
    detail: 'Sunucu yanıt vermedi; demo arayüzü çevrimdışı önizlemeye devam ediyor.',
    icon: Unplug,
    badgeClass: 'bg-red-50 text-red-800 dark:bg-red-950/50 dark:text-red-200',
  },
  unexpected: {
    label: 'Beklenmeyen yanıt',
    detail: 'Sunucu beklenen sağlık formatını döndürmedi.',
    icon: CircleHelp,
    badgeClass: 'bg-amber-50 text-amber-800 dark:bg-amber-950/50 dark:text-amber-200',
  },
}

const kpiIcons = {
  terminals: Building2,
  islands: Layers,
  assets: HardDrive,
  'open-work': Wrench,
} as const

function TerminalStatusBadge({ status, label }: { status: DemoTerminalSummary['status']; label: string }) {
  if (status === 'normal') {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-accent px-2.5 py-1 text-[11px] font-semibold text-secondary-text">
        <CheckCircle2 size={12} aria-hidden="true" />
        {label}
      </span>
    )
  }
  if (status === 'planned-maintenance') {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-muted px-2.5 py-1 text-[11px] font-semibold text-heading">
        <CalendarClock size={12} aria-hidden="true" />
        {label}
      </span>
    )
  }
  return (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-amber-50 px-2.5 py-1 text-[11px] font-semibold text-amber-900 dark:bg-amber-950/50 dark:text-amber-200">
      <CircleAlert size={12} aria-hidden="true" />
      {label}
    </span>
  )
}

export function DashboardPage() {
  const { session } = useDemoAuth()
  const { status, checkedAt, refresh } = useHealth()
  const { navigate } = useRouter()

  const health = healthSummary[status]
  const HealthIcon = health.icon
  const checking = status === 'checking'

  return (
    <>
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4 lg:mb-8">
        <div>
          <p className="mb-2 flex items-center gap-2 text-[11px] font-bold tracking-[0.12em] text-secondary-text">
            <Activity size={14} aria-hidden="true" /> ÇALIŞMA ALANI ÖZETİ
          </p>
          <h1 className="text-[30px] leading-tight sm:text-[38px]">Ana Panel</h1>
          <p className="mt-2 max-w-[620px] text-sm leading-6 text-muted-foreground">
            Hoş geldiniz, <strong className="text-heading">{session?.displayName}</strong> (
            {session?.roleLabel}). Terminaller, dolum adaları ve bakım kayıtlarının prototip
            özetini görüntülüyorsunuz.
          </p>
        </div>

        <div className="inline-flex items-center gap-2 rounded-lg border bg-accent px-3.5 py-2 text-[12px] font-bold text-secondary-text">
          <FlaskConical size={15} aria-hidden="true" />
          Örnek / Demo Veri (Prototip Modu)
        </div>
      </div>

      <div
        role="note"
        className="surface mb-6 flex flex-wrap items-center justify-between gap-4 border-l-4 border-l-brand px-5 py-4"
      >
        <div className="min-w-0">
          <p className="text-[13px] font-bold text-heading">
            Prototip Önizleme Notu — Gerçek Müşteri Verisi Değildir
          </p>
          <p className="mt-1 text-[12px] leading-5 text-muted-foreground">
            Aşağıdaki terminal, dolum adası ve bakım rakamları sentetik örneklerdir. Backend iş
            yetkileri ve üretim veritabanı erişimi kapalı tutulmaya devam eder.
          </p>
        </div>
        <a
          href={ROUTES.systemHealth}
          onClick={(event) => {
            event.preventDefault()
            navigate(ROUTES.systemHealth)
          }}
          className="inline-flex items-center gap-1.5 text-[12px] font-bold text-secondary-text hover:underline"
        >
          Sistem bağlantısı detayları
          <ArrowRight size={14} aria-hidden="true" />
        </a>
      </div>

      <section aria-label="Örnek özet göstergeleri" className="mb-6 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {DEMO_KPIS.map((item) => {
          const Icon = kpiIcons[item.id as keyof typeof kpiIcons] ?? Activity
          return (
            <article key={item.id} className="surface p-5">
              <div className="flex items-start justify-between gap-3">
                <span className="flex size-10 items-center justify-center rounded-xl bg-accent text-brand dark:text-primary">
                  <Icon size={18} aria-hidden="true" />
                </span>
                <span className="rounded-md bg-muted px-2 py-0.5 text-[10px] font-bold tracking-wide text-secondary-text">
                  ÖRNEK
                </span>
              </div>
              <p className="mt-4 text-[12px] font-medium text-muted-foreground">{item.label}</p>
              <p className="mt-1 text-[30px] font-bold leading-none text-heading">{item.value}</p>
              <p className="mt-2 text-[11px] text-muted-foreground">{item.note}</p>
            </article>
          )
        })}
      </section>

      <section
        aria-labelledby="dashboard-health-title"
        className="surface mb-6 flex flex-wrap items-center justify-between gap-4 border-t-[3px] border-t-brand p-5 sm:p-6"
      >
        <div className="flex min-w-0 items-center gap-4">
          <span
            className={`flex size-12 shrink-0 items-center justify-center rounded-xl ${health.badgeClass}`}
          >
            <HealthIcon
              size={22}
              className={checking ? 'animate-spin motion-reduce:animate-none' : ''}
              aria-hidden="true"
            />
          </span>
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <h2 id="dashboard-health-title" className="text-base">
                Backend Sağlık Durumu
              </h2>
              <span className="rounded-md bg-muted px-2 py-0.5 font-mono text-[11px] text-heading">
                /api/health
              </span>
            </div>
            <p role="status" aria-live="polite" className="mt-1 text-[13px] text-muted-foreground">
              <strong className="text-heading">{health.label}:</strong> {health.detail}
              {checkedAt
                ? ` (Son kontrol: ${new Intl.DateTimeFormat('tr-TR', {
                    hour: '2-digit',
                    minute: '2-digit',
                    second: '2-digit',
                  }).format(checkedAt)})`
                : ''}
            </p>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          <Button
            variant="outline"
            onClick={() => void refresh()}
            disabled={checking}
            className="gap-2 text-[13px]"
          >
            <RefreshCw
              size={14}
              className={checking ? 'animate-spin motion-reduce:animate-none' : ''}
              aria-hidden="true"
            />
            {checking ? 'Kontrol ediliyor…' : 'Yeniden kontrol et'}
          </Button>
          <Button asChild>
            <a
              href={ROUTES.systemHealth}
              onClick={(event) => {
                event.preventDefault()
                navigate(ROUTES.systemHealth)
              }}
            >
              Bağlantı Ekranı
              <ArrowRight aria-hidden="true" />
            </a>
          </Button>
        </div>
      </section>

      <div className="grid gap-6 xl:grid-cols-[1.15fr_0.85fr]">
        <section aria-labelledby="demo-terminals-title" className="surface p-6">
          <div className="mb-5 flex flex-wrap items-center justify-between gap-3 border-b pb-4">
            <div>
              <h2 id="demo-terminals-title" className="text-base">
                Terminal ve Dolum Adası Özeti (Örnek)
              </h2>
              <p className="mt-1 text-[12px] text-muted-foreground">
                Sonraki adımda Terminal → Dolum Adası → Ekipman detay ekranlarına bağlanacak yapı.
              </p>
            </div>
            <span className="rounded-md bg-accent px-2.5 py-1 text-[10px] font-bold text-secondary-text">
              ÖRNEK LİSTE
            </span>
          </div>

          <div className="space-y-3">
            {DEMO_TERMINALS.map((terminal) => (
              <div
                key={terminal.id}
                className="flex flex-wrap items-center justify-between gap-3 rounded-xl border bg-background/60 px-4 py-3.5"
              >
                <div className="min-w-0">
                  <p className="text-[14px] font-semibold text-heading">{terminal.name}</p>
                  <p className="mt-1 text-[12px] text-muted-foreground">
                    {terminal.region} · {terminal.islandCount} dolum adası · {terminal.assetCount}{' '}
                    ekipman
                  </p>
                </div>
                <TerminalStatusBadge status={terminal.status} label={terminal.statusLabel} />
              </div>
            ))}
          </div>
        </section>

        <section aria-labelledby="demo-maintenance-title" className="surface p-6">
          <div className="mb-5 flex flex-wrap items-center justify-between gap-3 border-b pb-4">
            <div>
              <h2 id="demo-maintenance-title" className="text-base">
                Yaklaşan Bakım ve Servis Kayıtları (Örnek)
              </h2>
              <p className="mt-1 text-[12px] text-muted-foreground">
                Örnek iş kalemleri — resmî MEGA servis prosedürleri henüz eklenmedi.
              </p>
            </div>
            <span className="rounded-md bg-accent px-2.5 py-1 text-[10px] font-bold text-secondary-text">
              ÖRNEK
            </span>
          </div>

          <div className="space-y-3">
            {DEMO_MAINTENANCE_RECORDS.map((record) => (
              <article
                key={record.id}
                className="rounded-xl border bg-background/60 p-4"
              >
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span className="font-mono text-[11px] font-bold text-secondary-text">
                    {record.code} · {record.kind}
                  </span>
                  <span className="rounded-md bg-muted px-2 py-0.5 text-[11px] font-semibold text-heading">
                    {record.statusLabel}
                  </span>
                </div>
                <p className="mt-2 text-[13px] font-semibold text-heading">{record.title}</p>
                <p className="mt-1 text-[12px] text-muted-foreground">
                  {record.terminalName} · {record.islandLabel}
                </p>
                <p className="mt-2 text-[11px] text-muted-foreground">
                  Planlanan tarih: {record.scheduledDate}
                </p>
              </article>
            ))}
          </div>
        </section>
      </div>
    </>
  )
}
