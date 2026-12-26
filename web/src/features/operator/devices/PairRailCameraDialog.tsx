/* Hộp thoại gắn camera chạy dàn (POST /api/operators/me/devices/pair): chọn dàn + nhập mã ghép nối. */
import { useEffect, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { DeviceResponse, PairRailCameraRequest } from '../../../shared/api/api.gen'
import { Field, Input, OpConfirm, OpNote, Select, toast, useSend } from '../../../shared/ui/console'
import { refreshBoxes } from '../boxes/boxQueries'
import type { BoxRackSummary } from '../boxes/boxTypes'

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

/** Camera dàn gắn theo số kệ, không phân biệt dãy: hai dãy có cùng số kệ thì chưa gắn được. */
export function summarizeRacksForPairing(index: readonly BoxRackSummary[], devices: DeviceResponse[]): RackPairingSummary[] {
  const byRackNo = new Map<number, BoxRackSummary[]>()
  for (const r of index) {
    if (!r.isLoose) byRackNo.set(r.rackNo, [...(byRackNo.get(r.rackNo) ?? []), r])
  }

  const railCams = devices.filter((d) => d.deviceType === 'RailCamera' && d.status !== 'Removed' && d.scopeType === 'Rack')

  return Array.from(byRackNo.entries())
    .sort((a, b) => a[0] - b[0])
    .map(([rackNo, racks]) => {
      const rackCode = `R${String(rackNo).padStart(2, '0')}`
      const rackName = racks.find((r) => r.rackName)?.rackName ?? `Kệ ${racks[0].rowCode}${rackNo}`
      const tiers = Math.max(...racks.map((r) => r.tiers))
      const columns = Math.max(...racks.map((r) => r.columns))
      const totalSlots = racks.reduce((sum, r) => sum + r.total, 0)
      const numberedSlots = racks.reduce((sum, r) => sum + r.numbered, 0)
      const expected = tiers * columns
      const gridReady = racks.length === 1 && numberedSlots === expected && totalSlots === expected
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
      void refreshBoxes(queryClient)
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
