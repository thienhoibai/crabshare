/* Công nợ phải trả nhà cung cấp của Lô (WF-04 Phương án A):
   - Nhóm theo từng vựa -> từng phiếu nhận (PO / GR), lọc Quá hạn / Sắp đến hạn / Thiếu chứng từ bàn giao.
   - Ghi nhận đã trả vựa (kèm Idempotency-Key + chứng từ), tải chứng từ bàn giao, xin gia hạn / giảm trừ / đảo soát / tranh chấp.
   - Lô trả thẳng (paysSupplierDirectly): CrabShare trả tiền cua, hộ nuôi chỉ báo trả phần vượt ngân sách. Lô cũ: tiền về hộ nuôi rồi hộ nuôi tự trả. */
import { useMemo, useRef, useState } from 'react'
import { AlertTriangle, CheckCircle2, Download, ReceiptText, Upload } from '../../../../shared/ui/icons'
import type {
  BatchSupplierPayablesResponse,
  PayableAdjustmentResponse,
  SupplierDocumentResponse,
  SupplierPayableDetailResponse,
  SupplierPayableSummaryResponse,
  SupplierPaymentReportResponse,
  SupplierPaymentResponse,
} from '../../../../shared/api/api.gen'
import {
  AuthImage, Field, Input, MoneyInput, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFacts, OpKv, OpModal, OpMore, OpNote, OpPanel, OpTable,
  QueryView, Select, TextArea, errorMessage, formatDate, formatDateTime, formatVnd, http, toast, useGet,
} from '../../../../shared/ui/console'
import { adjustmentKindLabel, docKindLabel, num, paymentReviewStatusLabel, proofKindLabel, todayIso, useAction } from '../../opA'
import { LotName } from '../../../../shared/lots/lots'
import { shortCode } from '../../../../shared/lib/shortCode'

type PayableFilter = 'all' | 'overdue' | 'dueSoon' | 'missingDocs' | 'needsReconciliation'

const PAYABLE_STATUS_MAP: Record<string, { label: string; tone: 'ok' | 'warn' | 'info' | 'danger' | 'mute' }> = {
  Open: { label: 'Chưa trả', tone: 'warn' },
  Unpaid: { label: 'Chưa trả', tone: 'warn' },
  Partial: { label: 'Đã trả một phần', tone: 'info' },
  PartiallyPaid: { label: 'Đã trả một phần', tone: 'info' },
  Paid: { label: 'Đã trả đủ', tone: 'ok' },
  NeedsReconciliation: { label: 'Cần đối soát dư / hoàn', tone: 'danger' },
  Adjusted: { label: 'Đã điều chỉnh', tone: 'mute' },
  Cancelled: { label: 'Đã huỷ', tone: 'mute' },
}

const vnNowLocal = () => new Date(Date.now() + 7 * 3_600_000).toISOString().slice(0, 16)
const newIdemKey = () => (typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `pay-${Date.now()}-${Math.random()}`)

const enc = encodeURIComponent

async function downloadAuthFile(path: string, fallbackName: string) {
  const res = await http.get<Blob>(path, { responseType: 'blob' })
  const url = URL.createObjectURL(res.data)
  try {
    const a = document.createElement('a')
    a.href = url
    a.download = fallbackName
    a.click()
  } finally {
    window.setTimeout(() => URL.revokeObjectURL(url), 1000)
  }
}

function PayableStatusBadges({ p }: { p: SupplierPayableSummaryResponse }) {
  const meta = PAYABLE_STATUS_MAP[p.status] ?? { label: p.status, tone: 'mute' as const }
  const reportedFullPending = p.remainingVnd > 0 && p.pendingPaidVnd >= p.remainingVnd
  return (
    <span className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
      <OpBadge tone={meta.tone}>{meta.label}</OpBadge>
      {(p.overpaidVnd ?? 0) > 0 && <OpBadge tone="danger">Dư trả {formatVnd(p.overpaidVnd ?? 0)}</OpBadge>}
      {p.isSettledByCreditNote && <OpBadge tone="ok">Đã giảm trừ đủ</OpBadge>}
      {p.isOverdue && <OpBadge tone="danger">Quá hạn trả</OpBadge>}
      {!p.isOverdue && p.isDueSoon && <OpBadge tone="warn">Sắp đến hạn</OpBadge>}
      {reportedFullPending && <OpBadge tone="info">Đã báo trả đủ, chờ kiểm tra</OpBadge>}
      {!p.hasHandoverDocs && <OpBadge tone="warn">Thiếu chứng từ bàn giao</OpBadge>}
      {p.reconciliationFlag === 'Disputed' && <OpBadge tone="danger">Đang tranh chấp</OpBadge>}
      <OpBadge tone={p.supplierVerifiedHandover ? 'ok' : 'mute'}>{p.partnerReconciliationLabel}</OpBadge>
    </span>
  )
}

function DocAttachmentLink({ fileUrl, labelText, filename }: { fileUrl: string | null | undefined; labelText: string; filename: string }) {
  const [busy, setBusy] = useState(false)
  if (!fileUrl) return <span>—</span>
  return (
    <OpBtn
      type="button"
      sm
      variant="ghost"
      disabled={busy}
      onClick={async () => {
        setBusy(true)
        try {
          await downloadAuthFile(fileUrl, filename)
        } catch (err) {
          toast(errorMessage(err), 'danger')
        } finally {
          setBusy(false)
        }
      }}
    >
      <Download size={13} /> {busy ? 'Đang tải…' : labelText}
    </OpBtn>
  )
}

function ReportPaymentModal({ payable, onClose }: { payable: SupplierPayableSummaryResponse; onClose: () => void }) {
  const maxReportable = Math.max(0, payable.reportableRemainingVnd)
  const [amountVnd, setAmountVnd] = useState<number | null>(maxReportable > 0 ? maxReportable : null)
  const [paidAtLocal, setPaidAtLocal] = useState(() => {
    const now = new Date(Date.now() + 7 * 3_600_000)
    return now.toISOString().slice(0, 16)
  })
  const [paymentMethod, setPaymentMethod] = useState<'BankTransfer' | 'Cash' | 'Other'>('BankTransfer')
  const [paymentReference, setPaymentReference] = useState('')
  const [proofKind, setProofKind] = useState<'OperatorBankSlip' | 'OperatorCashReceipt' | 'SupplierSignedConfirmation'>('OperatorBankSlip')
  const [isOperatorAdvance, setIsOperatorAdvance] = useState(false)
  const [note, setNote] = useState('')
  const [proofFile, setProofFile] = useState<File | null>(null)
  const idemRef = useRef<string>(typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `pay-${Date.now()}`)

  const resetIdempotency = () => {
    idemRef.current = typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `pay-${Date.now()}-${Math.random()}`
  }

  const submit = useAction(async () => {
    if (!proofFile) throw new Error('Vui lòng đính kèm chứng từ thanh toán (ảnh hoặc PDF).')
    const form = new FormData()
    form.append('amountVnd', String(amountVnd ?? 0))
    form.append('paidAt', new Date(`${paidAtLocal}:00+07:00`).toISOString())
    form.append('paymentMethod', paymentMethod)
    if (paymentReference.trim()) form.append('paymentReference', paymentReference.trim())
    form.append('proofKind', proofKind)
    form.append('isOperatorAdvance', isOperatorAdvance ? 'true' : 'false')
    form.append('idempotencyKey', idemRef.current)
    if (note.trim()) form.append('note', note.trim())
    form.append('proof', proofFile)
    return (await http.post<SupplierPaymentResponse>(
      `/api/supplier-payables/${payable.payableId}/payments`,
      form,
      { headers: { 'Idempotency-Key': idemRef.current } },
    )).data
  }, {
    success: 'Đã ghi nhận chứng từ trả vựa và gửi Admin kiểm tra.',
    onSuccess: onClose,
  })

  const overMax = amountVnd !== null && amountVnd > maxReportable
  const invalidAmt = !amountVnd || amountVnd <= 0 || overMax
  return (
    <OpConfirm
      title="Ghi nhận đã trả vựa"
      sub={`${shortCode(payable.payableNo)} · ${payable.supplierName}`}
      confirmLabel="Gửi chứng từ trả nợ"
      pending={submit.isPending}
      error={submit.error}
      disabled={invalidAmt || !paidAtLocal || !proofFile}
      onClose={onClose}
      onConfirm={() => submit.mutate()}
    >
      <OpFacts items={[
        { label: 'Còn phải trả', value: formatVnd(payable.remainingVnd) },
        { label: 'Đang chờ Admin duyệt', value: formatVnd(payable.pendingPaidVnd), tone: payable.pendingPaidVnd > 0 ? 'info' : undefined },
        { label: 'Còn có thể báo trả', value: formatVnd(maxReportable), tone: 'ok' },
      ]} />
      <div className="op-form__row">
        <Field name="amountVnd"
          label="Số tiền đã trả (đ)"
          required
          error={overMax ? `Không vượt quá phần còn có thể báo trả (${formatVnd(maxReportable)})` : undefined}
        >
          <MoneyInput
            value={amountVnd}
            onChange={(v) => { setAmountVnd(v); resetIdempotency() }}
          />
        </Field>
        <Field name="paidAt" label="Thời điểm thanh toán" required>
          <Input
            type="datetime-local"
            value={paidAtLocal}
            onChange={(e) => { setPaidAtLocal(e.target.value); resetIdempotency() }}
          />
        </Field>
      </div>
      <div className="op-form__row">
        <Field name="paymentMethod" label="Hình thức trả" required>
          <Select
            value={paymentMethod}
            onChange={(e) => { setPaymentMethod(e.target.value as 'BankTransfer' | 'Cash' | 'Other'); resetIdempotency() }}
          >
            <option value="BankTransfer">Chuyển khoản ngân hàng</option>
            <option value="Cash">Tiền mặt</option>
            <option value="Other">Hình thức khác</option>
          </Select>
        </Field>
        <Field name="proofKind" label="Loại chứng từ" required>
          <Select
            value={proofKind}
            onChange={(e) => { setProofKind(e.target.value as 'OperatorBankSlip' | 'OperatorCashReceipt' | 'SupplierSignedConfirmation'); resetIdempotency() }}
          >
            <option value="OperatorBankSlip">Uỷ nhiệm chi / biên lai chuyển khoản</option>
            <option value="OperatorCashReceipt">Phiếu chi tiền mặt</option>
            <option value="SupplierSignedConfirmation">Biên nhận có xác nhận của vựa</option>
          </Select>
        </Field>
      </div>
      <Field name="paymentReference" label="Mã giao dịch / số chứng từ" hint="Không bắt buộc nếu trả tiền mặt nhưng nên nhập để đối soát">
        <Input
          value={paymentReference}
          maxLength={100}
          placeholder="VD: FT2612-8891"
          onChange={(e) => { setPaymentReference(e.target.value); resetIdempotency() }}
        />
      </Field>
      <label className="op-inline" style={{ cursor: 'pointer', gap: 8 }}>
        <input
          type="checkbox"
          checked={isOperatorAdvance}
          onChange={(e) => { setIsOperatorAdvance(e.target.checked); resetIdempotency() }}
        />
        <span>Chủ trại tự ứng tiền trả trước cho vựa (đối soát riêng ngoài tài khoản giải ngân Lô)</span>
      </label>
      <Field name="proof" label="Tệp chứng từ thanh toán (ảnh hoặc PDF)" required>
        <input
          type="file"
          accept="image/*,application/pdf"
          aria-label="Tệp chứng từ thanh toán"
          onChange={(e) => { setProofFile(e.target.files?.[0] ?? null); resetIdempotency() }}
        />
      </Field>
      <Field name="note" label="Ghi chú">
        <TextArea rows={2} maxLength={300} value={note} onChange={(e) => { setNote(e.target.value); resetIdempotency() }} />
      </Field>
    </OpConfirm>
  )
}

function UploadDocModal({ payable, onClose }: { payable: SupplierPayableSummaryResponse; onClose: () => void }) {
  const [docKind, setDocKind] = useState<'HandoverReceipt' | 'SupplierConfirmation' | 'AdjustmentProof' | 'PriceQuote'>('HandoverReceipt')
  const [note, setNote] = useState('')
  const [file, setFile] = useState<File | null>(null)

  const upload = useAction(async () => {
    if (!file) throw new Error('Vui lòng chọn tệp chứng từ.')
    const form = new FormData()
    form.append('docKind', docKind)
    if (note.trim()) form.append('note', note.trim())
    form.append('file', file)
    return (await http.post<SupplierDocumentResponse>(`/api/supplier-payables/${payable.payableId}/documents`, form)).data
  }, {
    success: 'Đã tải chứng từ cho khoản công nợ.',
    onSuccess: onClose,
  })

  return (
    <OpConfirm
      title="Tải chứng từ bàn giao / xác nhận"
      sub={`${shortCode(payable.payableNo)} · ${shortCode(payable.receiptNo)}`}
      confirmLabel="Tải chứng từ"
      pending={upload.isPending}
      error={upload.error}
      disabled={!file}
      onClose={onClose}
      onConfirm={() => upload.mutate()}
    >
      <OpNote tone="info">
        Với lô quyết toán theo Chi phí thực tế, tải ít nhất một Biên nhận bàn giao (HandoverReceipt) sẽ tự ghi nhận đúng 1 dòng chi phí Cua giống.
      </OpNote>
      <Field name="docKind" label="Loại tài liệu" required>
        <Select value={docKind} onChange={(e) => setDocKind(e.target.value as typeof docKind)}>
          <option value="HandoverReceipt">Biên nhận bàn giao cua</option>
          <option value="SupplierConfirmation">Xác nhận công nợ / thanh toán của vựa</option>
          <option value="AdjustmentProof">Chứng từ điều chỉnh / gia hạn</option>
          <option value="PriceQuote">Báo giá cua đầu vào</option>
        </Select>
      </Field>
      <Field name="file" label="Tệp chứng từ (ảnh hoặc PDF)" required>
        <input type="file" accept="image/*,application/pdf" aria-label="Tệp chứng từ bàn giao" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
      </Field>
      <Field name="note" label="Ghi chú">
        <Input value={note} maxLength={300} placeholder="VD: Phiếu cân bàn giao tại trại có chữ ký tài xế" onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

function AdjustmentModal({ payable, verifiedPayments, onClose }: {
  payable: SupplierPayableSummaryResponse
  verifiedPayments: SupplierPaymentResponse[]
  onClose: () => void
}) {
  const [kind, setKind] = useState<'DueDateExtension' | 'CreditNoteReduction' | 'PaymentReversal' | 'Dispute'>('DueDateExtension')
  const [afterDueDate, setAfterDueDate] = useState('')
  const [amountVnd, setAmountVnd] = useState<number | null>(null)
  const [relatedPaymentId, setRelatedPaymentId] = useState('')
  const [reason, setReason] = useState('')
  const [proof, setProof] = useState<File | null>(null)

  const submit = useAction(async () => {
    const form = new FormData()
    form.append('adjustmentKind', kind)
    form.append('reason', reason.trim())
    if (kind === 'DueDateExtension' && afterDueDate) form.append('afterDueDate', afterDueDate)
    if ((kind === 'CreditNoteReduction' || kind === 'PaymentReversal') && amountVnd) form.append('amountVnd', String(amountVnd))
    if (kind === 'PaymentReversal' && relatedPaymentId) form.append('relatedPaymentId', relatedPaymentId)
    if (proof) form.append('proof', proof)
    return (await http.post<PayableAdjustmentResponse>(`/api/supplier-payables/${payable.payableId}/adjustments`, form)).data
  }, {
    success: 'Đã gửi đề nghị điều chỉnh công nợ tới Admin.',
    onSuccess: onClose,
  })

  const needsDate = kind === 'DueDateExtension'
  const needsAmount = kind === 'CreditNoteReduction' || kind === 'PaymentReversal'
  const maxReduction = payable.netPayableVnd ?? payable.principalAmountVnd
  const exceedsReduction = kind === 'CreditNoteReduction' && amountVnd !== null && amountVnd > maxReduction
  const invalid = !reason.trim()
    || (needsDate && (!afterDueDate || (payable.effectiveDueDate != null && afterDueDate <= payable.effectiveDueDate)))
    || (needsAmount && (!amountVnd || amountVnd <= 0))
    || exceedsReduction
    || (kind === 'DueDateExtension' && !proof)
    || (kind === 'CreditNoteReduction' && !proof)

  return (
    <OpConfirm
      title="Đề nghị điều chỉnh công nợ"
      sub={`${shortCode(payable.payableNo)} · Hạn hiện tại ${payable.effectiveDueDate ? formatDate(payable.effectiveDueDate) : 'Chờ chốt'}`}
      confirmLabel="Gửi đề nghị duyệt"
      pending={submit.isPending}
      error={submit.error}
      disabled={invalid}
      onClose={onClose}
      onConfirm={() => submit.mutate()}
    >
      <Field name="adjustmentKind" label="Loại điều chỉnh" required>
        <Select value={kind} onChange={(e) => setKind(e.target.value as typeof kind)}>
          <option value="DueDateExtension">Gia hạn ngày đến hạn</option>
          <option value="CreditNoteReduction">Giảm trừ công nợ (phiếu giảm giá)</option>
          <option value="PaymentReversal">Đảo giao dịch thanh toán đã duyệt</option>
          <option value="Dispute">Đánh dấu tranh chấp công nợ</option>
        </Select>
      </Field>
      {needsDate && (
        <Field name="afterDueDate"
          label="Ngày đến hạn mới"
          required
          error={afterDueDate && payable.effectiveDueDate != null && afterDueDate <= payable.effectiveDueDate ? `Phải sau hạn hiện tại (${formatDate(payable.effectiveDueDate)})` : undefined}
        >
          <Input type="date" min={todayIso()} value={afterDueDate} onChange={(e) => setAfterDueDate(e.target.value)} />
        </Field>
      )}
      {kind === 'PaymentReversal' && (
        <Field name="relatedPaymentId" label="Giao dịch thanh toán cần đảo (tuỳ chọn)">
          <Select value={relatedPaymentId} onChange={(e) => setRelatedPaymentId(e.target.value)}>
            <option value="">Chọn giao dịch đã duyệt</option>
            {verifiedPayments.map((pm) => (
              <option key={pm.paymentId} value={pm.paymentId}>
                {shortCode(pm.paymentNo)} · {formatVnd(pm.amountVnd)}
              </option>
            ))}
          </Select>
        </Field>
      )}
      {needsAmount && (
        <Field name="amountVnd"
          label="Số tiền điều chỉnh (đ)"
          required
          error={exceedsReduction ? `Không được vượt quá nợ gốc còn lại (${formatVnd(maxReduction)})` : undefined}
        >
          <MoneyInput value={amountVnd} onChange={setAmountVnd} />
        </Field>
      )}
      <Field name="reason" label="Lý do / thoả thuận" required>
        <TextArea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field name="proof" label={kind === 'DueDateExtension' || kind === 'CreditNoteReduction' ? 'Bằng chứng thoả thuận với vựa' : 'Tài liệu đính kèm (tuỳ chọn)'} required={kind === 'DueDateExtension' || kind === 'CreditNoteReduction'}>
        <input type="file" accept="image/*,application/pdf" aria-label="Bằng chứng điều chỉnh công nợ" onChange={(e) => setProof(e.target.files?.[0] ?? null)} />
      </Field>
    </OpConfirm>
  )
}

function PayableDetailModal({ payableId, onClose, onReportPayment, onUploadDoc, onAdjust }: {
  payableId: number
  onClose: () => void
  onReportPayment: (p: SupplierPayableSummaryResponse) => void
  onUploadDoc: (p: SupplierPayableSummaryResponse) => void
  onAdjust: (p: SupplierPayableSummaryResponse, verifiedPayments: SupplierPaymentResponse[]) => void
}) {
  const detail = useGet<SupplierPayableDetailResponse>(`/api/supplier-payables/${payableId}`, undefined, { staleTime: 0 })
  return (
    <OpModal title="Chi tiết khoản công nợ vựa" wide onClose={onClose}>
      <QueryView query={detail}>
        {(d) => {
          const p = d.summary
          const verifiedPayments = d.payments.filter((x) => x.reviewStatus === 'Verified')
          return (
            <div className="op-stack">
              <PayableStatusBadges p={p} />
              {d.verificationDisclaimer && <OpNote tone="info">{d.verificationDisclaimer}</OpNote>}
              <OpFacts items={[
                { label: 'Tổng phải trả ban đầu', value: formatVnd(p.principalAmountVnd) },
                { label: 'Đã xác nhận trả', value: formatVnd(p.verifiedPaidVnd), tone: 'ok' },
                { label: 'Đang chờ duyệt', value: formatVnd(p.pendingPaidVnd), tone: p.pendingPaidVnd > 0 ? 'info' : undefined },
                { label: 'Còn lại', value: formatVnd(p.remainingVnd), tone: p.remainingVnd > 0 ? 'warn' : 'ok' },
              ]} />
              <OpKv items={[
                { label: 'Mã công nợ', value: <span className="op-mono">{shortCode(p.payableNo)}</span> },
                { label: 'Nhà cung cấp', value: p.supplierName },
                { label: 'Đơn / Phiếu nhận', value: <span className="op-mono">{shortCode(p.poNo)} · {shortCode(p.receiptNo)}</span> },
                { label: 'Vùng xuất xứ cua', value: p.originNeedsReview ? 'Chưa khai riêng (cần rà soát)' : p.originRegion },
                { label: 'Sản lượng đạt & đơn giá', value: `${p.acceptedCount} con · ${num(p.acceptedWeightExactG)} g × ${formatVnd(p.unitPrice)}/kg` },
                {
                  label: 'Hạn trả gốc / hiệu lực',
                  value: p.effectiveDueDate
                    ? `${p.originalDueDate ? formatDate(p.originalDueDate) : '—'} / ${formatDate(p.effectiveDueDate)}`
                    : 'Tạm tính (chờ hoàn tất nghiệm thu cả lô)',
                },
                ...(p.qcMinutesRef ? [{ label: 'Biên bản QC điện tử', value: <span className="op-mono">{p.qcMinutesRef}</span> }] : []),
                ...(d.priceVarianceReason ? [{ label: 'Lý do chênh lệch giá kế hoạch', value: d.priceVarianceReason }] : []),
                ...(p.handoverRef ? [{ label: 'Mã biên nhận bàn giao', value: p.handoverRef }] : []),
              ]} />

              <div className="op-actions">
                {p.reportableRemainingVnd > 0 && (
                  <OpBtn sm onClick={() => onReportPayment(p)}><ReceiptText size={14} /> Ghi nhận đã trả vựa</OpBtn>
                )}
                <OpBtn sm variant="ghost" onClick={() => onUploadDoc(p)}><Upload size={14} /> Tải chứng từ</OpBtn>
                <OpBtn sm variant="ghost" onClick={() => onAdjust(p, verifiedPayments)}><AlertTriangle size={14} /> Gia hạn / Điều chỉnh</OpBtn>
              </div>

              <OpPanel title="Các đợt báo trả vựa" subtitle={`${d.payments.length} lượt`}>
                {d.payments.length === 0 ? <OpNote>Chưa có lần thanh toán nào được ghi nhận.</OpNote> : (
                  <OpTable
                    rows={d.payments}
                    rowKey={(pm) => pm.paymentId}
                    columns={[
                      { key: 'no', header: 'Mã & hình thức', cell: (pm) => <><b className="op-mono">{shortCode(pm.paymentNo)}</b><br /><small className="rd-muted">{proofKindLabel(pm.proofKind)}{pm.isOperatorAdvance ? ' · Chủ trại ứng trước' : ''}</small></> },
                      { key: 'amt', header: 'Số tiền', num: true, cell: (pm) => formatVnd(pm.amountVnd) },
                      { key: 'ref', header: 'Tham chiếu', cell: (pm) => <>{pm.paymentReference || '—'}<br /><small className="rd-muted">{formatDateTime(pm.paidAt)}</small></> },
                      { key: 'st', header: 'Duyệt', cell: (pm) => <><OpBadge tone={pm.reviewStatus === 'Verified' ? 'ok' : pm.reviewStatus === 'Rejected' ? 'danger' : 'info'}>{paymentReviewStatusLabel(pm.reviewStatus)}</OpBadge>{pm.reviewNote && <><br /><small className="rd-muted">{pm.reviewNote}</small></>}</> },
                      { key: 'doc', header: 'Chứng từ', cell: (pm) => <DocAttachmentLink fileUrl={pm.documentUrl} labelText="Xem tệp" filename={`${pm.paymentNo}.jpg`} /> },
                    ]}
                  />
                )}
              </OpPanel>

              {d.adjustments.length > 0 && (
                <OpMore label="Lịch sử điều chỉnh / gia hạn" count={d.adjustments.length}>
                  <OpTable
                    rows={d.adjustments}
                    rowKey={(a) => a.adjustmentId}
                    columns={[
                      { key: 'kind', header: 'Loại', cell: (a) => <>Đề nghị <b className="op-mono">{shortCode(a.adjustmentNo)}</b><br /><small>{adjustmentKindLabel(a.adjustmentKind)}</small></> },
                      { key: 'val', header: 'Nội dung', cell: (a) => a.afterDueDate ? `Gia hạn -> ${formatDate(a.afterDueDate)}` : a.amountVnd ? formatVnd(a.amountVnd) : a.reason },
                      { key: 'st', header: 'Trạng thái', cell: (a) => <OpBadge tone={a.reviewStatus === 'Approved' ? 'ok' : a.reviewStatus === 'Rejected' ? 'danger' : 'info'}>{paymentReviewStatusLabel(a.reviewStatus)}</OpBadge> },
                    ]}
                  />
                </OpMore>
              )}

              <OpMore label="Chứng từ đính kèm" count={d.documents.length}>
                {d.documents.length === 0 ? <OpNote>Chưa có chứng từ bàn giao / xác nhận nào.</OpNote> : (
                  <div className="op-stack" style={{ gap: 8 }}>
                    {d.documents.map((doc) => (
                      <div key={doc.documentId} className="op-between" style={{ gap: 10 }}>
                        <div>
                          <b>{docKindLabel(doc.docKind)}</b> · <small className="rd-muted">{formatDateTime(doc.uploadedAt)}</small>
                          {doc.note && <><br /><small className="rd-muted">{doc.note}</small></>}
                        </div>
                        {doc.contentType.startsWith('image/')
                          ? <AuthImage path={doc.fileUrl} alt={docKindLabel(doc.docKind)} square />
                          : <DocAttachmentLink fileUrl={doc.fileUrl} labelText="Tải tệp" filename={`doc-${doc.documentId}.pdf`} />}
                      </div>
                    ))}
                  </div>
                )}
              </OpMore>

              {d.qcMinutesSnapshot && (
                <OpMore label="Dữ liệu biên bản QC điện tử" count={1}>
                  <pre className="op-mono" style={{ fontSize: 12, whiteSpace: 'pre-wrap', wordBreak: 'break-word', margin: 0 }}>
                    {(() => {
                      try { return JSON.stringify(JSON.parse(d.qcMinutesSnapshot), null, 2) } catch { return d.qcMinutesSnapshot }
                    })()}
                  </pre>
                </OpMore>
              )}

              {d.units.length > 0 && (
                <OpMore label="Danh sách cua nghiệm thu tính công nợ" count={d.units.length}>
                  <OpTable
                    rows={d.units}
                    rowKey={(u) => u.inspectionNo}
                    columns={[
                      { key: 'no', header: 'Lượt kiểm', cell: (u) => <span className="op-mono">{shortCode(u.inspectionNo)}</span> },
                      { key: 'crab', header: 'Mã cua', cell: (u) => u.crabCode ?? '—' },
                      { key: 'w', header: 'Khối lượng', num: true, cell: (u) => `${num(u.weightG)} g` },
                      { key: 'res', header: 'Kết quả', cell: (u) => u.conclusion },
                    ]}
                  />
                </OpMore>
              )}
            </div>
          )
        }}
      </QueryView>
    </OpModal>
  )
}

function GroupReportPaymentModal({ data, onClose }: { data: BatchSupplierPayablesResponse; onClose: () => void }) {
  const maxReportable = Math.max(0, data.totalReportableRemainingVnd ?? data.totalRemainingVnd)
  const supplierName = data.suppliers[0]?.supplierName ?? 'Nhà cung cấp'
  const [amountVnd, setAmountVnd] = useState<number | null>(maxReportable > 0 ? maxReportable : null)
  const [paidAtLocal, setPaidAtLocal] = useState(vnNowLocal)
  const [paymentMethod, setPaymentMethod] = useState<'BankTransfer' | 'Cash' | 'Other'>('BankTransfer')
  const [customProofKind, setCustomProofKind] = useState<'OperatorBankSlip' | 'OperatorCashReceipt' | 'SupplierSignedConfirmation' | null>(null)
  const [paymentReference, setPaymentReference] = useState('')
  const [isOperatorAdvance, setIsOperatorAdvance] = useState(false)
  const [note, setNote] = useState('')
  const [proofFile, setProofFile] = useState<File | null>(null)
  const idemRef = useRef<string>(newIdemKey())

  const resetIdempotency = () => { idemRef.current = newIdemKey() }
  const defaultProofKind: 'OperatorBankSlip' | 'OperatorCashReceipt' | 'SupplierSignedConfirmation' =
    paymentMethod === 'Cash' ? 'OperatorCashReceipt' : 'OperatorBankSlip'
  const proofKind = customProofKind ?? defaultProofKind

  const submit = useAction(async () => {
    if (!proofFile) throw new Error('Vui lòng đính kèm chứng từ thanh toán (ảnh hoặc PDF).')
    const paidAtDate = new Date(`${paidAtLocal}:00+07:00`)
    if (Number.isNaN(paidAtDate.getTime())) throw new Error('Thời điểm thanh toán không hợp lệ.')
    if (paidAtDate.getTime() > Date.now() + 60_000) throw new Error('Không được nhập thời điểm thanh toán trong tương lai.')
    const form = new FormData()
    form.append('amountVnd', String(amountVnd ?? 0))
    form.append('paidAt', paidAtDate.toISOString())
    form.append('paymentMethod', paymentMethod)
    if (paymentReference.trim()) form.append('paymentReference', paymentReference.trim())
    form.append('proofKind', proofKind)
    form.append('isOperatorAdvance', isOperatorAdvance ? 'true' : 'false')
    form.append('idempotencyKey', idemRef.current)
    if (note.trim()) form.append('note', note.trim())
    form.append('proof', proofFile)
    return (await http.post<SupplierPaymentReportResponse>(
      `/api/batches/${enc(data.batchCode)}/supplier-payment-reports`,
      form,
      { headers: { 'Idempotency-Key': idemRef.current } },
    )).data
  }, {
    success: 'Đã gửi xác nhận thanh toán tới Admin kiểm tra.',
    onSuccess: onClose,
  })

  const nonInteger = amountVnd !== null && !Number.isInteger(amountVnd)
  const overMax = amountVnd !== null && amountVnd > maxReportable
  const invalidAmt = !amountVnd || amountVnd <= 0 || nonInteger || overMax
  const futureDate = Boolean(paidAtLocal) && new Date(`${paidAtLocal}:00+07:00`).getTime() > Date.now() + 60_000
  const remainingAfter = amountVnd !== null && !overMax && amountVnd > 0 ? Math.max(0, maxReportable - amountVnd) : null

  return (
    <OpConfirm
      title="Ghi nhận đã trả vựa"
      sub={<><LotName code={data.batchCode} /> · {supplierName}</>}
      confirmLabel="Gửi xác nhận"
      pending={submit.isPending}
      error={submit.error}
      disabled={invalidAmt || !paidAtLocal || futureDate || !proofFile}
      onClose={onClose}
      onConfirm={() => submit.mutate()}
    >
      <OpNote tone="info">
        Đây là thao tác khai báo khoản <b>đã thanh toán bên ngoài hệ thống</b> cho vựa, không phải lệnh chuyển tiền. Hệ thống tự động phân bổ vào các phiếu nhận hợp lệ.
      </OpNote>
      <OpFacts items={[
        { label: 'Còn phải trả', value: formatVnd(data.totalRemainingVnd) },
        ...(data.totalPendingPaidVnd > 0 ? [{ label: 'Đang chờ Admin duyệt', value: formatVnd(data.totalPendingPaidVnd), tone: 'info' as const }] : []),
        { label: 'Tối đa được báo', value: formatVnd(maxReportable), tone: 'ok' },
        ...(remainingAfter !== null ? [{ label: 'Còn lại sau lần báo này', value: formatVnd(remainingAfter) }] : []),
      ]} />
      <Field name="proof" label="Chứng từ thanh toán (ảnh hoặc PDF)" required>
        <input
          type="file"
          accept="image/*,application/pdf"
          aria-label="Tệp chứng từ thanh toán"
          onChange={(e) => { setProofFile(e.target.files?.[0] ?? null); resetIdempotency() }}
        />
      </Field>
      <div className="op-form__row">
        <Field name="amountVnd"
          label="Số tiền đã trả (đ)"
          required
          error={nonInteger ? 'Nhập số nguyên đồng' : overMax ? `Không vượt quá ${formatVnd(maxReportable)}` : undefined}
        >
          <MoneyInput
            value={amountVnd}
            onChange={(v) => { setAmountVnd(v); resetIdempotency() }}
          />
        </Field>
        <Field name="paidAt" label="Thời điểm thực trả" required error={futureDate ? 'Không nhận thời điểm tương lai' : undefined}>
          <Input
            type="datetime-local"
            max={vnNowLocal()}
            value={paidAtLocal}
            onChange={(e) => { setPaidAtLocal(e.target.value); resetIdempotency() }}
          />
        </Field>
      </div>
      <Field name="paymentMethod" label="Hình thức thanh toán" required>
        <Select
          value={paymentMethod}
          onChange={(e) => { setPaymentMethod(e.target.value as 'BankTransfer' | 'Cash' | 'Other'); resetIdempotency() }}
        >
          <option value="BankTransfer">Chuyển khoản ngân hàng</option>
          <option value="Cash">Tiền mặt</option>
          <option value="Other">Hình thức khác</option>
        </Select>
      </Field>
      <OpMore label="Thông tin bổ sung (không bắt buộc)">
        <div className="op-stack" style={{ gap: 10 }}>
          <Field name="proofKind" label="Loại chứng từ">
            <Select
              value={proofKind}
              onChange={(e) => { setCustomProofKind(e.target.value as typeof proofKind); resetIdempotency() }}
            >
              <option value="OperatorBankSlip">Uỷ nhiệm chi / biên lai chuyển khoản</option>
              <option value="OperatorCashReceipt">Phiếu chi tiền mặt</option>
              <option value="SupplierSignedConfirmation">Biên nhận có xác nhận của vựa</option>
            </Select>
          </Field>
          <Field name="paymentReference" label="Mã giao dịch / số chứng từ">
            <Input
              value={paymentReference}
              maxLength={120}
              placeholder="VD: FT2612-8891"
              onChange={(e) => { setPaymentReference(e.target.value); resetIdempotency() }}
            />
          </Field>
          <label className="op-inline" style={{ cursor: 'pointer', gap: 8 }}>
            <input
              type="checkbox"
              checked={isOperatorAdvance}
              onChange={(e) => { setIsOperatorAdvance(e.target.checked); resetIdempotency() }}
            />
            <span>Chủ trại tự ứng tiền trả trước cho vựa</span>
          </label>
          <Field name="note" label="Ghi chú">
            <TextArea rows={2} maxLength={300} value={note} onChange={(e) => { setNote(e.target.value); resetIdempotency() }} />
          </Field>
        </div>
      </OpMore>
    </OpConfirm>
  )
}

function GroupRequestModal({ data, kind, onClose }: {
  data: BatchSupplierPayablesResponse
  kind: 'GroupDueDateExtension' | 'ReportIssue'
  onClose: () => void
}) {
  const isExt = kind === 'GroupDueDateExtension'
  const currentDue = data.commonEffectiveDueDate ?? null
  const [afterDueDate, setAfterDueDate] = useState('')
  const [reason, setReason] = useState('')
  const [proof, setProof] = useState<File | null>(null)

  const submit = useAction(async () => {
    const form = new FormData()
    form.append('requestKind', kind)
    form.append('reason', reason.trim())
    if (isExt && afterDueDate) form.append('afterDueDate', afterDueDate)
    if (proof) form.append('proof', proof)
    return (await http.post<PayableAdjustmentResponse>(
      `/api/batches/${enc(data.batchCode)}/supplier-payable-requests`,
      form,
    )).data
  }, {
    success: isExt ? 'Đã gửi đề nghị gia hạn chung tới Admin duyệt.' : 'Đã gửi báo cáo vấn đề công nợ tới Admin.',
    onSuccess: onClose,
  })

  const badDate = isExt && (!afterDueDate || (currentDue != null && afterDueDate <= currentDue))
  const invalid = reason.trim().length < 5 || badDate || (isExt && !proof)

  return (
    <OpConfirm
      title={isExt ? 'Xin gia hạn hạn trả chung' : 'Báo cáo vấn đề công nợ'}
      sub={isExt
        ? `Hạn hiện hành ${currentDue ? formatDate(currentDue) : '—'}`
        : (data.suppliers[0]?.supplierName ?? '')}
      confirmLabel={isExt ? 'Gửi đề nghị gia hạn' : 'Gửi báo cáo'}
      pending={submit.isPending}
      error={submit.error}
      disabled={invalid}
      onClose={onClose}
      onConfirm={() => submit.mutate()}
    >
      {isExt && (
        <>
          <OpNote tone="info">Gia hạn áp dụng một lần cho cả nhóm phiếu sau khi Admin duyệt. Hạn gốc không thay đổi.</OpNote>
          <Field name="afterDueDate"
            label="Ngày đến hạn mới"
            required
            error={afterDueDate && currentDue != null && afterDueDate <= currentDue ? `Phải sau hạn hiện hành (${formatDate(currentDue)})` : undefined}
          >
            <Input type="date" min={todayIso()} value={afterDueDate} onChange={(e) => setAfterDueDate(e.target.value)} />
          </Field>
        </>
      )}
      <Field name="reason" label={isExt ? 'Lý do xin gia hạn' : 'Mô tả vấn đề'} required hint="Ít nhất 5 ký tự">
        <TextArea rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field name="proof" label={isExt ? 'Bằng chứng vựa đồng ý gia hạn (ảnh hoặc PDF)' : 'Ảnh/tài liệu đính kèm (tuỳ chọn)'} required={isExt}>
        <input type="file" accept="image/*,application/pdf" aria-label={isExt ? 'Bằng chứng gia hạn' : 'Tài liệu vấn đề'} onChange={(e) => setProof(e.target.files?.[0] ?? null)} />
      </Field>
    </OpConfirm>
  )
}

function UnifiedPayableCard({
  data,
  onReportGroup,
  onRequestExt,
  onReportIssue,
  onViewDetail,
  onUploadDoc,
}: {
  data: BatchSupplierPayablesResponse
  onReportGroup: () => void
  onRequestExt: () => void
  onReportIssue: () => void
  onViewDetail: (payableId: number) => void
  onUploadDoc: (p: SupplierPayableSummaryResponse) => void
}) {
  const [showDetails, setShowDetails] = useState(false)
  const allPayables = data.suppliers.flatMap((s) => s.payables)
  const supplierName = data.suppliers[0]?.supplierName ?? 'Nhà cung cấp'
  const totalCrabs = allPayables.reduce((s, p) => s + p.acceptedCount, 0)
  const totalKg = allPayables.reduce((s, p) => s + p.acceptedWeightExactG, 0) / 1000
  const reports = data.paymentReports ?? []
  const rejectedReport = reports.find((r) => r.reviewStatus === 'Rejected')
  const pendingReport = reports.find((r) => r.reviewStatus === 'PendingReview')
  const reportable = Math.max(0, data.totalReportableRemainingVnd ?? 0)
  const overpaid = data.totalOverpaidVnd ?? 0
  const reportedFullPending = data.totalRemainingVnd > 0 && data.totalPendingPaidVnd >= data.totalRemainingVnd
  const hasDispute = allPayables.some((p) => p.reconciliationFlag === 'Disputed')
  const isSettledByCredit = allPayables.length > 0 && data.totalRemainingVnd <= 0 && (data.approvedReductionVnd ?? 0) >= data.totalPrincipalVnd
  const isProvisional = data.dueDateStatus === 'Provisional'
  const isFinalized = data.dueDateStatus === 'Locked' || data.dueDateStatus === 'ShortCloseLocked'
  const canReport = Boolean(data.canReportPayment) && reportable > 0 && !reportedFullPending

  let primaryStatus: { text: string; tone: 'ok' | 'warn' | 'info' | 'danger' | 'mute' }
  if (allPayables.length === 0) {
    primaryStatus = { text: 'Chưa phát sinh công nợ.', tone: 'mute' }
  } else if (overpaid > 0) {
    primaryStatus = { text: `Cần đối soát trả dư ${formatVnd(overpaid)}.`, tone: 'danger' }
  } else if (hasDispute) {
    primaryStatus = reportedFullPending
      ? { text: `Đang tranh chấp · Đã báo trả đủ ${formatVnd(data.totalPendingPaidVnd)}, chờ Admin kiểm tra`, tone: 'danger' }
      : { text: 'Đang có tranh chấp công nợ cần Admin xử lý.', tone: 'danger' }
  } else if (reportedFullPending) {
    primaryStatus = {
      text: data.overdueCount > 0
        ? `Quá hạn trả · Đã báo trả đủ ${formatVnd(data.totalPendingPaidVnd)}, chờ Admin kiểm tra`
        : `Đã báo trả đủ ${formatVnd(data.totalPendingPaidVnd)}, chờ Admin kiểm tra`,
      tone: data.overdueCount > 0 ? 'danger' : 'info',
    }
  } else if (data.totalRemainingVnd <= 0) {
    primaryStatus = isSettledByCredit
      ? { text: 'Đã giảm trừ đủ công nợ.', tone: 'ok' }
      : { text: 'Đã thanh toán xong.', tone: 'ok' }
  } else if ((data.platformPayVnd ?? 0) > 0) {
    primaryStatus = {
      text: `CrabShare trả ${formatVnd(data.platformPayVnd ?? 0)}${reportable > 0 ? ` · Bạn trả phần vượt ${formatVnd(reportable)}` : ', bạn không phải trả khoản này'}.`,
      tone: 'info',
    }
  } else if (data.overdueCount > 0) {
    primaryStatus = { text: `Quá hạn trả · Còn phải trả ${formatVnd(data.totalRemainingVnd)}.`, tone: 'danger' }
  } else if (isProvisional) {
    primaryStatus = { text: 'Tạm tính — chưa bắt đầu kỳ hạn chung (chờ hoàn tất nghiệm thu cả lô).', tone: 'warn' }
  } else if (data.totalVerifiedPaidVnd > 0 && data.totalPendingPaidVnd > 0) {
    primaryStatus = {
      text: `Đã xác nhận ${formatVnd(data.totalVerifiedPaidVnd)} · Chờ duyệt ${formatVnd(data.totalPendingPaidVnd)} · Còn được báo ${formatVnd(reportable)}`,
      tone: 'info',
    }
  } else if (data.totalPendingPaidVnd > 0) {
    primaryStatus = {
      text: `Đang chờ Admin duyệt ${formatVnd(data.totalPendingPaidVnd)} · Còn được báo ${formatVnd(reportable)}`,
      tone: 'info',
    }
  } else if (data.totalVerifiedPaidVnd > 0) {
    primaryStatus = { text: `Đã trả một phần · Còn phải trả ${formatVnd(data.totalRemainingVnd)}.`, tone: 'info' }
  } else {
    primaryStatus = { text: `Còn phải trả ${formatVnd(data.totalRemainingVnd)}.`, tone: 'warn' }
  }

  const netPayable = data.netPayableVnd ?? data.totalPrincipalVnd
  const isCompactPaid = allPayables.length > 0 && data.totalRemainingVnd <= 0 && overpaid <= 0 && !hasDispute

  return (
    <div id="supplier-payables-section">
      <OpPanel
        title="Công nợ nhà cung cấp"
        subtitle={allPayables.length > 0 ? `${supplierName} · ${totalCrabs} con · ${num(Number(totalKg.toFixed(2)))} kg` : undefined}
        action={allPayables.length > 0 ? (
          <OpBtn type="button" sm variant="ghost" onClick={() => setShowDetails((v) => !v)}>
            {showDetails ? 'Ẩn chi tiết' : 'Chi tiết'}
          </OpBtn>
        ) : undefined}
      >
        {allPayables.length === 0 ? (
          <OpEmpty title="Chưa phát sinh công nợ" icon={<CheckCircle2 size={28} />}>
            Công nợ sẽ tự động lập từ biên bản QC điện tử khi hoàn tất phiếu nhận hàng có cua đạt đầu vào.
          </OpEmpty>
        ) : (
          <div className="op-stack">
            <OpFacts items={[
              { label: 'Tiền mua cua', value: formatVnd(netPayable) },
              { label: 'Đã xác nhận trả', value: formatVnd(data.totalVerifiedPaidVnd), tone: data.totalVerifiedPaidVnd > 0 ? 'ok' : undefined },
              ...(data.totalPendingPaidVnd > 0 ? [{ label: 'Đang chờ duyệt', value: formatVnd(data.totalPendingPaidVnd), tone: 'info' as const }] : []),
              ...(data.paysSupplierDirectly && reportable === 0 ? [] : [{ label: 'Còn được báo trả', value: formatVnd(reportable), tone: reportable > 0 ? 'warn' as const : 'ok' as const }]),
            ]} />

            {!isCompactPaid && (data.seedBudgetVnd ?? 0) > 0 && (
              <OpFacts items={[
                { label: 'Ngân sách cua đầu vào', value: formatVnd(data.seedBudgetVnd ?? 0) },
                ...((data.operatorOverageVnd ?? 0) > 0
                  ? [{ label: 'Hộ nuôi tự bù vượt ngân sách', value: formatVnd(data.operatorOverageVnd ?? 0), tone: 'warn' as const }]
                  : isFinalized && (data.underBudgetVnd ?? 0) > 0
                    ? [{ label: 'Dưới ngân sách cua đầu vào', value: formatVnd(data.underBudgetVnd ?? 0), tone: 'ok' as const }]
                    : []),
              ]} />
            )}

            {(data.operatorOverageVnd ?? 0) > 0 && (
              <OpNote tone="warn">
                Tiền mua thực tế vượt ngân sách cua đầu vào <b>{formatVnd(data.operatorOverageVnd ?? 0)}</b>. Phần chênh lệch này do hộ nuôi tự thanh toán với vựa và không khấu trừ vào vốn vận hành hay quyền lợi nhà đầu tư.
              </OpNote>
            )}

            <OpNote tone={primaryStatus.tone === 'mute' ? 'info' : primaryStatus.tone}>
              <b>{primaryStatus.text}</b>
              {!data.paysSupplierDirectly && <br />}
              <small hidden={data.paysSupplierDirectly}>
                {data.commonEffectiveDueDate
                  ? `Hạn trả ${formatDate(data.commonEffectiveDueDate)}`
                  : 'Chưa chốt hạn trả chung'}
                {data.commonOriginalDueDate && data.commonEffectiveDueDate && data.commonOriginalDueDate !== data.commonEffectiveDueDate
                  ? ` (hạn gốc ${formatDate(data.commonOriginalDueDate)})`
                  : ''}
              </small>
            </OpNote>

            {rejectedReport && data.totalRemainingVnd > 0 && (
              <OpNote tone="warn">
                Chứng từ <b className="op-mono">{shortCode(rejectedReport.paymentNo)}</b> bị từ chối: {rejectedReport.reviewNote || 'Không rõ lý do'}. Vui lòng gửi lại chứng từ rõ hơn (không cần chuyển tiền lại).
              </OpNote>
            )}

            {data.blockedReason && !reportedFullPending && !data.platformPayVnd && (
              <OpNote tone="warn">{data.blockedReason}</OpNote>
            )}

            <div className="op-actions" style={{ flexWrap: 'wrap' }}>
              {canReport && (
                <OpBtn type="button" sm onClick={onReportGroup}>
                  <ReceiptText size={14} /> {rejectedReport ? 'Gửi lại chứng từ' : 'Ghi nhận đã trả vựa'}
                </OpBtn>
              )}
              {pendingReport?.documentUrl && (
                <DocAttachmentLink fileUrl={pendingReport.documentUrl} labelText="Xem chứng từ" filename={`${pendingReport.paymentNo}.jpg`} />
              )}
              {data.canRequestExtension && (
                <OpBtn type="button" sm variant="ghost" onClick={onRequestExt}>Xin gia hạn</OpBtn>
              )}
              <OpBtn type="button" sm variant="ghost" onClick={onReportIssue}>
                <AlertTriangle size={14} /> Báo cáo vấn đề
              </OpBtn>
            </div>

            {showDetails && (
              <div className="op-stack" style={{ marginTop: 6 }}>
                <OpPanel title="Các phiếu nhận cấu thành công nợ" subtitle={`${allPayables.length} phiếu`}>
                  <OpTable
                    rows={allPayables}
                    rowKey={(p) => p.payableId}
                    columns={[
                      {
                        key: 'no',
                        header: 'PO / GR / Mã nợ',
                        cell: (p) => (
                          <>
                            Phiếu <b className="op-mono">{shortCode(p.receiptNo)}</b> · Công nợ <span className="op-mono">{shortCode(p.payableNo)}</span>
                            <br />
                            <small className="rd-muted">
                              Đơn mua {shortCode(p.poNo)} · {p.acceptedCount} con · {num(p.acceptedWeightExactG)} g × {formatVnd(p.unitPrice)}/kg
                              {p.qcMinutesRef ? ` · BB ${p.qcMinutesRef}` : ''}
                            </small>
                          </>
                        ),
                      },
                      {
                        key: 'amt',
                        header: 'Gốc / Dư nợ',
                        num: true,
                        cell: (p) => (
                          <>
                            <b>{formatVnd(p.remainingVnd)}</b>
                            <br />
                            <small className="rd-muted">
                              Gốc {formatVnd(p.principalAmountVnd)}
                              {p.pendingPaidVnd > 0 ? ` · Chờ ${formatVnd(p.pendingPaidVnd)}` : ''}
                            </small>
                          </>
                        ),
                      },
                      {
                        key: 'act',
                        header: '',
                        cell: (p) => (
                          <div className="op-actions">
                            <OpBtn type="button" sm variant="ghost" onClick={() => onViewDetail(p.payableId)}>Xem QC</OpBtn>
                            <OpBtn type="button" sm variant="ghost" onClick={() => onUploadDoc(p)}>Bổ sung tệp</OpBtn>
                          </div>
                        ),
                      },
                    ]}
                  />
                </OpPanel>

                {reports.length > 0 && (
                  <OpPanel title="Lịch sử báo trả tổng" subtitle={`${reports.length} lần`}>
                    <OpTable
                      rows={reports}
                      rowKey={(r) => r.reportId}
                      columns={[
                        {
                          key: 'no',
                          header: 'Mã & hình thức',
                          cell: (r) => (
                            <>
                              Chứng từ <b className="op-mono">{shortCode(r.paymentNo)}</b>
                              <br />
                              <small className="rd-muted">{proofKindLabel(r.proofKind)} · {formatDateTime(r.paidAt)}</small>
                            </>
                          ),
                        },
                        {
                          key: 'amt',
                          header: 'Số tiền & phân bổ',
                          num: true,
                          cell: (r) => (
                            <>
                              <b>{formatVnd(r.amountVnd)}</b>
                              <br />
                              <small className="rd-muted">{r.allocations.map((a) => `${shortCode(a.receiptNo)}: ${formatVnd(a.amountVnd)}`).join(' · ')}</small>
                            </>
                          ),
                        },
                        {
                          key: 'st',
                          header: 'Trạng thái',
                          cell: (r) => (
                            <>
                              <OpBadge tone={r.reviewStatus === 'Verified' ? 'ok' : r.reviewStatus === 'Rejected' ? 'danger' : 'info'}>
                                {paymentReviewStatusLabel(r.reviewStatus)}
                              </OpBadge>
                              {r.reviewNote && <><br /><small className="rd-muted">{r.reviewNote}</small></>}
                            </>
                          ),
                        },
                        {
                          key: 'doc',
                          header: 'Chứng từ',
                          cell: (r) => <DocAttachmentLink fileUrl={r.documentUrl} labelText="Xem tệp" filename={`${r.paymentNo}.jpg`} />,
                        },
                      ]}
                    />
                  </OpPanel>
                )}
              </div>
            )}
          </div>
        )}
      </OpPanel>
    </div>
  )
}

export default function SupplierPayablesSection({ code, settlementBasis, sourcingPolicy }: {
  code: string
  settlementBasis: string
  sourcingPolicy?: string
}) {
  const [filter, setFilter] = useState<PayableFilter>('all')
  const [viewingId, setViewingId] = useState<number | null>(null)
  const [paying, setPaying] = useState<SupplierPayableSummaryResponse | null>(null)
  const [payingGroup, setPayingGroup] = useState<BatchSupplierPayablesResponse | null>(null)
  const [groupReq, setGroupReq] = useState<{ data: BatchSupplierPayablesResponse; kind: 'GroupDueDateExtension' | 'ReportIssue' } | null>(null)
  const [uploadingDoc, setUploadingDoc] = useState<SupplierPayableSummaryResponse | null>(null)
  const [adjusting, setAdjusting] = useState<{ payable: SupplierPayableSummaryResponse; verifiedPayments: SupplierPaymentResponse[] } | null>(null)

  const queryParams = useMemo(() => ({
    ...(filter === 'overdue' ? { overdueOnly: true } : {}),
    ...(filter === 'dueSoon' ? { dueSoonOnly: true } : {}),
    ...(filter === 'missingDocs' ? { missingDocsOnly: true } : {}),
    ...(filter === 'needsReconciliation' ? { status: 'NeedsReconciliation' } : {}),
  }), [filter])

  const payables = useGet<BatchSupplierPayablesResponse>(
    `/api/batches/${enc(code)}/supplier-payables`,
    queryParams,
    { retry: false },
  )

  const hasAnyOrCreditA1 = sourcingPolicy === 'CreditA1' || (payables.data?.suppliers.length ?? 0) > 0
  if (!hasAnyOrCreditA1 && !payables.isLoading) return null

  if ((payables.data?.payablePolicyVersion ?? 1) >= 2 && payables.data) {
    return (
      <>
        <UnifiedPayableCard
          data={payables.data}
          onReportGroup={() => setPayingGroup(payables.data!)}
          onRequestExt={() => setGroupReq({ data: payables.data!, kind: 'GroupDueDateExtension' })}
          onReportIssue={() => setGroupReq({ data: payables.data!, kind: 'ReportIssue' })}
          onViewDetail={(id) => setViewingId(id)}
          onUploadDoc={(p) => setUploadingDoc(p)}
        />
        {viewingId !== null && (
          <PayableDetailModal
            payableId={viewingId}
            onClose={() => setViewingId(null)}
            onReportPayment={(p) => {
              setViewingId(null)
              setPayingGroup(payables.data!)
              void p
            }}
            onUploadDoc={(p) => { setViewingId(null); setUploadingDoc(p) }}
            onAdjust={() => {
              setViewingId(null)
              setGroupReq({ data: payables.data!, kind: 'ReportIssue' })
            }}
          />
        )}
        {payingGroup && <GroupReportPaymentModal data={payingGroup} onClose={() => setPayingGroup(null)} />}
        {groupReq && <GroupRequestModal data={groupReq.data} kind={groupReq.kind} onClose={() => setGroupReq(null)} />}
        {uploadingDoc && <UploadDocModal payable={uploadingDoc} onClose={() => setUploadingDoc(null)} />}
      </>
    )
  }

  return (
    <div id="supplier-payables-section">
      <OpPanel
        title="Công nợ nhà cung cấp"
        subtitle="Công nợ hình thành khi hoàn tất phiếu nhận đạt đầu vào. Tiền giải ngân các mốc của Lô luôn chuyển về tài khoản hộ nuôi và không tự động trả thay khoản công nợ này."
      >
        <div className="op-toolbar" style={{ flexWrap: 'wrap', gap: 6 }}>
          <OpBtn type="button" sm variant={filter === 'all' ? 'selected' : 'outline'} onClick={() => setFilter('all')}>Tất cả</OpBtn>
          <OpBtn type="button" sm variant={filter === 'overdue' ? 'selected' : 'outline'} onClick={() => setFilter('overdue')}>
            Quá hạn {payables.data?.overdueCount ? `(${payables.data.overdueCount})` : ''}
          </OpBtn>
          <OpBtn type="button" sm variant={filter === 'dueSoon' ? 'selected' : 'outline'} onClick={() => setFilter('dueSoon')}>
            Sắp đến hạn {payables.data?.dueSoonCount ? `(${payables.data.dueSoonCount})` : ''}
          </OpBtn>
          <OpBtn type="button" sm variant={filter === 'missingDocs' ? 'selected' : 'outline'} onClick={() => setFilter('missingDocs')}>
            Thiếu chứng từ {payables.data?.missingHandoverDocCount ? `(${payables.data.missingHandoverDocCount})` : ''}
          </OpBtn>
          <OpBtn type="button" sm variant={filter === 'needsReconciliation' ? 'selected' : 'outline'} onClick={() => setFilter('needsReconciliation')}>
            Cần đối soát
          </OpBtn>
        </div>

        <QueryView query={payables}>
          {(data) => {
            if (data.suppliers.length === 0) {
              return (
                <OpEmpty title={filter === 'all' ? 'Chưa phát sinh công nợ nhà cung cấp' : 'Không có khoản công nợ nào khớp bộ lọc'} icon={<CheckCircle2 size={28} />}>
                  {filter === 'all' ? 'Công nợ sẽ tự động lập ngay khi hoàn tất phiếu nhận hàng có cua đạt đầu vào.' : 'Thử chọn bộ lọc Tất cả để xem toàn bộ công nợ.'}
                </OpEmpty>
              )
            }
            return (
              <div className="op-stack">
                {data.sourcingTermsVersion === 2 && (
                  <>
                    <OpFacts items={[
                      { label: 'Ngân sách cua đầu vào', value: formatVnd(data.seedBudgetVnd ?? 0) },
                      {
                        label: `Công nợ ròng phải trả vựa${data.isProvisional ? ' (tạm tính)' : ''}`,
                        value: formatVnd(data.netPayableVnd ?? 0),
                      },
                      ...((data.operatorOverageVnd ?? 0) > 0
                        ? [{ label: 'Hộ nuôi tự bù vượt ngân sách', value: formatVnd(data.operatorOverageVnd ?? 0), tone: 'warn' as const }]
                        : (data.underBudgetVnd ?? 0) > 0
                          ? [{ label: 'Dưới ngân sách cua đầu vào', value: formatVnd(data.underBudgetVnd ?? 0), tone: 'ok' as const }]
                          : []),
                    ]} />
                    {(data.operatorOverageVnd ?? 0) > 0 && (
                      <OpNote tone="warn">
                        Công nợ ròng thực tế vượt ngân sách cua đầu vào <b>{formatVnd(data.operatorOverageVnd ?? 0)}</b>. Phần chênh lệch này do hộ nuôi tự thanh toán với vựa và không khấu trừ vào vốn vận hành hay quyền lợi nhà đầu tư.
                      </OpNote>
                    )}
                  </>
                )}
                {settlementBasis === 'ActualCost' && data.missingHandoverDocCount > 0 && (
                  <OpNote tone="warn">
                    Lô quyết toán theo chi phí thực tế: cần tải Biên nhận bàn giao cho {data.missingHandoverDocCount} phiếu nhận trước khi tính quyết toán.
                  </OpNote>
                )}
                <OpFacts items={[
                  { label: 'Tổng công nợ phát sinh', value: formatVnd(data.totalPrincipalVnd) },
                  { label: 'Đã xác nhận trả', value: formatVnd(data.totalVerifiedPaidVnd), tone: 'ok' },
                  { label: 'Chờ Admin duyệt', value: formatVnd(data.totalPendingPaidVnd), tone: data.totalPendingPaidVnd > 0 ? 'info' : undefined },
                  { label: 'Còn phải trả', value: formatVnd(data.totalRemainingVnd), tone: data.totalRemainingVnd > 0 ? 'warn' : 'ok' },
                ]} />

                {data.suppliers.map((group) => (
                  <OpPanel
                    key={group.supplierPartyId}
                    title={group.supplierName}
                    subtitle={`${group.receiptCount} phiếu nhận · Tổng còn phải trả ${formatVnd(group.totalRemainingVnd)}`}
                  >
                    <OpTable
                      rows={group.payables}
                      rowKey={(p) => p.payableId}
                      columns={[
                        {
                          key: 'no',
                          header: 'Khoản nợ & phiếu nhận',
                          cell: (p) => (
                            <>
                              Công nợ <b className="op-mono">{shortCode(p.payableNo)}</b> · Phiếu <span className="op-mono">{shortCode(p.receiptNo)}</span>
                              <br />
                              <small className="rd-muted">
                                {p.acceptedCount} con · {num(p.acceptedWeightExactG)} g × {formatVnd(p.unitPrice)}/kg
                              </small>
                            </>
                          ),
                        },
                        {
                          key: 'due',
                          header: 'Hạn trả',
                          cell: (p) => (
                            <>
                              <b>{formatDate(p.effectiveDueDate)}</b>
                              <br />
                              <small className="rd-muted">Hẹn {p.creditDays} ngày</small>
                            </>
                          ),
                        },
                        {
                          key: 'amt',
                          header: 'Còn phải trả',
                          num: true,
                          cell: (p) => (
                            <>
                              <b>{formatVnd(p.remainingVnd)}</b>
                              <br />
                              <small className="rd-muted">
                                Gốc {formatVnd(p.principalAmountVnd)}
                                {p.netPayableVnd != null && p.netPayableVnd !== p.principalAmountVnd ? ` · Ròng ${formatVnd(p.netPayableVnd)}` : ''}
                              </small>
                            </>
                          ),
                        },
                        {
                          key: 'status',
                          header: 'Trạng thái',
                          cell: (p) => <PayableStatusBadges p={p} />,
                        },
                        {
                          key: 'act',
                          header: '',
                          cell: (p) => (
                            <div className="op-actions">
                              <OpBtn type="button" sm variant="ghost" onClick={() => setViewingId(p.payableId)}>Chi tiết</OpBtn>
                              <OpBtn type="button" sm variant="ghost" onClick={() => setUploadingDoc(p)}>Tải chứng từ</OpBtn>
                              {p.reportableRemainingVnd > 0 && (
                                <OpBtn type="button" sm onClick={() => setPaying(p)}>Ghi nhận đã trả vựa</OpBtn>
                              )}
                            </div>
                          ),
                        },
                      ]}
                    />
                  </OpPanel>
                ))}
              </div>
            )
          }}
        </QueryView>
      </OpPanel>

      {viewingId !== null && (
        <PayableDetailModal
          payableId={viewingId}
          onClose={() => setViewingId(null)}
          onReportPayment={(p) => { setViewingId(null); setPaying(p) }}
          onUploadDoc={(p) => { setViewingId(null); setUploadingDoc(p) }}
          onAdjust={(p, verified) => { setViewingId(null); setAdjusting({ payable: p, verifiedPayments: verified }) }}
        />
      )}
      {paying && <ReportPaymentModal payable={paying} onClose={() => setPaying(null)} />}
      {uploadingDoc && <UploadDocModal payable={uploadingDoc} onClose={() => setUploadingDoc(null)} />}
      {adjusting && (
        <AdjustmentModal
          payable={adjusting.payable}
          verifiedPayments={adjusting.verifiedPayments}
          onClose={() => setAdjusting(null)}
        />
      )}
    </div>
  )
}
