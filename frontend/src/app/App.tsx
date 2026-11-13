import { ArrowLeft, FileQuestion } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { AppLayout } from '@/layout/AppLayout'
import { HealthPage } from '@/health/HealthPage'

export function App() {
  return (
    <AppLayout>
      {window.location.pathname === '/' ? (
        <HealthPage />
      ) : (
        <section className="rounded-xl border bg-card p-8">
          <FileQuestion className="mb-5 text-muted-foreground" aria-hidden="true" />
          <h1 className="text-2xl font-semibold">Sayfa bulunamadı</h1>
          <p className="mt-3 text-sm text-muted-foreground">
            Bu adreste kullanılabilir bir sayfa bulunmuyor.
          </p>
          <Button asChild className="mt-6">
            <a href="/">
              <ArrowLeft aria-hidden="true" />
              Genel bakışa dön
            </a>
          </Button>
        </section>
      )}
    </AppLayout>
  )
}
