import { useId } from 'react'
import {
  Blocks,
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
    <div className="flex h-full flex-col bg-[#102820] text-[#d8e6df]">
      <a
        href="/"
        onClick={onNavigate}
        aria-label="MEGA Maintenance System ana sayfa"
        className="flex items-center gap-3 border-b border-white/10 px-7 py-8 text-white"
      >
        <span className="flex size-10 items-center justify-center rounded-xl bg-[#4ed2a1] text-[#102820]">
          <Blocks size={23} strokeWidth={1.8} aria-hidden="true" />
        </span>
        <span>
          <span className="block text-[24px] leading-none font-bold tracking-[-1px]">MEGA</span>
          <span className="mt-1.5 block text-[10px] font-medium tracking-[0.04em] text-[#b0c7bc]">
            Maintenance System
          </span>
        </span>
      </a>

      <nav aria-label="Ana navigasyon" className="flex-1 px-4 py-7">
        <p className="mb-3 px-3 text-[10px] font-semibold tracking-[0.14em] text-[#9eb8aa]">
          ÇALIŞMA ALANI
        </p>
        <a
          href="/"
          onClick={onNavigate}
          aria-current={isOverview ? 'page' : undefined}
          className={`mb-4 flex min-h-11 items-center gap-3 rounded-lg px-3 text-[13px] font-medium transition-colors ${isOverview ? 'bg-[#24483a] text-[#8ce4bd]' : 'hover:bg-white/10'}`}
        >
          <LayoutDashboard size={18} aria-hidden="true" />
          Genel Bakış
          {isOverview && (
            <span className="ml-auto size-1.5 rounded-full bg-[#83dfb4]" aria-hidden="true" />
          )}
        </a>

        <p id={availabilityId} className="mb-3 px-3 text-[11px] leading-relaxed text-[#a9c0b4]">
          Aşağıdaki modüller henüz geliştirilmedi.
        </p>
        <ul className="space-y-1">
          {modules.map(({ label, icon: Icon }) => (
            <li key={label}>
              <button
                type="button"
                disabled
                aria-describedby={availabilityId}
                className="flex min-h-11 w-full items-center gap-3 rounded-lg px-3 text-left text-[13px] text-[#9eb5a9] disabled:cursor-not-allowed"
              >
                <Icon size={18} strokeWidth={1.7} aria-hidden="true" />
                {label}
              </button>
            </li>
          ))}
        </ul>
      </nav>

      <div className="mx-7 mb-7 border-t border-white/10 pt-5 text-[11px] leading-5 text-[#a9c0b4]">
        Envanter, bakım ve teknik servis
        <br />
        yönetimi için tek çalışma alanı.
      </div>
    </div>
  )
}
