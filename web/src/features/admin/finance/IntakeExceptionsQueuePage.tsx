/* /admin/intake-exceptions — Hàng đợi xét duyệt ngoại lệ cua chết trước khi có ảnh thả hộp (Mốc 1 giải ngân). */
import { useState } from 'react'
import { CheckCircle2, XCircle } from '../../../shared/ui/icons'
import type { IntakeExceptionResponse, ReviewIntakeExceptionRequest } from '../../../shared/api/api.gen'
import {
  AuthImage, Field, OpBadge, OpBtn, OpConfirm, OpDl, OpHeading, OpPanel, OpTable, QueryView, TextArea, formatDateTime, useGet, useSend,
} from '../../../shared/ui/console'
import { exceptionStatusLabel } from '../../operator/opA'
import { Cell } from '../quality/shared'

function ReviewExceptionDialog({ item, decision, onClose }: {
  item: IntakeExceptionResponse
  decision: 'Approve' | 'Reject'
  onClose: () => void
}) {
  const [note, setNote] = useState('')
  const send = useSend<IntakeExceptionResponse, ReviewIntakeExceptionRequest>(
    'post',
    `/api/admin/intake-exceptions/${item.exceptionId}/review`,
    {
      quietError: true,
      success: decision === 'Approve' ? 'Đã duyệt ngoại lệ cua chết trước thả.' : 'Đã từ chối hồ sơ ngoại lệ.',
      onSuccess: onClose,
    },
  )
  const needsNote = decision === 'Reject'
  return (
    <OpConfirm
      title={decision === 'Approve' ? 'Duyệt ngoại lệ cua chết' : 'Từ chối ngoại lệ cua chết'}
      sub={`${item.exceptionNo} · ${item.crabCode} · Lô ${item.batchCode}`}
      confirmLabel={decision === 'Approve' ? 'Duyệt ngoại lệ' : 'Từ chối'}
      variant={decision === 'Approve' ? 'primary' : 'danger'}
      pending={send.isPending}
      error={send.error}
      disabled={needsNote && note.trim().length < 5}
      onClose={onClose}
      onConfirm={() => send.mutate({ decision, note: note.trim() || null, rowVersion: item.rowVersion })}
    >
      <OpDl items={[
        { label: 'Phiếu nhận / Thời điểm nhận', value: `${item.receiptNo} · ${formatDateTime(item.receivedAt)}` },
        { label: 'Thời điểm báo chết', value: formatDateTime(item.diedAt) },
        { label: 'Người gửi & Lý do', value: `${item.submittedByName}: ${item.reason}` },
      ]} />
      <AuthImage path={`/api/operators/me/evidence/${item.evidenceId}/image`} alt={`Ảnh ngoại lệ ${item.crabCode}`} square />
      <Field label={needsNote ? 'Lý do từ chối' : 'Ghi chú duyệt'} required={needsNote} hint={needsNote ? 'Ít nhất 5 ký tự' : undefined}>
        <TextArea rows={2} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export default function IntakeExceptionsQueuePage() {
  const [status, setStatus] = useState<'PendingReview' | 'Approved' | 'Rejected' | ''>('PendingReview')
  const [target, setTarget] = useState<{ item: IntakeExceptionResponse; decision: 'Approve' | 'Reject' } | null>(null)
  const list = useGet<IntakeExceptionResponse[]>('/api/admin/intake-exceptions', status ? { status } : undefined)

  return (
    <>
      <OpHeading
        eyebrow="Tiền"
        title="Ngoại lệ cua chết trước ảnh thả"
        description="Xét duyệt trường hợp cua chết sau khi kiểm đầu vào nhưng trước khi kịp thả hộp chụp ảnh xác nhận Mốc 1."
      />
      <div className="op-toolbar" style={{ flexWrap: 'wrap', gap: 6 }}>
        <OpBtn sm variant={status === 'PendingReview' ? 'selected' : 'outline'} onClick={() => setStatus('PendingReview')}>Chờ duyệt</OpBtn>
        <OpBtn sm variant={status === 'Approved' ? 'selected' : 'outline'} onClick={() => setStatus('Approved')}>Đã duyệt</OpBtn>
        <OpBtn sm variant={status === 'Rejected' ? 'selected' : 'outline'} onClick={() => setStatus('Rejected')}>Từ chối</OpBtn>
        <OpBtn sm variant={status === '' ? 'selected' : 'outline'} onClick={() => setStatus('')}>Tất cả</OpBtn>
      </div>
      <QueryView query={list}>
        {(rows) => (
          <OpPanel>
            <OpTable
              rows={rows}
              rowKey={(r) => r.exceptionId}
              empty="Không có hồ sơ ngoại lệ nào"
              columns={[
                { key: 'ex', header: 'Mã & Lô', cell: (r) => <Cell main={<><b className="op-mono">{r.exceptionNo}</b> · {r.batchCode}</>} sub={`Mã cua ${r.crabCode} · ${r.receiptNo}`} /> },
                { key: 'reason', header: 'Lý do', cell: (r) => <Cell main={r.reason} sub={`Gửi bởi ${r.submittedByName}`} /> },
                { key: 'at', header: 'Nhận / Chết', cell: (r) => <Cell main={formatDateTime(r.receivedAt)} sub={`Chết ${formatDateTime(r.diedAt)}`} /> },
                { key: 'st', header: 'Trạng thái', cell: (r) => <OpBadge tone={r.reviewStatus === 'Approved' ? 'ok' : r.reviewStatus === 'Rejected' ? 'danger' : 'warn'}>{exceptionStatusLabel(r.reviewStatus)}</OpBadge> },
                {
                  key: 'act',
                  header: '',
                  cell: (r) => r.reviewStatus === 'PendingReview' ? (
                    <span className="op-inline">
                      <OpBtn sm onClick={() => setTarget({ item: r, decision: 'Approve' })}><CheckCircle2 size={14} /> Duyệt</OpBtn>
                      <OpBtn sm variant="danger" onClick={() => setTarget({ item: r, decision: 'Reject' })}><XCircle size={14} /> Từ chối</OpBtn>
                    </span>
                  ) : (
                    r.reviewNote ? <small className="rd-muted">{r.reviewNote}</small> : null
                  ),
                },
              ]}
            />
          </OpPanel>
        )}
      </QueryView>
      {target && <ReviewExceptionDialog item={target.item} decision={target.decision} onClose={() => setTarget(null)} />}
    </>
  )
}
