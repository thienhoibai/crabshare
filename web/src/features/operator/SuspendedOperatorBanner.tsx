/* Banner thông báo hộ nuôi đang tạm dừng tạo Lô mới và form gửi/cập nhật kháng nghị (POST /api/operators/me/appeal). */
import { useState } from 'react'
import type { OperatorDecisionRequest, OperatorResponse } from '../../shared/api/api.gen'
import { Field, OpBtn, OpConfirm, OpNote, TextArea, formatDateTime, useSend } from '../../shared/ui/console'

export default function SuspendedOperatorBanner({ operator }: { operator: OperatorResponse }) {
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  const appeal = useSend<OperatorResponse, OperatorDecisionRequest>('post', '/api/operators/me/appeal', {
    success: 'Đã gửi kháng nghị tới quản trị viên.',
    onSuccess: () => setOpen(false),
    quietError: true,
  })
  const canAppeal = operator.memberRole === 'Owner'
  const openModal = () => {
    appeal.reset()
    setReason(operator.appealReason ?? '')
    setOpen(true)
  }

  return (
    <>
      <OpNote tone="danger">
        <div className="op-stack" style={{ gap: 8 }}>
          <p>
            <b>Hộ nuôi đang tạm dừng tạo Lô mới</b>
            {operator.suspensionReason ? `: ${operator.suspensionReason}` : '.'} Các Lô đang chạy vẫn tiếp tục vận hành tới quyết toán.
          </p>
          {operator.appealReason && (
            <p className="rd-muted">
              Đã gửi kháng nghị{operator.appealedAt ? ` lúc ${formatDateTime(operator.appealedAt)}` : ''}: “{operator.appealReason}” — đang chờ Admin xem xét.
            </p>
          )}
          {canAppeal && (
            <div className="op-inline">
              <OpBtn sm variant={operator.appealReason ? 'ghost' : 'danger'} onClick={openModal}>
                {operator.appealReason ? 'Cập nhật kháng nghị' : 'Gửi kháng nghị'}
              </OpBtn>
            </div>
          )}
        </div>
      </OpNote>

      {open && (
        <OpConfirm
          title="Kháng nghị tạm dừng hộ nuôi"
          sub={operator.legalName}
          confirmLabel="Gửi kháng nghị"
          pending={appeal.isPending}
          error={appeal.error}
          disabled={!reason.trim()}
          onConfirm={() => appeal.mutate({ reason: reason.trim() })}
          onClose={() => setOpen(false)}
        >
          {operator.suspensionReason && <OpNote tone="info">Lý do tạm dừng: {operator.suspensionReason}</OpNote>}
          <Field name="reason" label="Nội dung giải trình / kháng nghị" required hint="Nêu rõ biện pháp đã khắc phục để Admin xem xét khôi phục.">
            <TextArea rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} autoFocus />
          </Field>
        </OpConfirm>
      )}
    </>
  )
}
