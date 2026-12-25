/* Khối đầu trang chi tiết Lô: bốn con số tóm tắt và quyết định cần làm.
   Lô chờ duyệt: POST /api/admin/batches/{code}/approve (ApproveBatchRequest) | request-revision | reject (RejectBatchRequest).
   Lô P đang gọi vốn đủ 100% vốn mục tiêu: POST /api/batches/{code}/open-early.
   Lô T, A do Quản trị soạn: POST /api/batches/{code}/submit, POST /api/batches/{code}/cancel (CancelBatchRequest). */
import { useState } from 'react'
import { Ban, Check, FileText, PencilLine, Send, X, Zap } from '../../shared/ui/icons'
import type {
  ApproveBatchRequest,
  BatchCloseOutcome,
  BatchResponse,
  BatchReviewIssue,
  CancelBatchRequest,
  MoneySummaryResponse,
  RejectBatchRequest,
  SupplierAccountResponse,
  VerifySupplierTermsRequest,
} from '../../shared/api/api.gen'
import { openFile } from '../../shared/api/hooks'
import { paysSupplierDirectly } from '../../shared/batch/supplierPayout'
import { BatchSectionPicker, reviewIssuesReady } from '../../shared/batch/batchReviewSections'
import { Field, Input, OpBtn, OpConfirm, OpFacts, OpNote, OpPanel, formatDate, formatVnd, useGet, useSend } from '../../shared/ui/console'
import { ReasonField, localToIso, toLocalInput, type AdminBatch } from './adminPartA'

type Dialog = 'approve' | 'reject' | 'revise' | 'submit' | 'cancel' | 'openEarly'

export default function AdminBatchReview({ detail }: { detail: AdminBatch }) {
  const b = detail.batch
  const isP = b.batchMode === 'P'
  const adminPath = `/api/admin/batches/${encodeURIComponent(b.batchCode)}`
  const batchPath = `/api/batches/${encodeURIComponent(b.batchCode)}`

  const [dialog, setDialog] = useState<Dialog | null>(null)
  const [reason, setReason] = useState('')
  const [issues, setIssues] = useState<BatchReviewIssue[]>([])
  const [minOpenAt, setMinOpenAt] = useState('')
  const [openAt, setOpenAt] = useState('')
  const [deadline, setDeadline] = useState('')
  const [overrideReceiptDate, setOverrideReceiptDate] = useState('')
  const [preorderDeadline, setPreorderDeadline] = useState('')
  const close = () => setDialog(null)

  const money = useGet<MoneySummaryResponse>(
    isP && b.status === 'Funding' ? `${batchPath}/money-summary` : null,
    undefined,
    { retry: false },
  )

  // Lô trả thẳng: máy chủ chỉ cho duyệt khi tài khoản nhà cung cấp đã xác minh.
  const payeeId = b.status === 'PendingApproval' && paysSupplierDirectly(b) ? b.supplierTerms?.supplierPartyId : null
  const supplierAccount = useGet<SupplierAccountResponse>(payeeId ? `/api/admin/parties/${payeeId}/payout-account` : null, undefined, { retry: false })

  const approve = useSend<AdminBatch, ApproveBatchRequest>('post', `${adminPath}/approve`, {
    success: 'Đã duyệt Lô.',
    quietError: true,
    onSuccess: close,
  })
  const reject = useSend<AdminBatch, RejectBatchRequest>('post', `${adminPath}/reject`, {
    success: 'Đã từ chối Lô.',
    quietError: true,
    onSuccess: close,
  })
  const revise = useSend<AdminBatch, RejectBatchRequest>('post', `${adminPath}/request-revision`, {
    success: 'Đã yêu cầu sửa lại Lô.',
    quietError: true,
    onSuccess: close,
  })
  const submit = useSend<BatchResponse, void>('post', `${batchPath}/submit`, {
    success: 'Đã gửi Lô đi duyệt.',
    quietError: true,
    onSuccess: close,
  })
  const cancel = useSend<BatchResponse, CancelBatchRequest>('post', `${batchPath}/cancel`, {
    success: 'Đã huỷ Lô.',
    quietError: true,
    onSuccess: close,
  })
  const openEarly = useSend<BatchCloseOutcome, void>('post', `${batchPath}/open-early`, {
    success: 'Đã mở Lô sớm khi đủ 100% vốn.',
    quietError: true,
    onSuccess: close,
  })
  const verifySupplierTerms = useSend<AdminBatch, VerifySupplierTermsRequest>('post', `${adminPath}/verify-supplier-terms`, {
    success: 'Đã xác minh điều khoản nhà cung cấp.',
    quietError: true,
  })

  const open = (next: Dialog) => {
    for (const m of [approve, reject, revise, submit, cancel, openEarly, verifySupplierTerms]) m.reset()
    setReason('')
    setIssues([])
    if (next === 'approve') {
      const now = new Date()
      const nowInput = toLocalInput(now)
      setMinOpenAt(nowInput)
      setOpenAt(nowInput)
      const draftDeadline = b.fundingDeadline ? new Date(b.fundingDeadline) : null
      setDeadline(draftDeadline && !Number.isNaN(draftDeadline.getTime()) && draftDeadline > now ? toLocalInput(draftDeadline) : '')
      setOverrideReceiptDate('')
      setPreorderDeadline('')
    }
    setDialog(next)
  }

  const pending = b.status === 'PendingApproval'
  const approved = detail.approvedAt !== null
  const plan = b.costPlan
  const receipt = formatDate(b.expectedReceiptDate)
  const leadDays = b.sourcingLeadDays ?? 3
  const receiptDisplay = b.expectedReceiptDate
    ? receipt
    : isP
      ? `Trong vòng ${leadDays} ngày sau hạn gọi vốn`
      : '—'
  const receiptDay = b.expectedReceiptDate ? b.expectedReceiptDate.slice(0, 10) : ''
  const effectiveReceiptDay = overrideReceiptDate || receiptDay
  const maxDeadline = (() => {
    if (!effectiveReceiptDay) return undefined
    const d = new Date(`${effectiveReceiptDay}T00:00:00Z`)
    if (Number.isNaN(d.getTime())) return undefined
    d.setUTCDate(d.getUTCDate() - 1)
    return `${d.toISOString().slice(0, 10)}T23:59`
  })()

  // Điều kiện mà backend kiểm khi duyệt; Lô P không bắt buộc có bên cam kết thu mua riêng.
  const isSingleSupplierV2 = isP && (b.sourcingTermsVersion ?? 1) === 2
  const st = b.supplierTerms
  const missing = [
    detail.operatorStatus !== 'Approved' && 'hộ nuôi chưa được duyệt',
    plan === null && 'kế hoạch chi phí',
    b.offers.length === 0 && 'chào giá',
    !isP && !b.offtakeBuyer && 'bên cam kết thu mua',
    isSingleSupplierV2 && !st?.supplierPartyId && 'nhà cung cấp cua đầu vào',
    supplierAccount.isSuccess && !supplierAccount.data.verified
      && (supplierAccount.data.proposed?.state === 'Pending' ? 'xác minh tài khoản nhà cung cấp (phần Tài khoản nhận tiền cua bên dưới)' : 'tài khoản nhà cung cấp (yêu cầu hộ nuôi khai lại)'),
  ].filter((m): m is string => !!m)
  const priceExpiresBeforeReceipt = isSingleSupplierV2 && !!st?.priceValidUntil && !!effectiveReceiptDay && st.priceValidUntil < effectiveReceiptDay

  const openAtError =
    openAt && minOpenAt && openAt < minOpenAt ? 'Thời điểm mở gọi vốn không được ở quá khứ.' : undefined
  const deadlineError = deadline
    ? openAt && openAt >= deadline
      ? 'Hạn gọi vốn phải sau giờ mở.'
      : effectiveReceiptDay && deadline.slice(0, 10) >= effectiveReceiptDay
        ? `Hạn gọi vốn phải trước ngày nhận cua ${overrideReceiptDate ? formatDate(overrideReceiptDate) : receipt}.`
        : undefined
    : undefined
  const overrideReceiptError =
    overrideReceiptDate && deadline && overrideReceiptDate <= deadline.slice(0, 10)
      ? 'Ngày nhận cua dự kiến phải sau ngày hạn gọi vốn.'
      : undefined
  const preorderDeadlineError = preorderDeadline
    ? minOpenAt && preorderDeadline < minOpenAt
      ? 'Hạn nhận đặt trước không được ở quá khứ.'
      : receiptDay && preorderDeadline.slice(0, 10) >= receiptDay
        ? `Hạn nhận đặt trước phải trước ngày nhận cua ${receipt}.`
        : undefined
    : undefined
  const approveReady = isP
    ? !!openAt && !!deadline && !openAtError && !deadlineError && !overrideReceiptError
    : !preorderDeadlineError

  const canOpenEarly =
    isP &&
    b.status === 'Funding' &&
    b.targetCapital > 0 &&
    (money.data?.batch.contributed ?? 0) >= b.targetCapital

  return (
    <OpPanel
      accent={pending || b.canSubmit || canOpenEarly}
      title={pending ? 'Chờ quyết định duyệt' : b.canSubmit ? 'Lô nháp, chưa gửi duyệt' : undefined}
    >
      <OpFacts
        items={[
          { label: 'Số cua kế hoạch', value: `${b.plannedQuantity} con` },
          isP
            ? { label: 'Vốn mục tiêu', value: formatVnd(b.targetCapital) }
            : { label: 'Giá sàn mỗi kg', value: b.floorPricePerKg ? formatVnd(b.floorPricePerKg) : '—' },
          {
            label: 'Chi phí chuẩn mỗi con',
            value: plan ? formatVnd(plan.costPerCrab) : 'Chưa có',
            tone: plan ? undefined : 'warn',
          },
          { label: 'Nhận cua dự kiến', value: receiptDisplay },
        ]}
      />

      {pending && missing.length > 0 && (
        <OpNote tone="danger">Chưa duyệt được, còn thiếu: {missing.join(', ')}.</OpNote>
      )}
      {pending && priceExpiresBeforeReceipt && (
        <OpNote tone="danger">
          Hiệu lực báo giá nhà cung cấp ({formatDate(st?.priceValidUntil)}) hết trước ngày nhận cua dự kiến ({overrideReceiptDate ? formatDate(overrideReceiptDate) : receipt}).
        </OpNote>
      )}
      {pending && plan?.assessment && (plan.assessment.overallLevel === 'Warning' || plan.assessment.overallLevel === 'HighRisk') && (
        <OpNote tone={plan.assessment.overallLevel === 'HighRisk' ? 'danger' : 'warn'}>
          {plan.assessment.summary}
        </OpNote>
      )}
      {!pending && b.canSubmit && plan === null && (
        <OpNote tone="info">Lưu kế hoạch chi phí ở tab Chi phí rồi gửi duyệt.</OpNote>
      )}

      {(pending || b.canSubmit || b.canCancel || canOpenEarly) && (
        <div className="op-inline">
          {b.status === 'Sourcing' && isSingleSupplierV2 && !!st?.agreementDocId && st.agreementStatus !== 'Verified' && (
            <OpBtn
              variant="ghost"
              disabled={verifySupplierTerms.isPending}
              onClick={() => verifySupplierTerms.mutate({ note: 'Đã đối chiếu chứng từ thoả thuận nhà cung cấp' })}
            >
              <Check size={17} /> {verifySupplierTerms.isPending ? 'Đang xác minh…' : 'Xác minh điều khoản nhà cung cấp'}
            </OpBtn>
          )}
          {pending && (
            <OpBtn disabled={missing.length > 0} onClick={() => open('approve')}>
              <Check size={17} /> Duyệt
            </OpBtn>
          )}
          {pending && (
            <OpBtn variant="ghost" onClick={() => open('revise')}>
              <PencilLine size={17} /> Yêu cầu sửa lại
            </OpBtn>
          )}
          {pending && (
            <OpBtn variant="danger" onClick={() => open('reject')}>
              <X size={17} /> Từ chối
            </OpBtn>
          )}
          {!pending && b.canSubmit && (
            <OpBtn disabled={plan === null} onClick={() => open('submit')}>
              <Send size={17} /> Gửi duyệt
            </OpBtn>
          )}
          {isP && !approved && (
            <OpBtn
              variant="ghost"
              disabled={plan === null}
              onClick={() => void openFile(`${batchPath}/contract-preview`)}
            >
              <FileText size={17} /> Xem trước hợp đồng
            </OpBtn>
          )}
          {canOpenEarly && (
            <OpBtn onClick={() => open('openEarly')}>
              <Zap size={16} /> Mở Lô sớm (đã đủ 100% vốn)
            </OpBtn>
          )}
          {b.canCancel && (
            <OpBtn variant="danger" onClick={() => open('cancel')}>
              <Ban size={17} /> Huỷ Lô
            </OpBtn>
          )}
        </div>
      )}

      {approved && (
        <div className="op-inline">
          <a className="op-link" href={`/batches/${encodeURIComponent(b.batchCode)}`}>
            Trang công khai
          </a>
          {isP && (
            <a className="op-link" href="/admin/funding">
              Gọi vốn
            </a>
          )}
          {isP && (
            <a className="op-link" href="/admin/tranches">
              Giải ngân
            </a>
          )}
          <a className="op-link" href="/admin/finance">
            Lệnh chi
          </a>
          <a className="op-link" href="/admin/settlements">
            Quyết toán
          </a>
        </div>
      )}

      {dialog === 'approve' && (
        <OpConfirm
          title="Duyệt Lô"
          sub={`${b.batchCode} · ${b.title}`}
          confirmLabel="Duyệt"
          wide
          pending={approve.isPending}
          error={approve.error}
          disabled={!approveReady}
          onConfirm={() =>
            approve.mutate(
              isP
                ? {
                    fundingOpenAt: localToIso(openAt),
                    fundingDeadline: localToIso(deadline),
                    ...(overrideReceiptDate ? { expectedReceiptDate: overrideReceiptDate } : {}),
                  }
                : preorderDeadline ? { preorderDeadline: localToIso(preorderDeadline) } : {},
            )
          }
          onClose={close}
        >
          {isP ? (
            <>
              <div className="op-form__row">
                <Field label="Mở gọi vốn lúc" required error={openAtError}>
                  <Input
                    type="datetime-local"
                    value={openAt}
                    min={minOpenAt}
                    onChange={(e) => setOpenAt(e.target.value)}
                  />
                </Field>
                <Field
                  label="Hạn gọi vốn"
                  required
                  hint={
                    b.expectedReceiptDate && !overrideReceiptDate
                      ? `Trước ngày nhận cua ${receipt}`
                      : `Để trống ngày nhận cua bên dưới thì hệ thống tự tính = Hạn gọi vốn + ${leadDays} ngày chuẩn bị bắt cua.`
                  }
                  error={deadlineError}
                >
                  <Input
                    type="datetime-local"
                    value={deadline}
                    min={openAt || minOpenAt}
                    max={maxDeadline}
                    onChange={(e) => setDeadline(e.target.value)}
                  />
                </Field>
              </div>
              <Field
                label="Ngày nhận cua dự kiến (tuỳ chọn chỉnh tay)"
                hint="Bỏ trống để hệ thống tự cộng số ngày chuẩn bị bắt cua sau khi chốt vốn."
                error={overrideReceiptError}
              >
                <Input
                  type="date"
                  value={overrideReceiptDate}
                  min={deadline ? deadline.slice(0, 10) : minOpenAt.slice(0, 10)}
                  onChange={(e) => setOverrideReceiptDate(e.target.value)}
                />
              </Field>
            </>
          ) : (
            <Field
              label="Hạn nhận đặt trước (tuỳ chọn)"
              hint="Lô T/A không mở đặt trước cho khách cũ trước QC; chỉ nhập nếu cần lưu mốc tham chiếu."
              error={preorderDeadlineError}
            >
              <Input
                type="datetime-local"
                value={preorderDeadline}
                min={minOpenAt}
                max={maxDeadline}
                onChange={(e) => setPreorderDeadline(e.target.value)}
              />
            </Field>
          )}
          <OpNote tone="info">Duyệt xong, chi phí, sản lượng, chào giá và giá sàn bị khoá.</OpNote>
        </OpConfirm>
      )}

      {(dialog === 'reject' || dialog === 'revise') && (
        <OpConfirm
          title={dialog === 'reject' ? 'Từ chối Lô' : 'Yêu cầu sửa lại Lô'}
          sub={`${b.batchCode} · ${b.title}`}
          confirmLabel={dialog === 'reject' ? 'Từ chối' : 'Gửi yêu cầu sửa'}
          variant={dialog === 'reject' ? 'danger' : 'primary'}
          pending={dialog === 'reject' ? reject.isPending : revise.isPending}
          error={dialog === 'reject' ? reject.error : revise.error}
          disabled={!reviewIssuesReady(issues)}
          wide
          onConfirm={() => (dialog === 'reject' ? reject : revise).mutate({ issues: issues.map((i) => ({ ...i, note: i.note.trim() })) })}
          onClose={close}
        >
          <BatchSectionPicker value={issues} onChange={setIssues} />
          {dialog === 'revise' && <OpNote tone="info">Người nuôi thấy các phần đã chọn tô đỏ kèm góp ý, sửa xong thì gửi duyệt lại.</OpNote>}
          {dialog === 'reject' && <OpNote tone="danger">Lô bị từ chối không mở lại được.</OpNote>}
        </OpConfirm>
      )}

      {dialog === 'submit' && (
        <OpConfirm
          title="Gửi Lô đi duyệt"
          sub={`${b.batchCode} · ${b.title}`}
          confirmLabel="Gửi duyệt"
          pending={submit.isPending}
          error={submit.error}
          onConfirm={() => submit.mutate()}
          onClose={close}
        />
      )}

      {dialog === 'openEarly' && (
        <OpConfirm
          title="Mở Lô sớm (đã đủ 100% vốn)"
          sub={`${b.batchCode} · ${b.title}`}
          confirmLabel="Mở Lô ngay"
          pending={openEarly.isPending}
          error={openEarly.error}
          onConfirm={() => openEarly.mutate()}
          onClose={close}
        >
          <p className="rd-muted">
            Lô đã nhận đủ 100% vốn mục tiêu ({formatVnd(b.targetCapital)}). Mở Lô sớm sẽ chốt sổ góp vốn,
            lập 2 đợt giải ngân và chuyển Lô sang giai đoạn mua nguồn bắt cua ngay hôm nay.
          </p>
        </OpConfirm>
      )}

      {dialog === 'cancel' && (
        <OpConfirm
          title="Huỷ Lô"
          sub={`${b.batchCode} · ${b.title}`}
          confirmLabel="Huỷ Lô"
          variant="danger"
          pending={cancel.isPending}
          error={cancel.error}
          disabled={!reason.trim()}
          onConfirm={() => cancel.mutate({ reason: reason.trim() })}
          onClose={close}
        >
          <ReasonField value={reason} onChange={setReason} label="Lý do huỷ" />
          <OpNote tone="danger">Cọc đặt trước đã trả sẽ được hoàn. Không hoàn tác được.</OpNote>
        </OpConfirm>
      )}
    </OpPanel>
  )
}
