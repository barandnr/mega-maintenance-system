import { useEffect } from 'react'
import { ArrowLeft, FileQuestion } from 'lucide-react'
import { DemoAuthProvider } from '@/auth/DemoAuthProvider'
import { useDemoAuth } from '@/auth/demo-auth-context'
import { LoginPage } from '@/auth/LoginPage'
import { Button } from '@/components/ui/button'
import { DashboardPage } from '@/dashboard/DashboardPage'
import { HealthPage } from '@/health/HealthPage'
import { AppLayout } from '@/layout/AppLayout'
import { RouterProvider } from '@/router/RouterProvider'
import { useRouter } from '@/router/router-context'
import { ROUTES } from '@/router/routes'

function AppRoutes() {
  const { pathname, navigate } = useRouter()
  const { session } = useDemoAuth()

  useEffect(() => {
    if (!session && (pathname === ROUTES.dashboard || pathname === ROUTES.systemHealth)) {
      navigate(ROUTES.login, { replace: true })
    } else if (session && pathname === ROUTES.login) {
      navigate(ROUTES.dashboard, { replace: true })
    }
  }, [navigate, pathname, session])

  if (pathname === ROUTES.login) {
    if (session) return null
    return <LoginPage />
  }

  if (!session && (pathname === ROUTES.dashboard || pathname === ROUTES.systemHealth)) {
    return null
  }

  const returnHref = session ? ROUTES.dashboard : ROUTES.login
  const returnLabel = session ? 'Ana panele dön' : 'Giriş ekranına dön'

  return (
    <AppLayout>
      {pathname === ROUTES.dashboard ? (
        <DashboardPage />
      ) : pathname === ROUTES.systemHealth ? (
        <HealthPage />
      ) : (
        <section className="surface p-8">
          <FileQuestion className="mb-5 text-muted-foreground" aria-hidden="true" />
          <h1 className="text-2xl font-semibold">Sayfa bulunamadı</h1>
          <p className="mt-3 text-sm text-muted-foreground">
            Bu adreste kullanılabilir bir sayfa bulunmuyor.
          </p>
          <Button asChild className="mt-6">
            <a
              href={returnHref}
              onClick={(event) => {
                event.preventDefault()
                navigate(returnHref)
              }}
            >
              <ArrowLeft aria-hidden="true" />
              {returnLabel}
            </a>
          </Button>
        </section>
      )}
    </AppLayout>
  )
}

export function App() {
  return (
    <RouterProvider>
      <DemoAuthProvider>
        <AppRoutes />
      </DemoAuthProvider>
    </RouterProvider>
  )
}
