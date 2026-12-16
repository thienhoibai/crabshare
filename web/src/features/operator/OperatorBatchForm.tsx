import { useEffect, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useParams, useSearchParams } from 'react-router'
import { ArrowLeft, Ban, Check, Send } from '../../shared/ui/icons'
import type { BatchResponse, CancelBatchRequest, OperatorResponse, PayoutProfileResponse, SubmitBatchRequest } from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import {
  Checkbox,
  Field,
  OpAside,
  OpBack,
  OpBtn,
  OpConfirm,
  OpError,
  OpFlow,
  OpHeading,
  OpLoading,
  OpNote,
  OpPanel,
  StatusBadge,
  TextArea,
  errorMessage,
  formatDate,
  formatVnd,
  label,
  toast,
  useGet,
  useSend,
  type FlowStep,
} from '../../shared/ui/console'
import BatchContractPreview from './BatchContractPreview'
import BatchTermsForm from './BatchTermsForm'
import { crabTypeShortLabel, normalizeLegacyBatchStep, type WizardStep } from './rasBatchModel'
import './operatorBatchForm.css'

const STEPS: { key: WizardStep; shortLabel: string }[] = [
  { key: 'thiet-lap', shortLabel: 'Thiết lập Lô' },
  { key: 'gui-duyet', shortLabel: 'Hợp đồng & Gửi duyệt' },
]

function StepNav({ step, onBack }: { step: WizardStep; onBack?: () => void }) {
  return (
    <nav className="bf-steps" aria-label="Các bước soạn Lô">
      {STEPS.map((item, idx) => {
        const active = step === item.key
        const done = !active && idx === 0
        return (
          <button key={item.key} type="button" aria-current={active ? 'step' : undefined}
            className={done ? 'is-done' : ''} disabled={!done}
            aria-label={`${idx + 1}. ${item.shortLabel}`} onClick={done ? onBack : undefined}>
            <span>{done ? <Check size={15} /> : idx + 1}</span>
            {idx ? 'Xem và gửi duyệt' : 'Thiết lập lô'}
          </button>
        )
      })}
    </nav>
  )
}

function SubmitStep({ batch, onBack }: { batch: BatchResponse; onBack: () => void }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [dialog, setDialog] = useState<'submit' | 'cancel' | null>(null)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [inlineProof, setInlineProof] = useState<File | null>(null)
  const [conflictNote, setConflictNote] = useState<string | null>(null)
  const base = `/api/batches/${encodeURIComponent(batch.batchCode)}`
  const workspace = `/operator/batches/${encodeURIComponent(batch.batchCode)}`
  const payout = useGet<PayoutProfileResponse>(
    '/api/me/payout-account',
    { ownerType: 'Operator' },
    { retry: false },
  )
  const submit = useMutation<BatchResponse, unknown, SubmitBatchRequest | undefined>({
    mutationFn: async (body) => (await http.post<BatchResponse>(`${base}/submit`, body ?? undefined)).data,
    onSuccess: () => {
      void queryClient.invalidateQueries()
      toast('Đã gửi Lô cho Admin duyệt.')
      navigate(workspace)
    },
    onError: (err) => {
      const status = (err as { response?: { status?: number } })?.response?.status
      if (status === 409) {
        setConflictNote('Điều khoản nhà cung cấp hoặc chi phí đã thay đổi — hệ thống vừa tải lại bản mới nhất để bạn kiểm tra.')
        setDialog(null)
        void queryClient.invalidateQueries()
      }
    },
  })
  const uploadProof = useMutation({
    mutationFn: async (file: File) => {
      const form = new FormData()
      form.append('file', file)
      if (batch.supplierTerms?.priceValidUntil) form.append('priceValidUntil', batch.supplierTerms.priceValidUntil)
      if (batch.supplierTerms?.agreementNote) form.append('note', batch.supplierTerms.agreementNote)
      return (await http.post<BatchResponse>(`${base}/supplier-agreement-proof`, form)).data
    },
    onSuccess: (updated) => {
      setInlineProof(null)
      queryClient.setQueryData([`/api/operators/me/batches/${encodeURIComponent(batch.batchCode)}`, undefined], updated)
      void queryClient.invalidateQueries()
      toast('Đã tải chứng từ thoả thuận nhà cung cấp.')
    },
  })
  const cancel = useSend<BatchResponse, CancelBatchRequest>('post', `${base}/cancel`, {
    success: 'Đã huỷ Lô.',
    onSuccess: () => navigate(workspace),
    quietError: true,
  })
  const plan = batch.costPlan
  const planReady = !!plan && plan.status === 'Draft' && plan.items.length > 0
  const payoutAccount = payout.data?.account ?? null
  const payoutReady = payoutAccount?.status === 'Active' && payoutAccount?.nameMatchStatus === 'Matched'
  const isV2 = (batch.sourcingTermsVersion ?? 1) === 2
  const st = batch.supplierTerms
  const supplierReady = !isV2 || (!!st?.supplierPartyId && st.supplierVerificationStatus === 'Verified' && st.supplierRoleActive)
  const agreementReady = !isV2 || !!st?.agreementDocId

  useEffect(() => {
    setConfirmed(false)
  }, [batch.batchCode, plan?.versionNo, st?.termsVersion])

  const checks: FlowStep[] = [
    {
      title: 'Tài khoản nhận tiền (Bên A)',
      sub: payout.isPending
        ? 'Đang kiểm tra tài khoản ngân hàng của hộ nuôi…'
        : payoutReady && payoutAccount
          ? `${payoutAccount.bankCode} · ${payoutAccount.accountNo}`
          : 'Chưa khai hoặc chưa xác minh khớp tên hộ nuôi',
      state: payout.isPending ? 'todo' : payoutReady ? 'done' : 'bad',
    },
    {
      title: 'Kế hoạch nuôi RAS',
      sub: `${batch.plannedQuantity} con · nuôi ${batch.holdingDays ?? 0} ngày${batch.plannedSupplier ? ` · NCC: ${batch.plannedSupplier.legalName}` : ''}`,
      state: 'done',
    },
    ...(isV2 ? [
      {
        title: 'Nhà cung cấp cua đầu vào',
        sub: !st?.supplierPartyId
          ? 'Chưa chọn nhà cung cấp ở bước 1'
          : st.supplierVerificationStatus !== 'Verified'
            ? `${st.supplierName ?? 'Nhà cung cấp'} · chờ Admin xác minh`
            : !st.supplierRoleActive
              ? `${st.supplierName ?? 'Nhà cung cấp'} · vai trò cung cấp chưa kích hoạt`
              : `${st.supplierName ?? 'Nhà cung cấp'} · đã xác minh`,
        state: (supplierReady ? 'done' : 'bad') as FlowStep['state'],
      },
      {
        title: 'Chứng từ thoả thuận vựa',
        sub: agreementReady
          ? `Đã đính kèm${st?.priceValidUntil ? ` · hiệu lực tới ${st.priceValidUntil}` : ''}`
          : 'Cần tải PDF hoặc ảnh thoả thuận giá & giao bù',
        state: (agreementReady ? 'done' : 'bad') as FlowStep['state'],
      },
    ] : []),
    {
      title: 'Giá bán sỉ',
      sub:
        batch.offers.length > 0
          ? `${batch.offers.length} cỡ thương phẩm${batch.floorPricePerKg ? ` · giá sàn ${formatVnd(batch.floorPricePerKg)}/kg` : ''}`
          : 'Chưa đủ',
      state: batch.offers.length > 0 ? 'done' : 'bad',
    },
    {
      title: 'Dự toán chi phí',
      sub: planReady ? `${plan.items.length} khoản chi` : 'Cần lưu lại ở bước 1',
      state: planReady ? 'done' : 'bad',
    },
    {
      title: 'Điều kiện mở lô',
      sub: planReady && batch.minViableCapital <= batch.targetCapital
        ? `${batch.fundingDeadline ? `Hạn góp vốn ${formatDate(batch.fundingDeadline)} · ` : ''}Tối thiểu ${formatVnd(batch.minViableCapital)} · Tối đa ${formatVnd(batch.targetCapital)}`
        : 'Vui lòng kiểm tra dự toán',
      state: !planReady ? 'todo' : batch.minViableCapital <= batch.targetCapital ? 'done' : 'bad',
    },
  ]
  const ready = checks.every((c) => c.state === 'done')

  return (
    <div className="bf-submit-layout">
      <div className="bf-submit-side">
        {conflictNote && <OpNote tone="warn">{conflictNote}</OpNote>}
        {payout.isSuccess && !payoutReady && (
          <OpNote tone="danger">
            Hộ nuôi cần khai báo và xác minh tài khoản ngân hàng nhận tiền khớp tên pháp lý trước khi gửi
            duyệt Lô để điền vào Hợp đồng hợp tác (Bên A).{' '}
            <a className="op-link" href="/operator/payout-account">
              Khai tài khoản nhận tiền ngay →
            </a>
          </OpNote>
        )}

        <OpPanel title="Kiểm tra trước khi gửi">
          <OpFlow steps={checks} />
          {isV2 && !agreementReady && (
            <div className="op-stack" style={{ marginTop: 12, paddingTop: 12, borderTop: '1px solid var(--line, #e6e1d6)' }}>
              <Field label="Tải chứng từ thoả thuận nhà cung cấp (PDF/Ảnh)" required>
                <input
                  type="file"
                  accept=".pdf,image/*"
                  aria-label="Tải chứng từ thoả thuận vựa"
                  onChange={(e) => setInlineProof(e.target.files?.[0] ?? null)}
                />
              </Field>
              {uploadProof.isError && <OpNote tone="danger">{errorMessage(uploadProof.error)}</OpNote>}
              <OpBtn
                type="button"
                sm
                disabled={!inlineProof || uploadProof.isPending}
                onClick={() => inlineProof && uploadProof.mutate(inlineProof)}
              >
                {uploadProof.isPending ? 'Đang tải…' : 'Tải chứng từ ngay'}
              </OpBtn>
            </div>
          )}
        </OpPanel>

        <OpAside className="bf-summary">
          <div className="bf-summary__head">
            <b className="bf-summary__title">{batch.title}</b>
            <span className="bf-summary__sub">
              {crabTypeShortLabel(batch.crabType)} · {batch.plannedQuantity} hộp RAS
            </span>
          </div>
          <div className="bf-confirm-box">
            <b className="bf-confirm-title">Xác nhận trước khi gửi Lô</b>
            <ul className="bf-confirm-list">
              <li>Đã kiểm tra kế hoạch nuôi RAS, bảng giá bán sỉ, chi phí cả vụ và cách chia tiền lời.</li>
              {isV2 && (
                <li>
                  Đã kiểm tra thông tin nhà cung cấp, chứng từ thoả thuận và điều khoản giao bù{' '}
                  {st?.replacementWindowHours ?? 24} giờ · hạn công nợ {st?.creditDays ?? 7} ngày.
                </li>
              )}
              <li>Đã xem trước bản hợp đồng điện tử tự sinh sẽ hiển thị cho nhà đầu tư.</li>
              <li>Hiểu rằng các điều khoản thương mại sẽ khoá sau khi Admin duyệt Lô.</li>
            </ul>
            <Checkbox checked={confirmed} onChange={setConfirmed} disabled={!ready}>
              Tôi xác nhận thông tin Lô và bản xem trước hợp đồng là chính xác
            </Checkbox>
          </div>

          {batch.canSubmit && (
            <OpBtn full disabled={!ready || !confirmed} onClick={() => setDialog('submit')}>
              <Send size={16} /> Gửi Admin duyệt
            </OpBtn>
          )}
          {batch.canSubmit && ready && !confirmed && (
            <p className="bf-confirm-hint">Đánh dấu xác nhận ở trên để gửi Lô cho Admin duyệt.</p>
          )}
          <OpBtn full variant="ghost" onClick={onBack}>
            <ArrowLeft size={16} /> Quay lại chỉnh sửa
          </OpBtn>
          {batch.canCancel && (
            <OpBtn full variant="danger" onClick={() => setDialog('cancel')}>
              <Ban size={16} /> Huỷ Lô
            </OpBtn>
          )}
        </OpAside>
      </div>

      <div className="bf-submit-doc">
        <BatchContractPreview batch={batch} />
      </div>

      {dialog === 'submit' && (
        <OpConfirm
          title="Gửi Lô cho Admin duyệt"
          sub={batch.title}
          confirmLabel="Gửi duyệt"
          pending={submit.isPending}
          error={submit.error}
          onConfirm={() => submit.mutate(isV2
            ? { termsVersion: st?.termsVersion ?? null, supplierTermsConfirmed: confirmed }
            : undefined)}
          onClose={() => setDialog(null)}
        >
          <p className="rd-muted">Trong lúc chờ duyệt Lô không sửa được.</p>
        </OpConfirm>
      )}
      {dialog === 'cancel' && (
        <OpConfirm
          title="Huỷ Lô"
          sub={batch.title}
          confirmLabel="Huỷ Lô"
          variant="danger"
          pending={cancel.isPending}
          error={cancel.error}
          disabled={!reason.trim()}
          onConfirm={() => cancel.mutate({ reason: reason.trim() })}
          onClose={() => setDialog(null)}
        >
          <Field label="Lý do huỷ" required>
            <TextArea value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
    </div>
  )
}

export default function OperatorBatchForm() {
  const { code } = useParams()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const batch = useGet<BatchResponse>(
    code ? `/api/operators/me/batches/${encodeURIComponent(code)}` : null,
  )
  const operator = useGet<OperatorResponse>(code ? null : '/api/operators/me', undefined, { retry: false })
  const step: WizardStep = !code ? 'thiet-lap' : normalizeLegacyBatchStep(params.get('buoc'))
  const go = (next: WizardStep) => {
    if (code) setParams({ buoc: next }, { replace: true })
  }
  useEffect(() => {
    window.scrollTo({ top: 0 })
  }, [step])

  const b = batch.data
  const op = operator.data

  const heading = (
    <OpHeading
      crumb={
        <OpBack href={code ? `/operator/batches/${encodeURIComponent(code)}` : '/operator/batches'}>
          <ArrowLeft size={16} /> {code ? 'Về trang của Lô' : 'Lô của tôi'}
        </OpBack>
      }
      title={b ? b.title : 'Tạo lô nuôi'}
      action={b ? <StatusBadge kind="batch" value={b.status} /> : undefined}
    />
  )

  if (!code) {
    const blocked = Boolean(op && (op.status !== 'Approved' || op.memberRole !== 'Owner'))
    const blockedText =
      op?.status === 'Suspended'
        ? 'Hộ nuôi đang bị tạm dừng nên không tạo được Lô mới (các Lô đang chạy vẫn tiếp tục tới quyết toán).'
        : op?.status === 'Rejected'
          ? `Hồ sơ hộ nuôi đã bị từ chối${op.rejectionReason ? ` (${op.rejectionReason})` : ''} nên không tạo được Lô.`
          : op?.memberRole && op.memberRole !== 'Owner'
            ? 'Chỉ chủ hộ nuôi mới được tạo Lô.'
            : 'Hồ sơ hộ nuôi chưa được duyệt nên chưa tạo được Lô.'

    if (blocked) {
      return (
        <div className="bf-page">
          {heading}
          <OpNote tone="danger">
            {blockedText}{' '}
            <a className="op-link" href="/operator/register">
              Xem hồ sơ hộ nuôi →
            </a>
          </OpNote>
        </div>
      )
    }

    return (
      <div className="bf-page">
        <div className="bf-header">{heading}<StepNav step={step} /></div>
        <BatchTermsForm
          batch={null}
          operatorName={op?.legalName ?? null}
          onSaved={(saved) =>
            navigate(`/operator/batches/${encodeURIComponent(saved.batchCode)}/edit?buoc=gui-duyet`, {
              replace: true,
            })
          }
        />
      </div>
    )
  }

  if (batch.isPending) return <OpLoading />
  if (batch.isError || !b) return <OpError error={batch.error} onRetry={() => void batch.refetch()} />

  if (b.batchMode !== 'P' || !b.canEdit) {
    return (
      <div className="bf-page">
        {heading}
        <OpNote tone="info">
          {b.batchMode !== 'P'
            ? `Lô ${b.batchMode} do Admin soạn.`
            : `Lô ${label('batch', b.status).toLowerCase()} nên không sửa được.`}{' '}
          <a className="op-link" href={`/operator/batches/${encodeURIComponent(b.batchCode)}`}>
            Về trang của Lô
          </a>
        </OpNote>
      </div>
    )
  }

  const onSetup = step === 'thiet-lap'
  return (
    <div className="bf-page">
      <div className="bf-header">{heading}<StepNav step={step} onBack={() => go('thiet-lap')} /></div>
      {b.rejectionReason && (
        <OpNote tone="danger">
          <b>Admin yêu cầu sửa:</b> {b.rejectionReason}
        </OpNote>
      )}
      {/* Giữ form Bước 1 trong cây khi sang Bước 2 để không mất số đang chỉnh dở nếu quay lại. */}
      <div hidden={!onSetup}>
        <BatchTermsForm
          key={`${b.batchCode}-${b.costPlan?.versionNo ?? 0}`}
          batch={b}
          operatorName={b.executor?.legalName ?? op?.legalName ?? null}
          onSaved={() => go('gui-duyet')}
        />
      </div>
      {step === 'gui-duyet' && <SubmitStep batch={b} onBack={() => go('thiet-lap')} />}
    </div>
  )
}
