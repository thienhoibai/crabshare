/* Lô ký trước trả sau, đã trả tiền: chờ người nuôi ký. Quá hạn mà hợp đồng chưa đủ chữ ký (kể cả bản ký tay còn chờ Admin) thì nhà đầu tư rút lại được (POST /api/contributions/{id}/withdraw).
   Hạn và quyền rút do máy chủ quyết định (operatorSignDueAt, canWithdraw). */
import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { ContributionResponse } from '../../../shared/api/api.gen'
import { OpBtn, OpConfirm, OpNote, formatDateTime, formatVnd, useSend } from '../../../shared/ui/console'

export function OperatorWait({ reservation, fundingDeadline, onWithdrawn }: {
  reservation: ContributionResponse
  fundingDeadline: string | null
  onWithdrawn: (amount: number) => void
}) {
  const queryClient = useQueryClient()
  const [confirming, setConfirming] = useState(false)
  const withdraw = useSend('post', `/api/contributions/${reservation.contributionId}/withdraw`, {
    quietError: true,
    onSuccess: () => onWithdrawn(reservation.amount),
  })
  return (
    <>
      <OpNote tone="ok">
        {reservation.canWithdraw
          ? `Đã nhận ${formatVnd(reservation.amount)}. Hợp đồng chưa đủ chữ ký sau 24 giờ. Bạn rút lại được và được hoàn đủ 100%.`
          : `Đã nhận ${formatVnd(reservation.amount)}. Chờ người nuôi ký trước ${formatDateTime(reservation.operatorSignDueAt)}.`}
        {fundingDeadline && ` Lô đóng lúc ${formatDateTime(fundingDeadline)}. Người nuôi chưa ký trước giờ đó thì bạn được hoàn đủ.`}
      </OpNote>
      {reservation.canWithdraw && (
        <div className="op-formfoot">
          <OpBtn variant="ghost" onClick={() => { withdraw.reset(); setConfirming(true) }}>Rút lại, hoàn đủ 100%</OpBtn>
        </div>
      )}
      {confirming && (
        <OpConfirm
          title="Rút lại khoản góp"
          sub={`${formatVnd(reservation.amount)} ở Lô ${reservation.batchCode}`}
          confirmLabel="Rút lại, hoàn đủ 100%"
          variant="danger"
          pending={withdraw.isPending}
          error={withdraw.error}
          // Máy chủ từ chối (người nuôi vừa ký, hoặc chưa quá hạn) thì tải lại để trang đúng với dữ liệu mới.
          onConfirm={() => withdraw.mutate(undefined, { onError: () => void queryClient.invalidateQueries() })}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">
            Bạn rút lại {formatVnd(reservation.amount)} ở Lô {reservation.batchCode}. Chỗ của bạn được trả lại và khoản này được hoàn đủ 100%.
          </p>
        </OpConfirm>
      )}
    </>
  )
}
