import { ArrowDown, ArrowRight, Check, Monitor, Server } from 'lucide-react'

export function ConnectionFlow() {
  return (
    <section aria-labelledby="flow-title" className="mt-9 mb-7">
      <h2 id="flow-title" className="text-base">
        Bağlantı nasıl kontrol edilir?
      </h2>
      <p className="mt-2 text-[13px] leading-6 text-muted-foreground">
        Sağlık kontrolü, tarayıcı ile uygulama sunucusu arasındaki bağlantıyı doğrular.
      </p>
      <div className="surface mt-5 grid items-center gap-4 p-6 sm:grid-cols-[1fr_auto_1fr_auto_1fr]">
        <div className="flex items-center gap-3">
          <span className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-accent text-brand dark:text-primary">
            <Monitor size={17} aria-hidden="true" />
          </span>
          <div>
            <p className="text-[13px] font-bold text-heading">Web arayüzü</p>
            <p className="mt-1 text-[11px] text-muted-foreground">Kontrol isteği gönderilir</p>
          </div>
        </div>
        <ArrowRight
          className="mx-auto hidden size-4 text-muted-foreground sm:block"
          aria-hidden="true"
        />
        <ArrowDown className="mx-auto size-4 text-muted-foreground sm:hidden" aria-hidden="true" />
        <div className="flex items-center gap-3">
          <span className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-accent text-brand dark:text-primary">
            <Server size={17} aria-hidden="true" />
          </span>
          <div>
            <p className="text-[13px] font-bold text-heading">Uygulama sunucusu</p>
            <p className="mt-1 font-mono text-[11px] text-muted-foreground">GET /api/health</p>
          </div>
        </div>
        <ArrowRight
          className="mx-auto hidden size-4 text-muted-foreground sm:block"
          aria-hidden="true"
        />
        <ArrowDown className="mx-auto size-4 text-muted-foreground sm:hidden" aria-hidden="true" />
        <div className="flex items-center gap-3">
          <span className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-accent text-brand dark:text-primary">
            <Check size={17} aria-hidden="true" />
          </span>
          <div>
            <p className="text-[13px] font-bold text-heading">Bağlantı sonucu</p>
            <p className="mt-1 text-[11px] text-muted-foreground">Yanıt ekranda gösterilir</p>
          </div>
        </div>
      </div>
    </section>
  )
}
