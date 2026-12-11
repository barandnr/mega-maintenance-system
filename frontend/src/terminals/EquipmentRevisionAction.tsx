import * as Dialog from '@radix-ui/react-dialog'
import { Pencil } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { EquipmentRevisionError, reviseEquipment, type RevisableEquipment } from '@/api/equipment'
import { Button } from '@/components/ui/button'
import { EquipmentMetadataFields } from './EquipmentMetadataFields'

function revisionFailure(status?: number): { message: string; needsRefresh?: boolean } {
  switch (status) {
    case 400: return { message: 'Ekipman bilgilerini kontrol edip tekrar deneyin.' }
    case 401: return { message: 'Oturumunuz sona erdi. Yeniden giriş yapın.' }
    case 404: return { message: 'Bu ekipmanı düzenleme yetkiniz yok veya kayıt artık erişilebilir değil.', needsRefresh: true }
    case 409: return { message: 'Ekipman bilgileri başka bir oturumda değişti. Güncel bilgileri yükleyin.', needsRefresh: true }
    default: return { message: 'Güncelleme sonucu doğrulanamadı. Güncel bilgileri yükleyin.', needsRefresh: true }
  }
}

function EquipmentRevisionForm({ terminalId, asset, onRefresh }: {
  terminalId: string
  asset: RevisableEquipment
  onRefresh: (saved: boolean) => void
}) {
  const [serialPresence, setSerialPresence] = useState(asset.serialNumberPresence)
  const [pending, setPending] = useState(false)
  const [failure, setFailure] = useState<ReturnType<typeof revisionFailure>>()
  const active = useRef<AbortController | null>(null)
  useEffect(() => () => active.current?.abort(), [])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (active.current || failure?.needsRefresh) return

    const form = new FormData(event.currentTarget)
    const field = (name: string) => String(form.get(name) ?? '')
    const values = {
      displayName: field('displayName'),
      manufacturer: field('manufacturer') || null,
      model: field('model') || null,
      serialNumber: serialPresence === 'Provided' ? field('serialNumber') : null,
      serialNumberPresence: serialPresence,
    }
    if ([values.displayName, values.manufacturer, values.model, values.serialNumber]
      .some((value) => value !== null && value.trim() === '')) {
      setFailure(revisionFailure(400))
      return
    }

    const controller = new AbortController()
    active.current = controller
    setPending(true)
    setFailure(undefined)
    try {
      await reviseEquipment(terminalId, asset.id, asset.revision, values,
        AbortSignal.any([controller.signal, AbortSignal.timeout(15_000)]))
      if (!controller.signal.aborted) onRefresh(true)
    } catch (error) {
      if (!controller.signal.aborted) setFailure(revisionFailure(error instanceof EquipmentRevisionError ? error.status : undefined))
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
        <Dialog.Title className="mb-4 text-xl font-bold text-heading">Ekipmanı düzenle</Dialog.Title>
        <Dialog.Description className="sr-only">Ekipman tanımlayıcı bilgileri</Dialog.Description>
        <form onSubmit={submit} aria-busy={pending} className="space-y-4">
          <fieldset disabled={pending || failure?.needsRefresh} className="space-y-4">
            <EquipmentMetadataFields initial={asset} serialPresence={serialPresence}
              onSerialPresenceChange={setSerialPresence} />
          </fieldset>
          {failure && <p role="alert" className="text-sm text-destructive">{failure.message}</p>}
          <div className="flex flex-wrap justify-end gap-2">
            <Dialog.Close asChild><Button type="button" variant="outline" disabled={pending}>Vazgeç</Button></Dialog.Close>
            {failure?.needsRefresh && (
              <Button type="button" variant="outline" onClick={() => onRefresh(false)}>Güncel bilgileri yükle</Button>
            )}
            <Button type="submit" disabled={pending || failure?.needsRefresh}>
              {pending ? 'Kaydediliyor…' : 'Kaydet'}
            </Button>
          </div>
        </form>
      </Dialog.Content>
    </Dialog.Portal>
  )
}

export function EquipmentRevisionAction({ terminalId, asset, onRefresh }: {
  terminalId: string
  asset: RevisableEquipment
  onRefresh: (saved: boolean) => void
}) {
  const [open, setOpen] = useState(false)

  function refresh(saved: boolean) {
    setOpen(false)
    onRefresh(saved)
  }

  return (
    <Dialog.Root open={open} onOpenChange={setOpen}>
      <Dialog.Trigger asChild><Button><Pencil size={16} aria-hidden="true" /> Düzenle</Button></Dialog.Trigger>
      {open && <EquipmentRevisionForm terminalId={terminalId} asset={asset} onRefresh={refresh} />}
    </Dialog.Root>
  )
}
