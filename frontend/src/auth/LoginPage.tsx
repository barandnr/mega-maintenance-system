import { useId, useState, type FormEvent } from 'react'
import {
  AlertCircle,
  Eye,
  EyeOff,
  FlaskConical,
  LogIn,
  ShieldCheck,
  Sparkles,
} from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Brand } from '@/layout/Brand'
import { ThemeToggle } from '@/theme/ThemeToggle'
import { ROUTES } from '@/router/routes'
import { useRouter } from '@/router/router-context'
import { DEMO_ROLES, type DemoRoleOption } from './demo-auth'
import { useDemoAuth } from './demo-auth-context'

export function LoginPage() {
  const { signInDemo } = useDemoAuth()
  const { navigate } = useRouter()
  const [userName, setUserName] = useState('')
  const [secretInput, setSecretInput] = useState('')
  const [showSecret, setShowSecret] = useState(false)
  const [roleId, setRoleId] = useState<DemoRoleOption['id']>('mega-personnel')
  const [submitted, setSubmitted] = useState(false)
  const nameMissing = !userName.trim()
  const codeMissing = !secretInput.trim()
  const nameInvalid = submitted && nameMissing
  const codeInvalid = submitted && codeMissing

  const userNameId = useId()
  const passwordId = useId()
  const roleSelectId = useId()
  const demoNoticeId = useId()
  const profileHelpId = useId()
  const nameErrorId = useId()
  const codeErrorId = useId()

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (nameMissing || codeMissing) {
      setSubmitted(true)
      return
    }
    signInDemo(userName, roleId)
    navigate(ROUTES.dashboard)
  }

  const handleQuickDemo = () => {
    signInDemo('Demo Operatör', roleId)
    navigate(ROUTES.dashboard)
  }

  return (
    <div className="flex min-h-dvh flex-col bg-background">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-[100] focus:rounded-md focus:bg-primary focus:px-4 focus:py-3 focus:text-sm focus:text-primary-foreground"
      >
        İçeriğe geç
      </a>
      <header className="flex min-h-[76px] flex-wrap items-center justify-between gap-3 border-b bg-card px-5 py-3 sm:px-8 lg:px-12">
        <Brand href={ROUTES.login} />
        <div className="flex items-center gap-3">
          <span className="inline-flex items-center gap-1.5 rounded-full border bg-accent px-3 py-1 text-[11px] font-bold text-secondary-text">
            <FlaskConical size={13} aria-hidden="true" />
            Prototip Demo Modu
          </span>
          <ThemeToggle />
        </div>
      </header>

      <main
        id="main-content"
        tabIndex={-1}
        className="mx-auto flex w-full max-w-[1160px] flex-1 items-center px-5 py-8 focus:outline-none sm:px-8 lg:px-12"
      >
        <div className="grid w-full min-w-0 grid-cols-1 items-stretch gap-6 lg:grid-cols-[1.05fr_0.95fr] lg:gap-10">
          <section className="surface flex flex-col justify-between p-6 sm:p-8 lg:p-10">
            <div>
              <p className="mb-3 flex items-center gap-2 text-[11px] font-bold tracking-[0.12em] text-secondary-text">
                <ShieldCheck size={15} aria-hidden="true" />
                ENDÜSTRİYEL ENVANTER VE BAKIM PLATFORMU
              </p>
              <h1 tabIndex={-1} className="text-[28px] leading-tight sm:text-[36px]">
                MEGA Çalışma Alanı Prototipi
              </h1>
              <p className="mt-4 text-sm leading-7 text-muted-foreground">
                Terminal, dolum adası, fiziksel ekipman, bakım planı ve teknik servis ekranlarını
                aşamalı olarak doğrulamak için hazırlanmış arayüz önizlemesi.
              </p>

              <div
                id={demoNoticeId}
                role="note"
                className="mt-6 rounded-xl border bg-accent/70 p-4 text-[13px] leading-6 text-foreground"
              >
                <p className="flex items-center gap-2 font-bold text-heading">
                  <FlaskConical size={16} aria-hidden="true" />
                  Demo Modu Bildirimi
                </p>
                <p className="mt-1.5 text-muted-foreground">
                  Bu ekran yalnızca görsel arayüz prototipidir. Gerçek kimlik doğrulaması
                  yapılmaz; sunucu oturumu, veritabanı yetkisi veya müşteri verisi açılmaz.
                </p>
              </div>
            </div>

            <dl className="mt-8 grid gap-4 border-t pt-6 text-[12px] sm:grid-cols-2">
              <div>
                <dt className="text-muted-foreground">Güvenlik sınırı</dt>
                <dd className="mt-1 font-semibold text-heading">
                  Üretim yetkileri kapalı (Default-Deny)
                </dd>
              </div>
              <div>
                <dt className="text-muted-foreground">Sonraki adımlar</dt>
                <dd className="mt-1 font-semibold text-heading">
                  Terminal → Dolum Adası → Ekipman
                </dd>
              </div>
            </dl>
          </section>

          <section
            aria-labelledby="login-heading"
            className="surface border-t-[3px] border-t-brand p-6 sm:p-8 lg:p-10"
          >
            <div className="mb-6">
              <span className="inline-flex items-center gap-1.5 rounded-md bg-accent px-2.5 py-1 text-[11px] font-bold text-secondary-text">
                ÖNİZLEME GİRİŞİ
              </span>
              <h2 id="login-heading" className="mt-3 text-2xl">
                Oturum Başlat (Demo)
              </h2>
              <p className="mt-1.5 text-[13px] leading-6 text-muted-foreground">
                Ana paneli görüntülemek için örnek bir kullanıcı adı girin veya tek tıkla demo
                oturumunu açın.
              </p>
            </div>

            <form onSubmit={handleSubmit} noValidate aria-describedby={demoNoticeId}>
              <div className="space-y-4">
                <div>
                  <label
                    htmlFor={userNameId}
                    className="mb-1.5 block text-[13px] font-semibold text-heading"
                  >
                    Kullanıcı adı (Örnek)
                  </label>
                  <input
                    id={userNameId}
                    name="userName"
                    type="text"
                    autoComplete="off"
                    value={userName}
                    onChange={(event) => setUserName(event.target.value)}
                    placeholder="Örn. demo.tekniker"
                    aria-invalid={nameInvalid || undefined}
                    aria-describedby={nameInvalid ? nameErrorId : undefined}
                    className="h-11 w-full rounded-lg border bg-card px-3.5 text-sm text-foreground placeholder:text-muted-foreground"
                  />
                </div>

                <div>
                  <label
                    htmlFor={passwordId}
                    className="mb-1.5 block text-[13px] font-semibold text-heading"
                  >
                    Demo giriş kodu
                  </label>
                  <div className="relative">
                    <input
                      id={passwordId}
                      name="demoCode"
                      type={showSecret ? 'text' : 'password'}
                      autoComplete="off"
                      value={secretInput}
                      onChange={(event) => setSecretInput(event.target.value)}
                      placeholder="Örnek herhangi bir metin"
                      aria-invalid={codeInvalid || undefined}
                      aria-describedby={codeInvalid ? codeErrorId : undefined}
                      className="h-11 w-full rounded-lg border bg-card pr-12 pl-3.5 text-sm text-foreground placeholder:text-muted-foreground"
                    />
                    <button
                      type="button"
                      onClick={() => setShowSecret((current) => !current)}
                      aria-label={showSecret ? 'Giriş kodunu gizle' : 'Giriş kodunu göster'}
                      className="absolute top-1.5 right-1.5 flex size-8 items-center justify-center rounded-md text-muted-foreground hover:bg-accent hover:text-heading"
                    >
                      {showSecret ? (
                        <EyeOff size={16} aria-hidden="true" />
                      ) : (
                        <Eye size={16} aria-hidden="true" />
                      )}
                    </button>
                  </div>
                </div>

                <div>
                  <label
                    htmlFor={roleSelectId}
                    className="mb-1.5 block text-[13px] font-semibold text-heading"
                  >
                    Örnek görünüm profili
                  </label>
                  <select
                    id={roleSelectId}
                    aria-describedby={profileHelpId}
                    value={roleId}
                    onChange={(event) => setRoleId(event.target.value as DemoRoleOption['id'])}
                    className="h-11 w-full rounded-lg border bg-card px-3.5 text-sm text-foreground"
                  >
                    {DEMO_ROLES.map((role) => (
                      <option key={role.id} value={role.id}>
                        {role.label}
                      </option>
                    ))}
                  </select>
                  <p id={profileHelpId} className="mt-1.5 text-[12px] text-muted-foreground">
                    Her iki profil de aynı sentetik verileri gösterir. Seçim yalnızca profil etiketini değiştirir.
                  </p>
                </div>
              </div>

              {nameInvalid || codeInvalid ? (
                <div
                  role="alert"
                  className="mt-4 flex items-start gap-2 rounded-lg border border-red-300 bg-red-50 px-3.5 py-2.5 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950/50 dark:text-red-200"
                >
                  <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
                  <div>
                    {nameInvalid && <p id={nameErrorId}>Lütfen örnek bir kullanıcı adı girin veya hızlı demo girişini kullanın.</p>}
                    {codeInvalid && <p id={codeErrorId}>Lütfen form doğrulaması için boş olmayan bir demo giriş metni yazın.</p>}
                  </div>
                </div>
              ) : null}

              <div className="mt-6 flex flex-col gap-3">
                <Button type="submit" className="h-auto min-h-11 w-full whitespace-normal">
                  <LogIn aria-hidden="true" />
                  Demo Oturumu ile Giriş Yap
                </Button>
                <Button type="button" variant="outline" className="h-auto min-h-11 w-full whitespace-normal" onClick={handleQuickDemo}>
                  <Sparkles aria-hidden="true" />
                  Tek Tıkla Örnek Giriş (Demo Operatör)
                </Button>
              </div>
            </form>
          </section>
        </div>
      </main>
    </div>
  )
}
