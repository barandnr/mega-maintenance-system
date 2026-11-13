import { useState, type ReactNode } from 'react'
import { ChevronRight, Menu } from 'lucide-react'
import { Button } from '@/components/ui/button'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetTitle,
  SheetTrigger,
} from '@/components/ui/sheet'
import { ThemeToggle } from '@/theme/ThemeToggle'
import { Navigation } from './Navigation'

export function AppLayout({ children }: { children: ReactNode }) {
  const [menuOpen, setMenuOpen] = useState(false)

  return (
    <div className="min-h-dvh">
      <a
        href="#main-content"
        className="fixed top-3 left-3 z-[100] -translate-y-24 rounded-md bg-primary px-4 py-3 text-sm text-primary-foreground focus:translate-y-0"
      >
        İçeriğe geç
      </a>
      <aside
        className="fixed inset-y-0 left-0 z-30 hidden w-[252px] overflow-y-auto lg:block"
        aria-label="Çalışma alanı menüsü"
      >
        <Navigation />
      </aside>

      <div className="lg:ml-[252px]">
        <header className="flex h-[76px] items-center justify-between gap-4 border-b bg-card px-5 sm:px-8 lg:px-10">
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
              <SheetContent className="border-0 bg-[#102820] p-0 text-white">
                <SheetTitle className="sr-only">Çalışma alanı menüsü</SheetTitle>
                <SheetDescription className="sr-only">
                  Genel bakış ve geliştirilmesi planlanan modüller.
                </SheetDescription>
                <Navigation onNavigate={() => setMenuOpen(false)} />
              </SheetContent>
            </Sheet>
            <div className="flex min-w-0 items-center gap-2 text-[12px] sm:gap-3">
              <span className="hidden text-muted-foreground sm:inline">Çalışma Alanı</span>
              <ChevronRight
                className="hidden size-3.5 text-muted-foreground sm:block"
                aria-hidden="true"
              />
              <span className="truncate font-medium">
                {window.location.pathname === '/' ? 'Genel Bakış' : 'Sayfa bulunamadı'}
              </span>
            </div>
          </div>
          <div className="flex items-center gap-3">
            <span className="hidden border-r pr-4 text-[11px] text-muted-foreground md:inline">
              MEGA Maintenance System
            </span>
            <ThemeToggle />
          </div>
        </header>

        <main
          id="main-content"
          tabIndex={-1}
          className="mx-auto max-w-[1460px] px-5 py-8 focus:outline-none sm:px-8 lg:px-10 lg:py-10"
        >
          {children}
        </main>
        <footer className="mx-5 flex flex-wrap items-center justify-between gap-2 border-t py-5 text-[11px] text-muted-foreground sm:mx-8 lg:mx-10">
          <span>MEGA Maintenance System</span>
          <span>İlk arayüz altyapısı</span>
        </footer>
      </div>
    </div>
  )
}
