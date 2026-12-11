import { useEffect, useRef } from 'react'
import { ArrowLeft, FileQuestion } from 'lucide-react'
import { isTerminalId } from '@/api/terminals'
import { AuthProvider } from '@/auth/AuthProvider'
import { useAuth } from '@/auth/auth-context'
import { LoginPage } from '@/auth/LoginPage'
import { Button } from '@/components/ui/button'
import { DashboardPage } from '@/dashboard/DashboardPage'
import { HealthPage } from '@/health/HealthPage'
import { AppLayout } from '@/layout/AppLayout'
import { RouteLink } from '@/router/RouteLink'
import { RouterProvider } from '@/router/RouterProvider'
import { useRouter } from '@/router/router-context'
import {
  getRouteTitle,
  fillingIslandListPath,
  isTerminalSubpath,
  resolvePilotEquipmentRoute,
  resolvePilotFillingIslandRoute,
  resolveTerminalSubroute,
  ROUTES,
  type AppRoutePath,
  type TerminalSubpath,
} from '@/router/routes'
import { UnavailableFillingIslandPage } from '@/terminals/FillingIslandDetailPage'
import { PilotFillingIslandPage } from '@/terminals/PilotFillingIslandPage'
import { readTerminalFilters, terminalListHref, terminalPathWithFilters } from '@/terminals/terminal-filters'
import { UnavailableEquipmentPage } from '@/terminals/EquipmentDetailPage'
import { PilotEquipmentPage } from '@/terminals/PilotEquipmentPage'
import { PilotTerminalDetailPage, TerminalDetailPage } from '@/terminals/TerminalDetailPage'
import { TerminalListPage } from '@/terminals/TerminalListPage'

function AppRoutes() {
  const { pathname, navigate } = useRouter()
  const { session, checkingSession } = useAuth()
  const previousPath = useRef<string | null>(pathname)
  const terminalSegment = isTerminalSubpath(pathname) ? pathname.slice(ROUTES.terminals.length + 1) : ''
  const pilotTerminalId = isTerminalId(terminalSegment) ? terminalSegment.toLowerCase() : null
  const pilotIslandRoute = resolvePilotFillingIslandRoute(pathname)
  const pilotEquipmentRoute = resolvePilotEquipmentRoute(pathname)
  const hasPilotTitle = pilotTerminalId !== null || pilotIslandRoute !== null || pilotEquipmentRoute !== null
  const requiresSession =
    pathname === ROUTES.dashboard ||
    pathname === ROUTES.systemHealth ||
    pathname === ROUTES.terminals ||
    isTerminalSubpath(pathname)
  let redirect: AppRoutePath | null = null
  if (!checkingSession && !session && requiresSession) {
    redirect = ROUTES.login
  } else if (session && pathname === ROUTES.login) {
    redirect = ROUTES.dashboard
  }

  useEffect(() => {
    if (redirect) navigate(redirect, { replace: true })
  }, [navigate, redirect])

  useEffect(() => {
    if (checkingSession) return
    if (redirect) {
      previousPath.current = null
      return
    }
    if (!hasPilotTitle) {
      document.title = `${getRouteTitle(pathname)} | MEGA Maintenance System`
    }
    if (previousPath.current === pathname) return

    previousPath.current = pathname
    document.querySelector<HTMLElement>('#main-content h1')?.focus({ preventScroll: true })
  }, [checkingSession, hasPilotTitle, pathname, redirect])

  if (checkingSession) return <p role="status" className="p-6">Oturum kontrol ediliyor…</p>
  if (redirect) return null
  if (pathname === ROUTES.login) return <LoginPage />
  if (pilotTerminalId) return <PilotTerminalDetailPage key={pilotTerminalId} id={pilotTerminalId} />
  if (pilotIslandRoute) return <PilotFillingIslandPage key={pathname} {...pilotIslandRoute} />
  if (pilotEquipmentRoute) return <PilotEquipmentPage key={pathname} {...pilotEquipmentRoute} />

  return (
    <AppLayout pilotPageTitle={pathname === ROUTES.terminals ? 'Terminaller' : undefined}>
      <WorkspacePage pathname={pathname} signedIn={Boolean(session)} />
    </AppLayout>
  )
}

function WorkspacePage({ pathname, signedIn }: Readonly<{ pathname: string; signedIn: boolean }>) {
  if (pathname === ROUTES.dashboard) return <DashboardPage />
  if (pathname === ROUTES.systemHealth) return <HealthPage />
  if (pathname === ROUTES.terminals) return <TerminalListPage />
  if (isTerminalSubpath(pathname)) return <TerminalSubpage pathname={pathname} />

  return (
    <section className="surface p-8">
      <FileQuestion className="mb-5 text-muted-foreground" aria-hidden="true" />
      <h1 tabIndex={-1} className="text-2xl font-semibold">Sayfa bulunamadı</h1>
      <p className="mt-3 text-sm text-muted-foreground">
        Bu adreste kullanılabilir bir sayfa bulunmuyor.
      </p>
      <Button asChild className="mt-6">
        <RouteLink href={signedIn ? ROUTES.dashboard : ROUTES.login}>
          <ArrowLeft aria-hidden="true" />
          {signedIn ? 'Ana panele dön' : 'Giriş ekranına dön'}
        </RouteLink>
      </Button>
    </section>
  )
}

function TerminalSubpage({ pathname }: Readonly<{ pathname: TerminalSubpath }>) {
  const { search } = useRouter()
  const route = resolveTerminalSubroute(pathname)
  switch (route.kind) {
    case 'terminal':
      return <TerminalDetailPage terminal={route.terminal} />
    case 'islands':
      return <UnavailableFillingIslandPage href={terminalListHref(search)} label="Terminallere dön" />
    case 'island':
      return <UnavailableFillingIslandPage
        href={terminalPathWithFilters(fillingIslandListPath(route.terminal.id), readTerminalFilters(search))}
        label="Dolum adalarına dön"
      />
    case 'equipment-unavailable':
      return <UnavailableEquipmentPage href={terminalListHref(search)} />
  }
}

export function App() {
  return (
    <RouterProvider>
      <AuthProvider>
        <AppRoutes />
      </AuthProvider>
    </RouterProvider>
  )
}
