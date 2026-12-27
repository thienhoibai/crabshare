/* Chọn một hộp trống cho Lô: chọn kệ còn hộp trống, rồi chọn hộp trên kệ đó. Chỉ tải hộp của kệ đang chọn. */
import { useState } from 'react'
import { Field, Select } from '../../../shared/ui/console'
import { useRack, useRackIndex } from './boxQueries'
import { isFreeFor, rackKeyOf, rackNamer } from './racks'

export default function FreeBoxFields({ batchCode, label, emptyLabel, required, value, onChange }: {
  batchCode: string
  label: string
  /** Dòng đầu của ô chọn hộp khi chưa chọn. */
  emptyLabel: string
  required?: boolean
  value: string
  onChange: (slotCode: string) => void
}) {
  const index = useRackIndex({ usableFor: batchCode }, { retry: false })
  const [rackKey, setRackKey] = useState('')
  const all = index.data?.racks ?? []
  const nameOf = rackNamer(all)
  const racks = all.filter((r) => r.usable > 0)
  const rack = racks.find((r) => rackKeyOf(r) === rackKey) ?? racks[0] ?? null
  const cells = useRack(rack).cells
  const free = (cells ?? []).filter((s) => isFreeFor(s, batchCode))
  return (
    <>
      {racks.length > 1 && rack && (
        <Field label="Kệ còn hộp trống">
          <Select value={rackKeyOf(rack)} onChange={(e) => { setRackKey(e.target.value); onChange('') }}>
            {racks.map((r) => <option key={rackKeyOf(r)} value={rackKeyOf(r)}>{nameOf(r)} ({r.usable} trống)</option>)}
          </Select>
        </Field>
      )}
      <Field name="slotCode" label={label} required={required}>
        <Select value={value} onChange={(e) => onChange(e.target.value)}>
          <option value="">{index.isLoading || (rack && !cells) ? 'Đang tải hộp trống…' : index.isSuccess && racks.length === 0 ? 'Trại không còn hộp trống' : emptyLabel}</option>
          {free.map((s) => (
            <option key={s.slotId} value={s.slotCode!}>
              Hộp {s.slotCode}{s.tierNo && s.columnNo ? ` · Tầng ${s.tierNo} · Cột ${s.columnNo}` : ''}
            </option>
          ))}
        </Select>
      </Field>
    </>
  )
}
