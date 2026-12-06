/* Xếp một con cua vừa nhận vào hộp trống kèm ảnh hộp, hoặc thả bù thay một con đã chết trong đúng hộp đó (BR-106…108, BR-120, BR-121).
   Ảnh có thể chụp bằng camera dàn (ScanBox -> DeviceImage -> deviceImageId) hoặc chụp thủ công (POST /api/evidence -> evidenceId),
   rồi gửi POST /api/batches/{code}/box-assignments. */
import { useEffect, useMemo, useState } from 'react'
import { Camera, LoaderCircle, RefreshCw } from '../../../../shared/ui/icons'
import type {
  BoxRequest,
  BoxStateResponse,
  CrabUnitResponse,
  DeviceCommandResponse,
  DeviceImageResponse,
  DeviceResponse,
} from '../../../../shared/api/api.gen'
import {
  AuthImage,
  Field,
  OpBadge,
  OpBtn,
  OpConfirm,
  OpNote,
  OpPhoto,
  RadioCards,
  Select,
  errorMessage,
  formatDateTime,
  http,
  useGet,
} from '../../../../shared/ui/console'
import { crabReceiptOrder } from '../../../../shared/lib/crabOrder'
import type { BoxLayoutResponse } from '../../boxes/boxTypes'
import { actionError, hourMinute, useAction, usePhotoUpload } from '../../opA'
import BoxGridPicker, { mergePickerSlots } from './BoxGridPicker'

type Mode = 'stock' | 'restock'
type CaptureSource = 'railcam' | 'manual'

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
  const waiting = useMemo(
    () => crabs
      .filter((c) => c.inventoryStatus === 'Received')
      .sort((a, b) => Date.parse(b.receivedAt) - Date.parse(a.receivedAt)),
    [crabs],
  )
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
  const [scanSince, setScanSince] = useState<string | null>(null)
  const [capturedImage, setCapturedImage] = useState<DeviceImageResponse | null>(null)
  const [scanSending, setScanSending] = useState(false)
  const [scanError, setScanError] = useState<string | null>(null)
  const [elapsedSec, setElapsedSec] = useState(0)
  const upload = usePhotoUpload()

  // Chưa chọn thì ưu tiên con QC vừa kiểm mới nhất còn chờ xếp.
  const crabCode = (pickedCrab && waiting.some((c) => c.crabCode === pickedCrab) ? pickedCrab : waiting[0]?.crabCode) || ''
  const replaces = pickedDead || unreplaced[0]?.crabCode || ''
  const dead = unreplaced.find((c) => c.crabCode === replaces)
  const targetSlot = mode === 'restock' ? dead?.boxes[dead.boxes.length - 1]?.slotCode ?? '' : slotCode
  const pickerSlots = useMemo(() => mergePickerSlots(boxes, layout.data?.items), [boxes, layout.data?.items])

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
    ? (preferredSource ?? (railCamera.status === 'Active' ? 'railcam' : 'manual'))
    : 'manual'

  useEffect(() => {
    setScanSince(null)
    setCapturedImage(null)
    setScanError(null)
    setElapsedSec(0)
  }, [targetSlot, railCamera?.deviceCode])

  useEffect(() => {
    if (!scanSince || !targetSlot) return
    let cancelled = false

    const poll = async () => {
      try {
        const { data } = await http.get<DeviceImageResponse[]>(
          `/api/operators/me/slots/${encodeURIComponent(targetSlot)}/device-images`,
          { params: { since: scanSince } },
        )
        if (!cancelled && data.length > 0) {
          setCapturedImage(data[0])
          setScanSince(null)
        }
      } catch (err) {
        if (!cancelled) {
          setScanError(errorMessage(err))
        }
      }
    }

    const initialTimer = window.setTimeout(() => { void poll() }, 1000)
    const pollTimer = window.setInterval(() => { void poll() }, 2000)
    const secTimer = window.setInterval(() => {
      setElapsedSec((s) => s + 1)
    }, 1000)

    return () => {
      cancelled = true
      window.clearTimeout(initialTimer)
      window.clearInterval(pollTimer)
      window.clearInterval(secTimer)
    }
  }, [scanSince, targetSlot])

  const triggerScan = async () => {
    if (!railCamera || !targetSlot || scanSending) return
    setScanSending(true)
    setScanError(null)
    setCapturedImage(null)
    setElapsedSec(0)
    try {
      const { data: cmd } = await http.post<DeviceCommandResponse>(
        `/api/devices/${encodeURIComponent(railCamera.deviceCode)}/commands`,
        {
          commandType: 'ScanBox',
          boxCode: targetSlot,
          reason: mode === 'restock' ? 'Chụp xác nhận thả bù' : 'Chụp xác nhận xếp cua',
        },
      )
      setScanSince(cmd.createdAt)
    } catch (err) {
      setScanError(errorMessage(err))
    } finally {
      setScanSending(false)
    }
  }

  const readyToSubmit = effectiveSource === 'railcam' ? Boolean(capturedImage) : Boolean(photo)

  const assign = useAction(async () => {
    if (effectiveSource === 'railcam' && capturedImage) {
      const body: BoxRequest = {
        crabCode,
        slotCode: targetSlot,
        deviceImageId: capturedImage.deviceImageId,
        replacesCrabCode: mode === 'restock' ? replaces : null,
      }
      return (await http.post<CrabUnitResponse>(`/api/batches/${encodeURIComponent(code)}/box-assignments`, body)).data
    }
    const evidenceId = await upload({ batchCode: code, slotCode: targetSlot, image: photo, boxing: true })
    const body: BoxRequest = { crabCode, slotCode: targetSlot, evidenceId, replacesCrabCode: mode === 'restock' ? replaces : null }
    return (await http.post<CrabUnitResponse>(`/api/batches/${encodeURIComponent(code)}/box-assignments`, body)).data
  }, { success: mode === 'restock' ? 'Đã thả bù vào hộp.' : 'Đã xếp cua vào hộp.', onSuccess: onClose })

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
                return (
                  <option key={c.crabCode} value={c.crabCode}>
                    {seqTag}{c.crabCode} · {c.receivedWeightG} g{c.receivedAt ? ` · ${hourMinute(c.receivedAt)}` : ''}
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
          {railCamera && (
            <Field label="Cách chụp ảnh hộp">
              <RadioCards<CaptureSource>
                value={effectiveSource}
                onChange={setPreferredSource}
                options={[
                  {
                    value: 'railcam',
                    label: 'Camera dàn',
                    hint: `${railCamera.deviceCode} · ${railCamera.scope}${railCamera.status === 'Active' ? '' : ' · Ngoại tuyến'}`,
                  },
                  { value: 'manual', label: 'Chụp thủ công', hint: 'Chụp hoặc tải ảnh từ máy' },
                ]}
              />
            </Field>
          )}
          {effectiveSource === 'railcam' && railCamera ? (
            <div className="bgp-cam">
              {railCamera.status !== 'Active' && (
                <OpNote tone="danger">Camera đang mất kết nối. Lệnh quét sẽ chờ tới khi camera trực tuyến lại, hoặc chuyển sang Chụp thủ công.</OpNote>
              )}
              {capturedImage ? (
                <div className="bgp-cam__preview">
                  <AuthImage path={`/api/device-images/${capturedImage.deviceImageId}/file`} alt={`Ảnh camera dàn hộp ${targetSlot}`} />
                  <div className="bgp-cam__meta">
                    <span>Hộp {capturedImage.slotCode} · {capturedImage.deviceCode} · {formatDateTime(capturedImage.capturedAt)}</span>
                    <div className="bgp-cam__badges">
                      {capturedImage.crabDetected === true ? (
                        <OpBadge tone="ok">AI thấy cua · {Math.round((capturedImage.detectionConfidence ?? 0) * 100)}%</OpBadge>
                      ) : capturedImage.crabDetected === false ? (
                        <OpBadge tone="warn">AI chưa thấy cua · {Math.round((capturedImage.detectionConfidence ?? 0) * 100)}%</OpBadge>
                      ) : (
                        <OpBadge tone="info">Đã nhận ảnh từ camera</OpBadge>
                      )}
                      <OpBtn variant="ghost" sm onClick={() => void triggerScan()} disabled={scanSending}>
                        <RefreshCw size={14} /> Quét lại hộp này
                      </OpBtn>
                    </div>
                  </div>
                  {capturedImage.crabDetected === false && (
                    <OpNote tone="danger">AI chưa nhận diện thấy cua trong ảnh này. Kiểm tra lại hộp hoặc quét lại trước khi xác nhận.</OpNote>
                  )}
                </div>
              ) : scanSince ? (
                <>
                  <div className="bgp-cam__wait">
                    <span className="bgp-cam__wait-text">
                      <LoaderCircle size={16} className="bgp-cam__spin" />
                      Đang điều khiển camera {railCamera.deviceCode} quét hộp {targetSlot}… ({elapsedSec}s)
                    </span>
                    <OpBtn variant="ghost" sm onClick={() => setScanSince(null)}>Hủy đợi</OpBtn>
                  </div>
                  {elapsedSec >= 90 && (
                    <OpNote tone="danger">Chưa thấy ảnh trả về sau 90 giây. Kiểm tra trạng thái camera hoặc chuyển sang Chụp thủ công.</OpNote>
                  )}
                </>
              ) : (
                <div className="bgp-cam__idle">
                  <OpBtn variant="primary" onClick={() => void triggerScan()} disabled={scanSending}>
                    <Camera size={16} /> Quét hộp {targetSlot} bằng camera dàn
                  </OpBtn>
                  <p className="bgp-cam__hint">
                    Đặt cua vào hộp {targetSlot} xong bấm nút — camera sẽ tự chạy tới hộp, chụp ảnh và kiểm tra AI.
                  </p>
                </div>
              )}
              {scanError && <OpNote tone="danger">{scanError}</OpNote>}
            </div>
          ) : (
            <OpPhoto value={photo} onChange={setPhoto} label="Chụp hộp đã có cua" />
          )}
        </>
      )}
      {assign.isError && <OpNote tone="danger">{actionError(assign.error)}</OpNote>}
    </OpConfirm>
  )
}
