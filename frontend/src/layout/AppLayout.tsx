import { useState, type ReactNode } from 'react'
import { ChevronRight, Menu, ShieldCheck } from 'lucide-react'
import { useAuth } from '@/auth/auth-context'
import { Button } from '@/components/ui/button'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetTitle,
  SheetTrigger,
} from '@/components/ui/sheet'
import { RouteLink } from '@/router/RouteLink'
import { useRouter } from '@/router/router-context'
import {
  equipmentListPath,
  fillingIslandDetailPath,
  fillingIslandListPath,
  getRouteTitle,
  isTerminalSubpath,
  resolveTerminalSubroute,
  ROUTES,
  terminalDetailPath,
  type AppRouteHref,
} from '@/router/routes'
import { readTerminalFilters, terminalListHref, terminalPathWithFilters } from '@/terminals/terminal-filters'
import { ThemeToggle } from '@/theme/ThemeToggle'
import { Navigation } from './Navigation'
import { Brand } from './Brand'

function MobileNavigation() {
  const [menuOpen, setMenuOpen] = useState(false)

  return (
    <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
      <SheetTrigger asChild>
        <Button variant="outline" size="icon" className="shrink-0 lg:hidden" aria-label="Menüyü aç">
          <Menu aria-hidden="true" />
        </Button>
      </SheetTrigger>
      <SheetContent className="border-0 p-0">
        <SheetTitle className="sr-only">Çalışma alanı menüsü</SheetTitle>
        <SheetDescription className="sr-only">
          Ana panel, terminaller, sistem durumu ve geliştirilmesi planlanan modüller.
        </SheetDescription>
        <Navigation onNavigate={() => setMenuOpen(false)} />
      </SheetContent>
    </Sheet>
  )
}

type Breadcrumb = { label: string; href: AppRouteHref }

function WorkspaceBreadcrumbs({ pilotPageTitle, pilotAncestors }: { pilotPageTitle?: string; pilotAncestors?: readonly Breadcrumb[] }) {
  const { pathname, search } = useRouter()
  const ancestors: { label: string; href: AppRouteHref }[] = []

  if (isTerminalSubpath(pathname)) {
    ancestors.push({ label: 'Terminaller', href: terminalListHref(search) })
    const route = resolveTerminalSubroute(pathname)
    if (pilotAncestors) {
      ancestors.push(...pilotAncestors)
    } else if (route.kind === 'equipment-list' || route.kind === 'equipment-detail') {
      const filters = readTerminalFilters(search)
      const { id, name } = route.terminal
      ancestors.push({ label: name, href: terminalPathWithFilters(terminalDetailPath(id), filters) })
      if (route.island) {
        ancestors.push({
          label: 'Dolum Adaları',
          href: terminalPathWithFilters(fillingIslandListPath(id), filters),
        })
      }
      if (route.island) {
        ancestors.push({
          label: route.island.name,
          href: terminalPathWithFilters(fillingIslandDetailPath(id, route.island.id), filters),
        })
      }
      if (route.kind === 'equipment-detail') {
        ancestors.push({
          label: 'Ekipmanlar',
          href: terminalPathWithFilters(equipmentListPath(id, route.island?.id), filters),
        })
      }
    }
  }

  return (
    <nav aria-label="Konum yolu" className="hidden min-w-0 text-[13px] lg:block">
      <ol className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <li className="text-muted-foreground">Çalışma Alanı</li>
        {ancestors.map(({ label, href }) => (
          <li key={href} className="flex min-w-0 max-w-full items-center gap-3">
            <ChevronRight className="size-3.5 shrink-0 text-muted-foreground" aria-hidden="true" />
            <RouteLink href={href} className="truncate font-semibold text-secondary-text underline underline-offset-2">
              {label}
            </RouteLink>
          </li>
        ))}
        <li className="flex min-w-0 max-w-full items-center gap-3">
          <ChevronRight className="size-3.5 shrink-0 text-muted-foreground" aria-hidden="true" />
          <span aria-current="page" className="truncate font-bold text-heading">{pilotPageTitle ?? getRouteTitle(pathname)}</span>
        </li>
      </ol>
    </nav>
  )
}

export function AppLayout({ children, pilotPageTitle, pilotAncestors }: {
  children: ReactNode; pilotPageTitle?: string; pilotAncestors?: readonly Breadcrumb[]
}) {
  const { pathname } = useRouter()
  const { session } = useAuth()

  return (
    <div className="min-h-dvh">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-[100] focus:rounded-md focus:bg-primary focus:px-4 focus:py-3 focus:text-sm focus:text-primary-foreground"
      >
        İçeriğe geç
      </a>
      <aside
        className="fixed inset-y-0 left-0 z-30 hidden w-[272px] overflow-y-auto border-r lg:block"
        aria-label="Çalışma alanı menüsü"
      >
        <Navigation />
      </aside>

      <div className="flex min-h-dvh flex-col lg:ml-[272px]">
        <header className="flex h-[72px] shrink-0 lg:h-[84px] items-center justify-between gap-4 border-b bg-card px-5 sm:px-8 lg:px-10">
          <div className="flex min-w-0 items-center gap-3">
            <MobileNavigation key={pathname} />
            <div className="lg:hidden">
              <Brand compact href={ROUTES.dashboard} />
            </div>
            <WorkspaceBreadcrumbs pilotPageTitle={pilotPageTitle} pilotAncestors={pilotAncestors} />
          </div>
          <div className="flex min-w-0 items-center gap-3">
            {session ? (
              <span className="hidden min-w-0 max-w-48 items-center gap-1.5 rounded-full border bg-accent px-3 py-1 text-[11px] font-bold text-secondary-text md:inline-flex">
                <ShieldCheck size={12} className="shrink-0" aria-hidden="true" />
                <span className="min-w-0 truncate">Pilot Oturumu · {session.userName}</span>
              </span>
            ) : null}
            <ThemeToggle />
          </div>
        </header>

        <main
          id="main-content"
          tabIndex={-1}
          className="mx-auto w-full max-w-[1440px] flex-1 px-5 py-6 focus:outline-none sm:px-8 lg:px-10 lg:py-10"
        >
          {children}
        </main>
        <footer className="mx-5 flex flex-wrap items-center justify-between gap-2 border-t py-5 text-[11px] text-muted-foreground sm:mx-8 lg:mx-10">
          <span>MEGA Maintenance System</span>
          <span>{pilotPageTitle ? 'Yerel pilot' : 'Prototip önizleme arayüzü — Demo Modu'}</span>
        </footer>
      </div>
    </div>
  )
}
