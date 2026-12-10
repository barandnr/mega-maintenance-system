import { useId, useState, type FormEvent } from 'react'
import {
  AlertCircle,
  Eye,
  EyeOff,
  FlaskConical,
  LogIn,
  ShieldCheck,
} from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Brand } from '@/layout/Brand'
import { ThemeToggle } from '@/theme/ThemeToggle'
import { ROUTES } from '@/router/routes'
import { useAuth } from './auth-context'

export function LoginPage() {
  const { signIn } = useAuth()
  const [userName, setUserName] = useState('')
  const [secretInput, setSecretInput] = useState('')
  const [showSecret, setShowSecret] = useState(false)
  const [submitted, setSubmitted] = useState(false)
  const [signingIn, setSigningIn] = useState(false)
  const [error, setError] = useState('')
  const nameMissing = !userName.trim()
  const passwordMissing = !secretInput
  const nameInvalid = submitted && nameMissing
  const passwordInvalid = submitted && passwordMissing

  const userNameId = useId()
  const passwordId = useId()
  const pilotNoticeId = useId()
  const nameErrorId = useId()
  const passwordErrorId = useId()

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (signingIn) return
    setSubmitted(true)
    setError('')
    if (nameMissing || passwordMissing) return
    setSigningIn(true)
    try {
      if (!(await signIn(userName.trim(), secretInput))) {
        setError('Kullanıcı adı veya parola hatalı.')
      }
    } catch {
      setError('Giriş şu anda yapılamıyor. Lütfen tekrar deneyin.')
    } finally {
      setSubmitted(false)
      setSecretInput('')
      setShowSecret(false)
      setSigningIn(false)
    }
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
            Pilot Ortamı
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
                id={pilotNoticeId}
                role="note"
                className="mt-6 rounded-xl border bg-accent/70 p-4 text-[13px] leading-6 text-foreground"
              >
                <p className="flex items-center gap-2 font-bold text-heading">
                  <FlaskConical size={16} aria-hidden="true" />
                  Pilot Ortamı
                </p>
                <p className="mt-1.5 text-muted-foreground">
                  Pilot hesabıyla giriş yapabilirsiniz. Envanter ve bakım ekranları örnek veri gösterir.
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
                PİLOT GİRİŞİ
              </span>
              <h2 id="login-heading" className="mt-3 text-2xl">
                Oturum Başlat
              </h2>
              <p className="mt-1.5 text-[13px] leading-6 text-muted-foreground">
                Ana paneli açmak için pilot hesabınızla giriş yapın.
              </p>
            </div>

            <form onSubmit={handleSubmit} noValidate aria-describedby={pilotNoticeId}>
              <div className="space-y-4">
                <div>
                  <label
                    htmlFor={userNameId}
                    className="mb-1.5 block text-[13px] font-semibold text-heading"
                  >
                    Kullanıcı adı
                  </label>
                  <input
                    id={userNameId}
                    name="userName"
                    type="text"
                    autoComplete="username"
                    maxLength={256}
                    value={userName}
                    onChange={(event) => { setUserName(event.target.value); setError('') }}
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
                    Parola
                  </label>
                  <div className="relative">
                    <input
                      id={passwordId}
                      name="password"
                      type={showSecret ? 'text' : 'password'}
                      autoComplete="current-password"
                      maxLength={1024}
                      value={secretInput}
                      onChange={(event) => { setSecretInput(event.target.value); setError('') }}
                      aria-invalid={passwordInvalid || undefined}
                      aria-describedby={passwordInvalid ? passwordErrorId : undefined}
                      className="h-11 w-full rounded-lg border bg-card pr-12 pl-3.5 text-sm text-foreground placeholder:text-muted-foreground"
                    />
                    <button
                      type="button"
                      onClick={() => setShowSecret((current) => !current)}
                      aria-label={showSecret ? 'Parolayı gizle' : 'Parolayı göster'}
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

              </div>

              {nameInvalid || passwordInvalid || error ? (
                <div
                  role="alert"
                  className="mt-4 flex items-start gap-2 rounded-lg border border-red-300 bg-red-50 px-3.5 py-2.5 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950/50 dark:text-red-200"
                >
                  <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
                  <div>
                    {nameInvalid && <p id={nameErrorId}>Kullanıcı adınızı girin.</p>}
                    {passwordInvalid && <p id={passwordErrorId}>Parolanızı girin.</p>}
                    {error && <p>{error}</p>}
                  </div>
                </div>
              ) : null}

              <div className="mt-6 flex flex-col gap-3">
                <Button type="submit" disabled={signingIn} className="h-auto min-h-11 w-full whitespace-normal">
                  <LogIn aria-hidden="true" />
                  {signingIn ? 'Giriş yapılıyor…' : 'Giriş Yap'}
                </Button>
              </div>
            </form>
          </section>
        </div>
      </main>
    </div>
  )
}
