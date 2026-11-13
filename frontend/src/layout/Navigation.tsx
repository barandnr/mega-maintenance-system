import { useId } from 'react'
import {
  Building2,
  ClipboardList,
  Cog,
  FileChartColumn,
  HardDrive,
  LayoutDashboard,
  ListChecks,
  MonitorCog,
  Wrench,
} from 'lucide-react'
import { Brand } from './Brand'

const modules = [
  { label: 'Terminaller', icon: Building2 },
  { label: 'Fiziksel Envanter', icon: HardDrive },
  { label: 'Yazılım Envanteri', icon: MonitorCog },
  { label: 'Servis Talepleri', icon: ClipboardList },
  { label: 'İş Emirleri', icon: Wrench },
  { label: 'Bakım Planları', icon: ListChecks },
  { label: 'Raporlar', icon: FileChartColumn },
  { label: 'Ayarlar', icon: Cog },
]

export function Navigation({ onNavigate }: { onNavigate?: () => void }) {
  const isOverview = window.location.pathname === '/'
  const availabilityId = useId()

  return (
    <div className="sidebar">
      <div className="border-b px-7 py-7">
        <Brand onNavigate={onNavigate} />
      </div>

      <nav aria-label="Ana navigasyon" className="flex-1 px-4 py-6">
        <p className="mb-3 px-4 text-[11px] font-bold tracking-[0.12em] text-secondary-text">
          ÇALIŞMA ALANI
        </p>
        <a
          href="/"
          onClick={onNavigate}
          aria-current={isOverview ? 'page' : undefined}
          className="navigation-link mb-6"
        >
          <LayoutDashboard size={18} aria-hidden="true" />
          Genel Bakış
        </a>

        <p id={availabilityId} className="mb-3 px-4 text-[11px] leading-5 text-muted-foreground">
          Aşağıdaki modüller henüz geliştirilmedi.
        </p>
        <ul className="space-y-1.5">
          {modules.map(({ label, icon: Icon }) => (
            <li key={label}>
              <button
                type="button"
                disabled
                aria-describedby={availabilityId}
                className="flex min-h-11 w-full items-center gap-3 rounded-lg px-4 text-left text-[13px] disabled:cursor-not-allowed"
              >
                <Icon size={18} strokeWidth={1.7} aria-hidden="true" />
                {label}
              </button>
            </li>
          ))}
        </ul>
      </nav>

      <div className="mx-7 mb-7 border-t pt-5 text-[11px] leading-5 text-secondary-text">
        Envanter · Bakım · Teknik servis
      </div>
    </div>
  )
}
