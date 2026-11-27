import { useState, type ReactNode } from 'react'
import { ChevronRight, FlaskConical, Menu } from 'lucide-react'
import { useDemoAuth } from '@/auth/demo-auth-context'
import { Button } from '@/components/ui/button'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetTitle,
  SheetTrigger,
} from '@/components/ui/sheet'
import { useRouter } from '@/router/router-context'
import { getRouteTitle, ROUTES } from '@/router/routes'
import { ThemeToggle } from '@/theme/ThemeToggle'
import { Navigation } from './Navigation'
import { Brand } from './Brand'

export function AppLayout({ children }: { children: ReactNode }) {
  const [menuOpen, setMenuOpen] = useState(false)
  const { pathname } = useRouter()
  const { session } = useDemoAuth()
  const pageTitle = getRouteTitle(pathname)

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
            <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
              <SheetTrigger asChild>
                <Button
                  variant="outline"
                  size="icon"
                  className="shrink-0 lg:hidden"
                  aria-label="Menüyü aç"
                >
                  <Menu aria-hidden="true" />
                </Button>
              </SheetTrigger>
              <SheetContent className="border-0 p-0">
                <SheetTitle className="sr-only">Çalışma alanı menüsü</SheetTitle>
                <SheetDescription className="sr-only">
                  Ana panel, sistem durumu ve geliştirilmesi planlanan modüller.
                </SheetDescription>
                <Navigation onNavigate={() => setMenuOpen(false)} />
              </SheetContent>
            </Sheet>
            <div className="lg:hidden">
              <Brand compact href={ROUTES.dashboard} />
            </div>
            <div className="hidden min-w-0 items-center gap-3 text-[13px] lg:flex">
              <span className="text-muted-foreground">Çalışma Alanı</span>
              <ChevronRight className="size-3.5 text-muted-foreground" aria-hidden="true" />
              <span className="truncate font-bold text-heading">{pageTitle}</span>
            </div>
          </div>
          <div className="flex items-center gap-3">
            {session ? (
              <span className="hidden items-center gap-1.5 rounded-full border bg-accent px-3 py-1 text-[11px] font-bold text-secondary-text md:inline-flex">
                <FlaskConical size={12} aria-hidden="true" />
                Demo Oturum · {session.displayName}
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
          <span>Prototip önizleme arayüzü — Demo Modu</span>
        </footer>
      </div>
    </div>
  )
}
