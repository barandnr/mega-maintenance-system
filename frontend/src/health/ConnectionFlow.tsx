import { ArrowDown, ArrowRight, Check, Monitor, Server } from 'lucide-react'

export function ConnectionFlow() {
  return (
    <section aria-labelledby="flow-title" className="mt-8 mb-10">
      <h2 id="flow-title" className="text-[14px] font-semibold">
        Bağlantı nasıl kontrol edilir?
      </h2>
      <p className="mt-1.5 text-[12px] text-muted-foreground">
        Sağlık kontrolü, tarayıcı ile uygulama sunucusu arasındaki bağlantıyı doğrular.
      </p>
      <div className="mt-5 grid items-center gap-3 rounded-xl border bg-card p-6 sm:grid-cols-[1fr_auto_1fr_auto_1fr]">
        <div className="flex items-center gap-3">
          <span className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted">
            <Monitor size={17} aria-hidden="true" />
          </span>
          <div>
            <p className="text-[12px] font-medium">Web arayüzü</p>
            <p className="mt-1 text-[10px] text-muted-foreground">Kontrol isteği gönderilir</p>
          </div>
        </div>
        <ArrowRight
          className="mx-auto hidden size-4 text-muted-foreground sm:block"
          aria-hidden="true"
        />
        <ArrowDown className="mx-auto size-4 text-muted-foreground sm:hidden" aria-hidden="true" />
        <div className="flex items-center gap-3">
          <span className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted">
            <Server size={17} aria-hidden="true" />
          </span>
          <div>
            <p className="text-[12px] font-medium">Uygulama sunucusu</p>
            <p className="mt-1 font-mono text-[10px] text-muted-foreground">GET /api/health</p>
          </div>
        </div>
        <ArrowRight
          className="mx-auto hidden size-4 text-muted-foreground sm:block"
          aria-hidden="true"
        />
        <ArrowDown className="mx-auto size-4 text-muted-foreground sm:hidden" aria-hidden="true" />
        <div className="flex items-center gap-3">
          <span className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted">
            <Check size={17} aria-hidden="true" />
          </span>
          <div>
            <p className="text-[12px] font-medium">Bağlantı sonucu</p>
            <p className="mt-1 text-[10px] text-muted-foreground">Yanıt ekranda gösterilir</p>
          </div>
        </div>
      </div>
    </section>
  )
}
