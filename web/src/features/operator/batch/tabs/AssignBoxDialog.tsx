/* Xếp một con cua vừa nhận vào hộp trống, hoặc thả bù thay một con đã chết trong đúng hộp đó (BR-106…108, BR-120, BR-121).
   Với dàn có camera dàn, người nuôi xếp nhanh từng con vào hộp (POST /api/batches/{code}/box-assignments) rồi bấm Quét cả dàn 1 lượt ở tab Lưu nuôi;
   dàn không có camera hoặc khi chọn chụp tay thì tải ảnh (POST /api/evidence -> evidenceId) cho từng hộp. */
import { useMemo, useState } from 'react'
import type {
  BoxRequest,
  BoxStateResponse,
  CrabUnitResponse,
  DeviceResponse,
} from '../../../../shared/api/api.gen'
import {
  Field,
  OpConfirm,
  OpNote,
  OpPhoto,
  RadioCards,
  Select,
  http,
  useGet,
} from '../../../../shared/ui/console'
import { crabReceiptOrder } from '../../../../shared/lib/crabOrder'
import type { BoxLayoutResponse } from '../../boxes/boxTypes'
import { actionError, hourMinute, useAction, usePhotoUpload } from '../../opA'
import BoxGridPicker, { mergePickerSlots } from './BoxGridPicker'

type Mode = 'stock' | 'restock'
type CaptureSource = 'rack-scan' | 'manual'

export default function AssignBoxDialog({ code, boxes, crabs, presetSlot, presetReplaces, onClose }: {
  code: string
  boxes: BoxStateResponse[]
  crabs: CrabUnitResponse[]
  presetSlot?: string
  presetReplaces?: string
  onClose: () => void
}) {
  const layout = useGet<BoxLayoutResponse>('/api/boxes/layout')
  const devices = useGet<DeviceResponse[]>('/api/operators/me/devices', undefined, { retry: false })
  const [boxedCrabs, setBoxedCrabs] = useState<string[]>([])
  const [boxedSlots, setBoxedSlots] = useState<string[]>([])
  const waiting = useMemo(() => {
    const done = new Set(boxedCrabs)
    return crabs
      .filter((c) => (c.inventoryStatus === 'Received' || (c.inventoryStatus === 'PendingVerification' && !c.currentSlotCode)) && !done.has(c.crabCode))
      .sort((a, b) => Date.parse(b.receivedAt) - Date.parse(a.receivedAt))
  }, [crabs, boxedCrabs])
  const orderByCode = useMemo(() => crabReceiptOrder(crabs), [crabs])
  const multipleLots = useMemo(() => new Set(waiting.map((c) => c.lotCode).filter(Boolean)).size > 1, [waiting])
  // Con đã chết mà chưa có con nào thả bù thay; hộp thả bù là hộp cuối cùng con đó đã ở.
  const unreplaced = crabs.filter((c) => c.inventoryStatus === 'Dead' && c.boxes.length > 0 && !crabs.some((n) => n.replacesCrabCode === c.crabCode))
  const [mode, setMode] = useState<Mode>(presetReplaces ? 'restock' : 'stock')
  const [pickedCrab, setCrabCode] = useState('')
  const [slotCode, setSlotCode] = useState(presetSlot ?? '')
  const [pickedDead, setReplaces] = useState(presetReplaces ?? '')
  const [preferredSource, setPreferredSource] = useState<CaptureSource | null>(null)
  const [photo, setPhoto] = useState<File | null>(null)
  const upload = usePhotoUpload()

  // Chưa chọn thì ưu tiên con QC vừa kiểm mới nhất còn chờ xếp.
  const crabCode = (pickedCrab && waiting.some((c) => c.crabCode === pickedCrab) ? pickedCrab : waiting[0]?.crabCode) || ''
  const replaces = pickedDead || unreplaced[0]?.crabCode || ''
  const dead = unreplaced.find((c) => c.crabCode === replaces)
  const targetSlot = mode === 'restock' ? dead?.boxes[dead.boxes.length - 1]?.slotCode ?? '' : slotCode
  const pickerSlots = useMemo(() => {
    const merged = mergePickerSlots(boxes, layout.data?.items)
    if (boxedSlots.length === 0) return merged
    const blocked = new Set(boxedSlots)
    return merged.map((s) => (blocked.has(s.slotCode) ? { ...s, selectable: false, busyLabel: 'Có cua' } : s))
  }, [boxes, layout.data?.items, boxedSlots])

  const selectedSlot = useMemo(
    () => pickerSlots.find((s) => s.slotCode === targetSlot) ?? null,
    [pickerSlots, targetSlot],
  )
  const rackCode = selectedSlot?.rackNo != null ? `R${String(selectedSlot.rackNo).padStart(2, '0')}` : null
  const railCamera = useMemo(() => {
    if (!rackCode) return null
    return (devices.data ?? []).find(
      (d) => d.deviceType === 'RailCamera' && d.status !== 'Removed' && d.scopeType === 'Rack' && d.scope.toUpperCase() === rackCode,
    ) ?? null
  }, [devices.data, rackCode])

  const effectiveSource: CaptureSource = railCamera
    ? (preferredSource ?? (railCamera.status === 'Active' ? 'rack-scan' : 'manual'))
    : 'manual'

  const readyToSubmit = effectiveSource === 'rack-scan' ? Boolean(railCamera && targetSlot) : Boolean(photo)

  const assign = useAction(async () => {
    const currentCrab = crabCode
    const currentSlot = targetSlot
    const isStock = mode === 'stock'
    const remainingAfter = isStock ? waiting.filter((c) => c.crabCode !== currentCrab).length : 0
    if (effectiveSource === 'rack-scan') {
      const body: BoxRequest = {
        crabCode: currentCrab,
        slotCode: currentSlot,
        replacesCrabCode: mode === 'restock' ? replaces : null,
      }
      await http.post<CrabUnitResponse>(`/api/batches/${encodeURIComponent(code)}/box-assignments`, body)
    } else {
      const evidenceId = await upload({ batchCode: code, slotCode: currentSlot, image: photo, boxing: true })
      const body: BoxRequest = { crabCode: currentCrab, slotCode: currentSlot, evidenceId, replacesCrabCode: mode === 'restock' ? replaces : null }
      await http.post<CrabUnitResponse>(`/api/batches/${encodeURIComponent(code)}/box-assignments`, body)
    }
    return { currentCrab, currentSlot, stayOpen: isStock && remainingAfter > 0 }
  }, {
    success: mode === 'restock' ? 'Đã thả bù vào hộp.' : 'Đã xếp cua vào hộp.',
    onSuccess: (res) => {
      if (res.stayOpen) {
        setBoxedCrabs((prev) => [...prev, res.currentCrab])
        setBoxedSlots((prev) => [...prev, res.currentSlot])
        setSlotCode('')
        setCrabCode('')
        setPhoto(null)
      } else {
        onClose()
      }
    },
  })

  return (
    <OpConfirm
      title={mode === 'restock' ? 'Thả bù' : 'Xếp cua vào hộp'}
      sub={targetSlot ? `Hộp ${targetSlot}` : undefined}
      confirmLabel={mode === 'restock' ? 'Thả bù' : 'Xếp vào hộp'}
      pending={assign.isPending}
      disabled={!crabCode || !targetSlot || !readyToSubmit}
      wide
      onClose={onClose}
      onConfirm={() => assign.mutate()}
    >
      {unreplaced.length > 0 && (
        <RadioCards<Mode> value={mode} onChange={setMode} options={[{ value: 'stock', label: 'Thả ban đầu' }, { value: 'restock', label: 'Thả bù', hint: 'Thay con đã chết' }]} />
      )}
      {waiting.length === 0 ? <OpNote tone="danger">Không còn con nào chờ xếp hộp.</OpNote> : (
        <>
          <Field
            label="Con cua"
            required
            hint={waiting.length > 1 ? `Còn ${waiting.length} con chờ xếp · ưu tiên con QC vừa kiểm mới nhất (đối chiếu số #1, #2… với màn hình QC)` : undefined}
          >
            <Select value={crabCode} onChange={(e) => setCrabCode(e.target.value)}>
              {waiting.map((c) => {
                const seq = orderByCode.get(c.crabCode)
                const seqTag = seq ? (multipleLots && c.lotCode ? `#${seq} (${c.lotCode}) · ` : `#${seq} · `) : ''
                const pendingTag = c.inventoryStatus === 'PendingVerification' ? ' · Chờ duyệt từ xa' : ''
                return (
                  <option key={c.crabCode} value={c.crabCode}>
                    {seqTag}{c.crabCode} · {c.receivedWeightG ?? 0} g{c.receivedAt ? ` · ${hourMinute(c.receivedAt)}` : ''}{pendingTag}
                  </option>
                )
              })}
            </Select>
          </Field>
          {mode === 'stock' ? (
            <Field label="Chọn hộp trống" required>
              <BoxGridPicker value={slotCode} onChange={setSlotCode} slots={pickerSlots} loading={layout.isLoading} />
            </Field>
          ) : (
            <Field label="Thay cho con đã chết" required>
              <Select value={replaces} onChange={(e) => setReplaces(e.target.value)}>
                {unreplaced.map((c) => <option key={c.crabCode} value={c.crabCode}>{c.crabCode} · hộp {c.boxes[c.boxes.length - 1]?.slotCode}</option>)}
              </Select>
            </Field>
          )}
          {!targetSlot ? (
            <OpNote tone="info">Chọn một hộp trống ở trên trước khi xác nhận.</OpNote>
          ) : railCamera ? (
            <>
              <Field label="Cách xác nhận ảnh hộp">
                <RadioCards<CaptureSource>
                  value={effectiveSource}
                  onChange={setPreferredSource}
                  options={[
                    {
                      value: 'rack-scan',
                      label: 'Quét cả dàn sau (khuyên dùng)',
                      hint: `Bỏ cua vào hộp trước, xong đợt bấm Quét cả dàn ${railCamera.scope} (${railCamera.deviceCode}) 1 lượt${railCamera.status === 'Active' ? '' : ' · Ngoại tuyến'}`,
                    },
                    { value: 'manual', label: 'Chụp thủ công ngay', hint: 'Chụp hoặc tải ảnh từ máy cho riêng hộp này' },
                  ]}
                />
              </Field>
              {effectiveSource === 'rack-scan' ? (
                <>
                  {railCamera.status !== 'Active' && (
                    <OpNote tone="danger">Camera dàn đang ngoại tuyến. Vẫn có thể xếp cua trước hoặc chuyển sang Chụp thủ công ngay.</OpNote>
                  )}
                  <OpNote tone="info">
                    Bỏ cua vào hộp {targetSlot} rồi bấm <b>Xếp vào hộp</b> ngay (không cần chờ camera từng hộp). Xếp xong đợt — kể cả khi lô mới nhận một phần như 5/7 con — bấm <b>Quét cả dàn</b> ở màn hình Lưu nuôi để chụp xác nhận 1 lượt.
                  </OpNote>
                </>
              ) : (
                <OpPhoto value={photo} onChange={setPhoto} label="Chụp hộp đã có cua" />
              )}
            </>
          ) : (
            <OpPhoto value={photo} onChange={setPhoto} label="Chụp hộp đã có cua" />
          )}
        </>
      )}
      {assign.isError && <OpNote tone="danger">{actionError(assign.error)}</OpNote>}
    </OpConfirm>
  )
}
