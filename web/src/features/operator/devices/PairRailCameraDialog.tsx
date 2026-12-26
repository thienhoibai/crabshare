/* Hộp thoại gắn camera chạy dàn (POST /api/operators/me/devices/pair): chọn dàn + nhập mã ghép nối. */
import { useEffect, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { DeviceResponse, PairRailCameraRequest } from '../../../shared/api/api.gen'
import { Field, Input, OpConfirm, OpNote, Select, toast, useSend } from '../../../shared/ui/console'
import type { BoxLayoutItem } from '../boxes/boxTypes'

export interface RackPairingSummary {
  rackCode: string
  rackName: string
  tiers: number
  columns: number
  totalSlots: number
  numberedSlots: number
  gridReady: boolean
  boundCamera: DeviceResponse | null
}

export function summarizeRacksForPairing(items: BoxLayoutItem[], devices: DeviceResponse[]): RackPairingSummary[] {
  const byRack = new Map<number, BoxLayoutItem[]>()
  for (const s of items) {
    if (s.rackNo == null) continue
    const list = byRack.get(s.rackNo) ?? []
    list.push(s)
    byRack.set(s.rackNo, list)
  }

  const railCams = devices.filter((d) => d.deviceType === 'RailCamera' && d.status !== 'Removed' && d.scopeType === 'Rack')

  return Array.from(byRack.entries())
    .sort((a, b) => a[0] - b[0])
    .map(([rackNo, slots]) => {
      const rackCode = `R${String(rackNo).padStart(2, '0')}`
      const firstNamed = slots.find((s) => s.rackName?.trim())?.rackName?.trim()
      const row = slots.find((s) => s.rowCode?.trim())?.rowCode?.trim() ?? ''
      const rackName = firstNamed || `Kệ ${row}${rackNo}`
      const tiers = Math.max(0, ...slots.map((s) => s.tierNo ?? 0))
      const columns = Math.max(0, ...slots.map((s) => s.columnNo ?? 0))
      const totalSlots = slots.length
      const numberedSlots = slots.filter((s) => s.slotCode !== null).length
      const distinctRows = new Set(slots.map((s) => (s.rowCode ?? '').trim().toUpperCase()).filter(Boolean)).size
      const coords = new Set(slots.filter((s) => s.tierNo && s.columnNo).map((s) => `${s.tierNo}:${s.columnNo}`))
      const expected = tiers * columns
      const gridReady = tiers > 0 && columns > 0 && distinctRows <= 1 && numberedSlots === expected && totalSlots === expected && coords.size === expected
      const boundCamera = railCams.find((d) => d.scope.toUpperCase() === rackCode) ?? null
      return { rackCode, rackName, tiers, columns, totalSlots, numberedSlots, gridReady, boundCamera }
    })
}

export default function PairRailCameraDialog({
  racks,
  initialRackCode,
  onClose,
  onPaired,
}: {
  racks: RackPairingSummary[]
  initialRackCode?: string
  onClose: () => void
  onPaired?: (device: DeviceResponse) => void
}) {
  const queryClient = useQueryClient()
  const availableRacks = racks.filter((r) => !r.boundCamera)
  const [rackCode, setRackCode] = useState(() => initialRackCode || availableRacks[0]?.rackCode || racks[0]?.rackCode || '')
  const [pairingCode, setPairingCode] = useState('')

  useEffect(() => {
    if (!rackCode && racks.length > 0) {
      setRackCode(availableRacks[0]?.rackCode || racks[0].rackCode)
    }
  }, [rackCode, racks, availableRacks])

  const pair = useSend<DeviceResponse, PairRailCameraRequest>('post', '/api/operators/me/devices/pair', {
    quietError: true,
    onSuccess: (device) => {
      void queryClient.invalidateQueries({ queryKey: ['/api/operators/me/devices'] })
      void queryClient.invalidateQueries({ queryKey: ['/api/boxes/layout'] })
      toast(`Đã gắn camera ${device.deviceCode} vào dàn ${device.scope}.`)
      onPaired?.(device)
      onClose()
    },
  })

  const selectedRack = racks.find((r) => r.rackCode === rackCode) ?? null
  const normalizedCode = pairingCode.replace(/[\s-]+/g, '').toUpperCase()
  const canSubmit = !!selectedRack && !selectedRack.boundCamera && normalizedCode.length >= 6

  return (
    <OpConfirm
      title="Gắn camera chạy dàn"
      confirmLabel="Xác nhận gắn camera"
      pending={pair.isPending}
      disabled={!canSubmit}
      error={pair.error}
      onClose={onClose}
      onConfirm={() => pair.mutate({ rackCode, pairingCode: pairingCode.trim().toUpperCase() })}
    >
      <OpNote tone="info">
        Dàn được chọn phải có <b>đúng số tầng × đúng số cột</b> và đánh số đủ tất cả hộp khớp với phần cứng camera.
        Sau khi gắn, hộ nuôi không thể tự sửa số tầng/cột hay tự chuyển camera sang dàn khác.
      </OpNote>

      {racks.length === 0 ? (
        <OpNote tone="warn">Trại chưa có dàn kệ hộp nào. Hãy dựng kệ hộp trước khi gắn camera.</OpNote>
      ) : (
        <Field name="rackCode"
          label="Chọn dàn gắn camera"
          required
          hint={selectedRack && !selectedRack.gridReady
            ? `Lưu ý: dàn ${selectedRack.rackCode} hiện có ${selectedRack.numberedSlots}/${selectedRack.tiers * selectedRack.columns} hộp đã đánh số.`
            : undefined}
        >
          <Select value={rackCode} onChange={(e) => setRackCode(e.target.value)}>
            {racks.map((r) => (
              <option key={r.rackCode} value={r.rackCode} disabled={!!r.boundCamera}>
                {r.rackCode} · {r.rackName} ({r.tiers} tầng × {r.columns} cột · {r.numberedSlots}/{r.totalSlots} hộp)
                {r.boundCamera ? ` · Đã gắn ${r.boundCamera.deviceCode}` : ''}
              </option>
            ))}
          </Select>
        </Field>
      )}

      <Field name="pairingCode"
        label="Mã ghép nối từ Admin"
        required
        hint="Nhập mã gồm 8 ký tự do Admin cung cấp (ví dụ: K7M9-P2QX)."
      >
        <Input
          className="op-mono"
          placeholder="VD: K7M9-P2QX"
          maxLength={24}
          value={pairingCode}
          onChange={(e) => setPairingCode(e.target.value.toUpperCase())}
        />
      </Field>
    </OpConfirm>
  )
}
