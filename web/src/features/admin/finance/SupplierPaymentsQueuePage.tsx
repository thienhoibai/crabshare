/* /admin/supplier-payments — Hàng đợi duyệt chứng từ trả công nợ vựa & đề nghị điều chỉnh công nợ (gia hạn, giảm trừ, đảo thanh toán, tranh chấp). */
import { useState } from 'react'
import { CheckCircle2, Download, XCircle } from '../../../shared/ui/icons'
import type {
  AdminPayableAdjustmentQueueItem,
  AdminSupplierPaymentQueueItem,
  ReviewPayableAdjustmentRequest,
  ReviewSupplierPaymentRequest,
} from '../../../shared/api/api.gen'
import {
  AuthImage, Field, OpBadge, OpBtn, OpConfirm, OpDl, OpFacts, OpHeading, OpNote, OpPanel, OpTable, OpTabs, QueryView, TextArea, errorMessage,
  formatDate, formatDateTime, formatVnd, http, toast, useGet, useSend,
} from '../../../shared/ui/console'
import { adjustmentKindLabel, paymentReviewStatusLabel, proofKindLabel } from '../../operator/opA'
import { Cell } from '../quality/shared'

type Tab = 'payments' | 'adjustments'
type StatusFilter = 'PendingReview' | 'Verified' | 'Rejected' | ''
type AdjFilter = 'PendingReview' | 'Approved' | 'Rejected' | ''

async function openProofDownload(url: string, fallback: string) {
  const res = await http.get<Blob>(url, { responseType: 'blob' })
  const href = URL.createObjectURL(res.data)
  try {
    const a = document.createElement('a')
    a.href = href
    a.download = fallback
    a.click()
  } finally {
    window.setTimeout(() => URL.revokeObjectURL(href), 1000)
  }
}

function PaymentReviewDialog({ item, decision, onClose }: {
  item: AdminSupplierPaymentQueueItem
  decision: 'Verify' | 'Reject'
  onClose: () => void
}) {
  const isReport = item.itemKind === 'Report'
  const [note, setNote] = useState('')
  const send = useSend<unknown, ReviewSupplierPaymentRequest>(
    'post',
    isReport
      ? `/api/admin/supplier-payment-reports/${item.paymentId}/review`
      : `/api/admin/supplier-payments/${item.paymentId}/review`,
    {
      quietError: true,
      success: decision === 'Verify'
        ? (isReport ? 'Đã xác nhận báo trả tổng cho cả nhóm phiếu.' : 'Đã xác nhận chứng từ trả vựa.')
        : (isReport ? 'Đã từ chối báo trả tổng và nhả phần chờ trên các phiếu liên quan.' : 'Đã từ chối chứng từ trả vựa.'),
      onSuccess: onClose,
    },
  )
  const needsNote = decision === 'Reject'
  const invalid = needsNote && note.trim().length < 5

  return (
    <OpConfirm
      title={decision === 'Verify'
        ? (isReport ? 'Xác nhận báo trả tổng' : 'Xác nhận chứng từ trả vựa')
        : (isReport ? 'Từ chối báo trả tổng' : 'Từ chối chứng từ trả vựa')}
      sub={`${item.paymentNo} · ${item.supplierName} · Lô ${item.batchCode}`}
      confirmLabel={decision === 'Verify' ? 'Xác nhận đã trả' : 'Từ chối'}
      variant={decision === 'Verify' ? 'primary' : 'danger'}
      pending={send.isPending}
      error={send.error}
      disabled={invalid}
      onClose={onClose}
      onConfirm={() => send.mutate({ decision, note: note.trim() || null, rowVersion: item.rowVersion })}
    >
      <OpDl items={[
        {
          label: isReport ? 'Phạm vi phân bổ' : 'Mã công nợ / Phiếu nhận',
          value: isReport
            ? `${item.allocations?.length ?? 0} phiếu nhận (${item.poNo})`
            : `${item.payableNo} · ${item.receiptNo}`,
        },
        { label: 'Số tiền báo trả', value: formatVnd(item.amountVnd), total: true },
        { label: 'Còn lại trước duyệt', value: formatVnd(item.payableRemainingVnd) },
        { label: 'Loại chứng từ', value: `${proofKindLabel(item.proofKind)} · ${item.paymentReference || 'Không có mã GD'}` },
      ]} />
      {isReport && item.allocations && item.allocations.length > 0 && (
        <OpTable
          rows={item.allocations}
          rowKey={(a) => a.paymentId}
          columns={[
            { key: 'rc', header: 'Phiếu nhận / Mã nợ', cell: (a) => <><b className="op-mono">{a.receiptNo}</b> · <span className="op-mono">{a.payableNo}</span></> },
            { key: 'amt', header: 'Phân bổ', num: true, cell: (a) => formatVnd(a.amountVnd) },
          ]}
        />
      )}
      {item.documentUrl && (
        <div className="op-inline" style={{ gap: 10 }}>
          <AuthImage path={item.documentUrl} alt={`Chứng từ ${item.paymentNo}`} square />
          <OpBtn
            type="button"
            sm
            variant="ghost"
            onClick={() => openProofDownload(item.documentUrl!, `${item.paymentNo}.jpg`).catch((e) => toast(errorMessage(e)))}
          >
            <Download size={14} /> Tải chứng từ
          </OpBtn>
        </div>
      )}
      <Field label={needsNote ? 'Lý do từ chối' : 'Ghi chú kiểm tra'} required={needsNote} hint={needsNote ? 'Ít nhất 5 ký tự' : undefined}>
        <TextArea rows={2} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

function AdjustmentReviewDialog({ item, decision, onClose }: {
  item: AdminPayableAdjustmentQueueItem
  decision: 'Approve' | 'Reject'
  onClose: () => void
}) {
  const [note, setNote] = useState('')
  const send = useSend<unknown, ReviewPayableAdjustmentRequest>(
    'post',
    `/api/admin/supplier-adjustments/${item.adjustmentId}/review`,
    {
      quietError: true,
      success: decision === 'Approve' ? 'Đã duyệt điều chỉnh công nợ.' : 'Đã từ chối điều chỉnh công nợ.',
      onSuccess: onClose,
    },
  )
  const needsNote = decision === 'Reject'
  const invalid = needsNote && note.trim().length < 5

  return (
    <OpConfirm
      title={decision === 'Approve' ? 'Duyệt điều chỉnh công nợ' : 'Từ chối điều chỉnh công nợ'}
      sub={`${item.adjustmentNo} · ${adjustmentKindLabel(item.adjustmentKind)}`}
      confirmLabel={decision === 'Approve' ? 'Duyệt điều chỉnh' : 'Từ chối'}
      variant={decision === 'Approve' ? 'primary' : 'danger'}
      pending={send.isPending}
      error={send.error}
      disabled={invalid}
      onClose={onClose}
      onConfirm={() => send.mutate({ decision, note: note.trim() || null, rowVersion: item.rowVersion })}
    >
      <OpDl items={[
        { label: 'Lô / Nhà cung cấp', value: `${item.batchCode} · ${item.supplierName}` },
        ...(item.afterDueDate ? [{ label: 'Gia hạn đến ngày', value: formatDate(item.afterDueDate) }] : []),
        ...(item.amountVnd ? [{ label: 'Số tiền điều chỉnh', value: formatVnd(item.amountVnd), total: true }] : []),
        { label: 'Lý do của trại', value: item.reason },
      ]} />
      {item.documentUrl && (
        <div className="op-inline" style={{ gap: 10 }}>
          <AuthImage path={item.documentUrl} alt={`Chứng từ ${item.adjustmentNo}`} square />
          <OpBtn
            type="button"
            sm
            variant="ghost"
            onClick={() => openProofDownload(item.documentUrl!, `${item.adjustmentNo}.jpg`).catch((e) => toast(errorMessage(e)))}
          >
            <Download size={14} /> Tải tệp
          </OpBtn>
        </div>
      )}
      <Field label={needsNote ? 'Lý do từ chối' : 'Ghi chú duyệt'} required={needsNote} hint={needsNote ? 'Ít nhất 5 ký tự' : undefined}>
        <TextArea rows={2} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export default function SupplierPaymentsQueuePage() {
  const [tab, setTab] = useState<Tab>('payments')
  const [payFilter, setPayFilter] = useState<StatusFilter>('PendingReview')
  const [adjFilter, setAdjFilter] = useState<AdjFilter>('PendingReview')
  const [payReview, setPayReview] = useState<{ item: AdminSupplierPaymentQueueItem; decision: 'Verify' | 'Reject' } | null>(null)
  const [adjReview, setAdjReview] = useState<{ item: AdminPayableAdjustmentQueueItem; decision: 'Approve' | 'Reject' } | null>(null)

  const payments = useGet<AdminSupplierPaymentQueueItem[]>(
    '/api/admin/supplier-payments',
    payFilter ? { status: payFilter } : undefined,
  )
  const adjustments = useGet<AdminPayableAdjustmentQueueItem[]>(
    '/api/admin/supplier-adjustments',
    adjFilter ? { status: adjFilter } : undefined,
  )

  return (
    <>
      <OpHeading
        eyebrow="Tiền"
        title="Đối soát chứng từ trả vựa"
        description="Kiểm tra bằng chứng trả công nợ vựa do hộ nuôi gửi, và duyệt đề nghị gia hạn, giảm trừ."
      />

      <OpTabs
        value={tab}
        onChange={setTab}
        items={[
          { key: 'payments', label: 'Chứng từ trả vựa', count: payments.data?.filter((x) => x.reviewStatus === 'PendingReview').length || undefined },
          { key: 'adjustments', label: 'Điều chỉnh công nợ', count: adjustments.data?.filter((x) => x.reviewStatus === 'PendingReview').length || undefined },
        ]}
      />

      {tab === 'payments' ? (
        <>
          <div className="op-toolbar" style={{ flexWrap: 'wrap', gap: 6 }}>
            <OpBtn sm variant={payFilter === 'PendingReview' ? 'selected' : 'outline'} onClick={() => setPayFilter('PendingReview')}>Chờ kiểm tra</OpBtn>
            <OpBtn sm variant={payFilter === 'Verified' ? 'selected' : 'outline'} onClick={() => setPayFilter('Verified')}>Đã xác nhận</OpBtn>
            <OpBtn sm variant={payFilter === 'Rejected' ? 'selected' : 'outline'} onClick={() => setPayFilter('Rejected')}>Đã từ chối</OpBtn>
            <OpBtn sm variant={payFilter === '' ? 'selected' : 'outline'} onClick={() => setPayFilter('')}>Tất cả</OpBtn>
          </div>
          <QueryView query={payments}>
            {(rows) => (
              <div className="op-stack">
                {payFilter === 'PendingReview' && rows.length > 0 && (
                  <OpFacts items={[
                    { label: 'Chứng từ chờ kiểm tra', value: rows.length, tone: 'warn' },
                    { label: 'Tổng tiền chờ xác nhận', value: formatVnd(rows.reduce((s, r) => s + r.amountVnd, 0)) },
                  ]} />
                )}
                <OpPanel>
                  <OpTable
                    rows={rows}
                    rowKey={(r) => `${r.itemKind ?? 'LegacyPayment'}-${r.paymentId}`}
                    empty="Không có chứng từ trả vựa nào"
                    columns={[
                      {
                        key: 'no',
                        header: 'Lô & Khoản nợ',
                        cell: (r) => (
                          <Cell
                            main={(
                              <>
                                <b>{r.batchCode}</b> · <span className="op-mono">{r.itemKind === 'Report' ? r.poNo : r.payableNo}</span>
                                {r.itemKind === 'Report' && (
                                  <> <OpBadge tone="info">Báo trả tổng · {r.allocations?.length ?? 0} phiếu</OpBadge></>
                                )}
                              </>
                            )}
                            sub={r.supplierName}
                          />
                        ),
                      },
                      { key: 'pm', header: 'Chứng từ', cell: (r) => <Cell main={<><b className="op-mono">{r.paymentNo}</b> · {proofKindLabel(r.proofKind)}</>} sub={`${r.paymentReference || 'Không mã GD'} · ${formatDateTime(r.paidAt)}`} /> },
                      { key: 'amt', header: 'Số tiền', num: true, cell: (r) => <><b className="rd-num">{formatVnd(r.amountVnd)}</b><br /><small className="rd-muted">Nộp bởi {r.submittedByName}</small></> },
                      { key: 'st', header: 'Trạng thái', cell: (r) => <OpBadge tone={r.reviewStatus === 'Verified' ? 'ok' : r.reviewStatus === 'Rejected' ? 'danger' : 'info'}>{paymentReviewStatusLabel(r.reviewStatus)}</OpBadge> },
                      {
                        key: 'act',
                        header: '',
                        cell: (r) => r.reviewStatus === 'PendingReview' ? (
                          <span className="op-inline">
                            <OpBtn sm onClick={() => setPayReview({ item: r, decision: 'Verify' })}><CheckCircle2 size={14} /> Xác nhận</OpBtn>
                            <OpBtn sm variant="danger" onClick={() => setPayReview({ item: r, decision: 'Reject' })}><XCircle size={14} /> Từ chối</OpBtn>
                          </span>
                        ) : (
                          r.reviewNote ? <small className="rd-muted">{r.reviewNote}</small> : null
                        ),
                      },
                    ]}
                  />
                </OpPanel>
              </div>
            )}
          </QueryView>
        </>
      ) : (
        <>
          <div className="op-toolbar" style={{ flexWrap: 'wrap', gap: 6 }}>
            <OpBtn sm variant={adjFilter === 'PendingReview' ? 'selected' : 'outline'} onClick={() => setAdjFilter('PendingReview')}>Chờ duyệt</OpBtn>
            <OpBtn sm variant={adjFilter === 'Approved' ? 'selected' : 'outline'} onClick={() => setAdjFilter('Approved')}>Đã duyệt</OpBtn>
            <OpBtn sm variant={adjFilter === 'Rejected' ? 'selected' : 'outline'} onClick={() => setAdjFilter('Rejected')}>Từ chối</OpBtn>
            <OpBtn sm variant={adjFilter === '' ? 'selected' : 'outline'} onClick={() => setAdjFilter('')}>Tất cả</OpBtn>
          </div>
          <QueryView query={adjustments}>
            {(rows) => (
              <OpPanel>
                <OpTable
                  rows={rows}
                  rowKey={(r) => r.adjustmentId}
                  empty="Không có đề nghị điều chỉnh công nợ nào"
                  columns={[
                    { key: 'no', header: 'Lô & Vựa', cell: (r) => <Cell main={<><b>{r.batchCode}</b> · <span className="op-mono">{r.payableNo}</span></>} sub={r.supplierName} /> },
                    { key: 'kind', header: 'Đề nghị', cell: (r) => <Cell main={adjustmentKindLabel(r.adjustmentKind)} sub={r.reason} /> },
                    { key: 'val', header: 'Giá trị / Hạn mới', cell: (r) => r.afterDueDate ? formatDate(r.afterDueDate) : r.amountVnd ? formatVnd(r.amountVnd) : '—' },
                    { key: 'st', header: 'Trạng thái', cell: (r) => <OpBadge tone={r.reviewStatus === 'Approved' ? 'ok' : r.reviewStatus === 'Rejected' ? 'danger' : 'info'}>{paymentReviewStatusLabel(r.reviewStatus)}</OpBadge> },
                    {
                      key: 'act',
                      header: '',
                      cell: (r) => r.reviewStatus === 'PendingReview' ? (
                        <span className="op-inline">
                          <OpBtn sm onClick={() => setAdjReview({ item: r, decision: 'Approve' })}><CheckCircle2 size={14} /> Duyệt</OpBtn>
                          <OpBtn sm variant="danger" onClick={() => setAdjReview({ item: r, decision: 'Reject' })}><XCircle size={14} /> Từ chối</OpBtn>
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
        </>
      )}

      {payReview && <PaymentReviewDialog item={payReview.item} decision={payReview.decision} onClose={() => setPayReview(null)} />}
      {adjReview && <AdjustmentReviewDialog item={adjReview.item} decision={adjReview.decision} onClose={() => setAdjReview(null)} />}
      <OpNote tone="info">Chỉ Admin không phải người nộp chứng từ mới được kiểm và xác nhận hồ sơ này.</OpNote>
    </>
  )
}
