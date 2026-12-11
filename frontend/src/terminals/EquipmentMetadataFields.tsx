import type { EquipmentMetadata, SerialNumberPresence } from '@/api/equipment'

export const equipmentLabelClass = 'block space-y-1.5 text-[13px] font-semibold text-heading'
export const equipmentFieldClass = 'h-10 w-full rounded-lg border bg-card px-3 text-sm font-normal text-foreground'

export function EquipmentMetadataFields({ initial, serialPresence, onSerialPresenceChange }: {
  initial?: EquipmentMetadata
  serialPresence: SerialNumberPresence
  onSerialPresenceChange: (value: SerialNumberPresence) => void
}) {
  return (
    <>
      <label className={equipmentLabelClass}>
        <span>Ekipman adı</span>
        <input className={equipmentFieldClass} name="displayName" defaultValue={initial?.displayName ?? ''} required />
      </label>
      <div className="grid gap-4 sm:grid-cols-2">
        <label className={equipmentLabelClass}>
          <span>Üretici</span>
          <input className={equipmentFieldClass} name="manufacturer" defaultValue={initial?.manufacturer ?? ''} />
        </label>
        <label className={equipmentLabelClass}>
          <span>Model</span>
          <input className={equipmentFieldClass} name="model" defaultValue={initial?.model ?? ''} />
        </label>
      </div>
      <label className={equipmentLabelClass}>
        <span>Seri numarası durumu</span>
        <select className={equipmentFieldClass} value={serialPresence}
          onChange={(event) => onSerialPresenceChange(event.target.value as SerialNumberPresence)}>
          <option value="Unknown">Bilinmiyor</option>
          <option value="Provided">Var</option>
          <option value="Absent">Yok</option>
        </select>
      </label>
      {serialPresence === 'Provided' && (
        <label className={equipmentLabelClass}>
          <span>Seri numarası</span>
          <input className={equipmentFieldClass} name="serialNumber" defaultValue={initial?.serialNumber ?? ''} required />
        </label>
      )}
    </>
  )
}
