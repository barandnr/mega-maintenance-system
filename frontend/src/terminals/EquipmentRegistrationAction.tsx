import * as Dialog from '@radix-ui/react-dialog'
import { Plus } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { readEquipment } from '@/api/equipment'
import {
  EquipmentRegistrationError,
  readRegistrationLocations,
  registerEquipment,
  type RegistrationLocation,
  type SerialNumberPresence,
} from '@/api/equipment-registration'
import { Button } from '@/components/ui/button'
import { useRouter } from '@/router/router-context'
import { equipmentDetailPath } from '@/router/routes'
import { usePilotResource } from './use-pilot-terminals'

const labelClass = 'block space-y-1.5 text-[13px] font-semibold text-heading'
const fieldClass = 'h-10 w-full rounded-lg border bg-card px-3 text-sm font-normal text-foreground'

function registrationMessage(error: unknown) {
  const status = error instanceof EquipmentRegistrationError ? error.status : undefined
  switch (status) {
    case 400: return 'Kayıt bilgilerini kontrol edip tekrar deneyin.'
    case 401: return 'Oturumunuz sona erdi. Yeniden giriş yapın.'
    case 404: return 'Bu konumda ekipman kaydetme yetkiniz yok.'
    case 409: return 'Bu gönderim anahtarı farklı bir kayıt için kullanılmış.'
    default: return 'Kayıt sonucu doğrulanamadı. Aynı bilgilerle tekrar deneyin.'
  }
}

function EquipmentRegistrationForm({ accountId, locations }: {
  accountId: string
  locations: readonly RegistrationLocation[]
}) {
  const { navigate } = useRouter()
  const [serialPresence, setSerialPresence] = useState<SerialNumberPresence>('Unknown')
  const [pending, setPending] = useState(false)
  const [saved, setSaved] = useState(false)
  const [error, setError] = useState('')
  const active = useRef<AbortController | null>(null)
  const confirmation = useRef<HTMLButtonElement>(null)
  useEffect(() => () => active.current?.abort(), [])
  useEffect(() => {
    if (saved && !pending) confirmation.current?.focus()
  }, [saved, pending])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (active.current || saved) return
    const form = new FormData(event.currentTarget)
    const scope = locations.find(({ location }) => location.id === form.get('location'))
    const field = (name: string) => String(form.get(name) ?? '').trim()
    const displayName = field('displayName')
    const serialNumber = serialPresence === 'Provided' ? field('serialNumber') : null
    if (!scope || !displayName || serialNumber === '') {
      setError('Konum, ekipman adı ve seçiliyse seri numarası gereklidir.')
      return
    }

    const controller = new AbortController()
    active.current = controller
    setPending(true)
    setError('')
    try {
      const result = await registerEquipment(accountId, scope, {
        displayName,
        manufacturer: field('manufacturer') || null,
        model: field('model') || null,
        serialNumber,
        serialNumberPresence: serialPresence,
      }, AbortSignal.any([controller.signal, AbortSignal.timeout(15_000)]))
      if (controller.signal.aborted) return
      setSaved(true)

      const terminalId = scope.terminal.id.toLowerCase()
      const detail = await readEquipment(terminalId, undefined, result.assetId,
        AbortSignal.any([controller.signal, AbortSignal.timeout(6_000)])).catch(() => null)
      if (detail && !controller.signal.aborted) navigate(equipmentDetailPath(terminalId, result.assetId))
    } catch (failure) {
      if (!controller.signal.aborted) setError(registrationMessage(failure))
    } finally {
      active.current = null
      if (!controller.signal.aborted) setPending(false)
    }
  }

  return (
    <Dialog.Portal>
      <Dialog.Overlay className="fixed inset-0 z-40 bg-black/50" />
      <Dialog.Content
        className="surface fixed left-1/2 top-1/2 z-50 max-h-[calc(100dvh-2rem)] w-[calc(100%-2rem)] max-w-lg -translate-x-1/2 -translate-y-1/2 overflow-y-auto p-5 shadow-xl sm:p-6"
        onEscapeKeyDown={(event) => { if (active.current) event.preventDefault() }}
        onInteractOutside={(event) => { if (active.current) event.preventDefault() }}
      >
        <Dialog.Title className="mb-4 text-xl font-bold text-heading">Ekipman Ekle</Dialog.Title>
        <Dialog.Description className="sr-only">Ekipman ve ilk kurulum kaydı</Dialog.Description>
        {saved ? (
          <>
            <p role="status" className="text-sm text-heading">Ekipman kaydedildi.</p>
            <div className="mt-5 flex justify-end">
              <Dialog.Close asChild><Button ref={confirmation} disabled={pending}>Kapat</Button></Dialog.Close>
            </div>
          </>
        ) : (
          <form onSubmit={submit} aria-busy={pending} className="space-y-4">
            <fieldset disabled={pending} className="space-y-4">
              <label className={labelClass}>
                <span>Kurulum konumu</span>
                <select className={fieldClass} name="location" required defaultValue={locations.length === 1 ? locations[0]?.location.id : ''}>
                  {locations.length > 1 && <option value="" disabled>Konum seçin</option>}
                  {locations.map(({ terminal, location }) => (
                    <option key={location.id} value={location.id}>{terminal.displayName} · {location.displayName}</option>
                  ))}
                </select>
              </label>
              <label className={labelClass}>
                <span>Ekipman adı</span>
                <input className={fieldClass} name="displayName" required />
              </label>
              <div className="grid gap-4 sm:grid-cols-2">
                <label className={labelClass}>
                  <span>Üretici</span>
                  <input className={fieldClass} name="manufacturer" />
                </label>
                <label className={labelClass}>
                  <span>Model</span>
                  <input className={fieldClass} name="model" />
                </label>
              </div>
              <label className={labelClass}>
                <span>Seri numarası durumu</span>
                <select className={fieldClass} value={serialPresence}
                  onChange={(event) => setSerialPresence(event.target.value as SerialNumberPresence)}>
                  <option value="Unknown">Bilinmiyor</option>
                  <option value="Provided">Var</option>
                  <option value="Absent">Yok</option>
                </select>
              </label>
              {serialPresence === 'Provided' && (
                <label className={labelClass}>
                  <span>Seri numarası</span>
                  <input className={fieldClass} name="serialNumber" required />
                </label>
              )}
            </fieldset>
            {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
            <div className="flex justify-end gap-2">
              <Dialog.Close asChild><Button type="button" variant="outline" disabled={pending}>Vazgeç</Button></Dialog.Close>
              <Button type="submit" disabled={pending}>{pending ? 'Kaydediliyor…' : 'Kaydet'}</Button>
            </div>
          </form>
        )}
      </Dialog.Content>
    </Dialog.Portal>
  )
}

export function EquipmentRegistrationAction({ accountId }: { accountId: string }) {
  const { state } = usePilotResource(readRegistrationLocations)
  const [open, setOpen] = useState(false)
  if (state.kind !== 'ready' || state.data.length === 0) return null

  return (
    <Dialog.Root open={open} onOpenChange={setOpen}>
      <Dialog.Trigger asChild><Button><Plus size={16} aria-hidden="true" /> Ekipman Ekle</Button></Dialog.Trigger>
      {open && <EquipmentRegistrationForm accountId={accountId} locations={state.data} />}
    </Dialog.Root>
  )
}
