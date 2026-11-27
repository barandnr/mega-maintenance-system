import { useId, type MouseEvent } from 'react'
import {
  Activity,
  Building2,
  ClipboardList,
  Cog,
  FileChartColumn,
  HardDrive,
  LayoutDashboard,
  ListChecks,
  LogOut,
  MonitorCog,
  Wrench,
} from 'lucide-react'
import { useDemoAuth } from '@/auth/demo-auth-context'
import { Button } from '@/components/ui/button'
import { useRouter } from '@/router/router-context'
import { ROUTES } from '@/router/routes'
import { Brand } from './Brand'

const activeRoutes = [
  { label: 'Ana Panel', href: ROUTES.dashboard, icon: LayoutDashboard },
  { label: 'Sistem Durumu', href: ROUTES.systemHealth, icon: Activity },
] as const

const plannedModules = [
  { label: 'Terminaller', icon: Building2 },
  { label: 'Fiziksel Envanter', icon: HardDrive },
  { label: 'Yazılım Envanteri', icon: MonitorCog },
  { label: 'Servis Talepleri', icon: ClipboardList },
  { label: 'İş Emirleri', icon: Wrench },
  { label: 'Bakım Planları', icon: ListChecks },
  { label: 'Raporlar', icon: FileChartColumn },
  { label: 'Ayarlar', icon: Cog },
] as const

export function Navigation({ onNavigate }: { onNavigate?: () => void }) {
  const { pathname, navigate } = useRouter()
  const { session, signOutDemo } = useDemoAuth()
  const availabilityId = useId()

  const handleLinkClick = (href: string) => (event: MouseEvent<HTMLAnchorElement>) => {
    event.preventDefault()
    navigate(href)
    onNavigate?.()
  }

  const handleSignOut = () => {
    signOutDemo()
    navigate(ROUTES.login, { replace: true })
    onNavigate?.()
  }

  return (
    <div className="sidebar">
      <div className="border-b px-7 py-7">
        <Brand href={ROUTES.dashboard} onNavigate={onNavigate} />
      </div>

      <nav aria-label="Ana navigasyon" className="flex-1 px-4 py-6">
        <p className="mb-3 px-4 text-[11px] font-bold tracking-[0.12em] text-secondary-text">
          ÇALIŞMA ALANI
        </p>

        <ul className="mb-6 space-y-1.5">
          {activeRoutes.map(({ label, href, icon: Icon }) => (
            <li key={href}>
              <a
                href={href}
                onClick={handleLinkClick(href)}
                aria-current={pathname === href ? 'page' : undefined}
                className="navigation-link"
              >
                <Icon size={18} aria-hidden="true" />
                {label}
              </a>
            </li>
          ))}
        </ul>

        <p id={availabilityId} className="mb-3 px-4 text-[11px] leading-5 text-muted-foreground">
          Aşağıdaki modüller sonraki adımlarda açılacaktır.
        </p>
        <ul className="space-y-1.5">
          {plannedModules.map(({ label, icon: Icon }) => (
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

      <div className="mx-5 mb-6 space-y-3 border-t pt-5">
        {session ? (
          <div className="rounded-xl border bg-background/70 px-3.5 py-3">
            <div className="flex items-center justify-between gap-2">
              <p className="truncate text-[12px] font-bold text-heading">{session.displayName}</p>
              <span className="rounded bg-accent px-1.5 py-0.5 text-[10px] font-bold text-secondary-text">
                DEMO
              </span>
            </div>
            <p className="mt-0.5 truncate text-[11px] text-muted-foreground">{session.roleLabel}</p>
            <Button
              type="button"
              variant="outline"
              onClick={handleSignOut}
              className="mt-3 h-9 w-full justify-center gap-2 text-[12px]"
            >
              <LogOut size={14} aria-hidden="true" />
              Çıkış Yap (Demo)
            </Button>
          </div>
        ) : null}
        <p className="px-2 text-[11px] leading-5 text-secondary-text">
          Envanter · Bakım · Teknik servis
        </p>
      </div>
    </div>
  )
}
