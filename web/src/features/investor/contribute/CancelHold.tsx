/* Huỷ giữ chỗ khi tiền chưa về (DELETE /api/contributions/{id}): nút nằm trong "Tuỳ chọn khác", xác nhận rồi mới huỷ. */
import { useState } from 'react'
import type { ContributionResponse } from '../../../shared/api/api.gen'
import { OpBtn, OpConfirm, OpMore, formatVnd, useSend } from '../../../shared/ui/console'
import { LotName } from '../../../shared/lots/lots'

export function CancelHold({ reservation, note, onCancelled }: {
  reservation: ContributionResponse
  /** Câu nói trong hộp xác nhận: huỷ thì mất gì. */
  note: string
  onCancelled?: () => void
}) {
  const [cancelling, setCancelling] = useState(false)
  const cancel = useSend('delete', `/api/contributions/${reservation.contributionId}`, {
    success: 'Đã huỷ giữ chỗ.',
    quietError: true,
    onSuccess: () => { setCancelling(false); onCancelled?.() },
  })
  return (
    <>
      <OpMore label="Tuỳ chọn khác">
        <OpBtn variant="ghost" sm onClick={() => { cancel.reset(); setCancelling(true) }}>Huỷ giữ chỗ</OpBtn>
      </OpMore>
      {cancelling && (
        <OpConfirm
          title="Huỷ giữ chỗ"
          sub={<>{formatVnd(reservation.amount)} ở <LotName code={reservation.batchCode} title={reservation.batchTitle} /></>}
          confirmLabel="Huỷ giữ chỗ"
          variant="danger"
          pending={cancel.isPending}
          error={cancel.error}
          onConfirm={() => cancel.mutate()}
          onClose={() => setCancelling(false)}
        >
          <p className="rd-muted">{note}</p>
        </OpConfirm>
      )}
    </>
  )
}
