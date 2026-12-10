/* /operator/batches/new và /operator/batches/:code/edit — Soạn Lô P nuôi RAS v2 qua 3 bước:
   Bước 1: Kế hoạch & Chi phí → Bước 2: Giá bán & Chia lãi (lưu Batch + CostPlan) → Bước 3: Hợp đồng & Gửi duyệt (CT-2026-05, bắt buộc tài khoản nhận tiền Bên A). */
import { useEffect, useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router'
import { ArrowLeft, Ban, Check, Send } from '../../shared/ui/icons'
import type { BatchResponse, CancelBatchRequest, OperatorResponse, PayoutProfileResponse } from '../../shared/api/api.gen'
import {
  Checkbox,
  Field,
  OpAside,
  OpBack,
  OpBtn,
  OpConfirm,
  OpDl,
  OpError,
  OpFlow,
  OpHeading,
  OpLoading,
  OpNote,
  OpPanel,
  StatusBadge,
  TextArea,
  formatVnd,
  label,
  useGet,
  useSend,
  type FlowStep,
} from '../../shared/ui/console'
import BatchContractPreview from './BatchContractPreview'
import BatchTermsForm, { type TermsPart } from './BatchTermsForm'
import { crabTypeShortLabel, normalizeLegacyBatchStep, type WizardStep } from './rasBatchModel'
import './operatorBatchForm.css'

const STEPS: { key: WizardStep; shortLabel: string }[] = [
  { key: 'ke-hoach', shortLabel: 'Kế hoạch & Chi phí' },
  { key: 'gia-ban', shortLabel: 'Giá bán & Chia lãi' },
  { key: 'gui-duyet', shortLabel: 'Hợp đồng & Gửi duyệt' },
]

function StepNav({
  step,
  saved,
  completedSteps,
  onChange,
}: {
  step: WizardStep
  saved: boolean
  completedSteps: Set<WizardStep>
  onChange: (next: WizardStep) => void
}) {
  const currentIdx = STEPS.findIndex((s) => s.key === step)
  return (
    <div className="bf-stepper">
      <span className="bf-stepper__count">
        Bước {currentIdx + 1}/{STEPS.length}
      </span>
      <nav className="bf-steps" aria-label="Các bước soạn Lô">
        {STEPS.map((s, idx) => {
          const locked = !saved && s.key === 'gui-duyet'
          const isCurrent = s.key === step
          const isDone = !isCurrent && (completedSteps.has(s.key) || idx < currentIdx)
          return (
            <button
              key={s.key}
              type="button"
              className={[
                'bf-step',
                isCurrent ? 'is-on' : '',
                isDone ? 'is-done' : '',
                locked ? 'is-locked' : '',
              ]
                .filter(Boolean)
                .join(' ')}
              aria-current={isCurrent ? 'step' : undefined}
              aria-label={`${idx + 1}. ${s.shortLabel}`}
              disabled={locked}
              onClick={() => onChange(s.key)}
            >
              <span className="bf-step__dot" aria-hidden="true">
                {isDone ? <Check size={13} strokeWidth={3} /> : idx + 1}
              </span>
              <span>{s.shortLabel}</span>
            </button>
          )
        })}
      </nav>
    </div>
  )
}

function SubmitStep({ batch, onBack }: { batch: BatchResponse; onBack: () => void }) {
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'submit' | 'cancel' | null>(null)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const base = `/api/batches/${encodeURIComponent(batch.batchCode)}`
  const workspace = `/operator/batches/${encodeURIComponent(batch.batchCode)}`
  const payout = useGet<PayoutProfileResponse>(
    '/api/me/payout-account',
    { ownerType: 'Operator' },
    { retry: false },
  )
  const submit = useSend<BatchResponse, void>('post', `${base}/submit`, {
    success: 'Đã gửi Lô cho Admin duyệt.',
    onSuccess: () => navigate(workspace),
    quietError: true,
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

  useEffect(() => {
    setConfirmed(false)
  }, [batch.batchCode, plan?.versionNo])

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
      sub: `${batch.plannedQuantity} con · nuôi ${batch.holdingDays ?? 0} ngày · chuẩn bị bắt cua ${batch.sourcingLeadDays ?? 3} ngày`,
      state: 'done',
    },
    {
      title: 'Giá bán sỉ',
      sub:
        batch.offers.length > 0
          ? `${batch.offers.length} cỡ thương phẩm${batch.floorPricePerKg ? ` · giá sàn ${formatVnd(batch.floorPricePerKg)}/kg` : ''}`
          : 'Chưa đủ',
      state: batch.offers.length > 0 ? 'done' : 'bad',
    },
    {
      title: 'Chi phí và đợt giải ngân',
      sub: !plan
        ? 'Chưa lưu'
        : plan.status !== 'Draft'
          ? 'Cần lưu lại ở Bước 1–2'
          : `${plan.items.length} khoản · ${plan.milestones.length} đợt · ${formatVnd(plan.total)}`,
      state: planReady ? 'done' : 'bad',
    },
    {
      title: 'Vốn tối thiểu không quá vốn mục tiêu',
      sub: `${formatVnd(batch.minViableCapital)} / ${formatVnd(batch.targetCapital)}`,
      state: !planReady ? 'todo' : batch.minViableCapital <= batch.targetCapital ? 'done' : 'bad',
    },
  ]
  const ready = checks.every((c) => c.state === 'done')

  return (
    <div className="bf-submit-layout">
      <div className="bf-submit-side">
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
        </OpPanel>

        <OpAside className="bf-summary">
          <div className="bf-summary__head">
            <b className="bf-summary__title">{batch.title}</b>
            <span className="bf-summary__sub">
              {crabTypeShortLabel(batch.crabType)} · {batch.plannedQuantity} hộp RAS
            </span>
          </div>
          <OpDl
            items={[
              { label: 'Chi phí chuẩn mỗi con', value: plan ? formatVnd(plan.costPerCrab) : '—' },
              { label: 'Tổng vốn gọi (100%)', value: plan ? formatVnd(batch.targetCapital) : '—' },
              {
                label: 'Chia công nuôi',
                value: batch.baseRemunerationPct === null ? '—' : `${batch.baseRemunerationPct}%`,
              },
            ]}
          />

          <div className="bf-confirm-box">
            <b className="bf-confirm-title">Xác nhận trước khi gửi Lô</b>
            <ul className="bf-confirm-list">
              <li>Đã kiểm tra kế hoạch nuôi RAS, bảng giá bán sỉ, chi phí trực tiếp và 2 đợt giải ngân.</li>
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
          onConfirm={() => submit.mutate()}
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
  const [draftPart, setDraftPart] = useState<TermsPart>('ke-hoach')
  const [step1Ready, setStep1Ready] = useState(false)
  const batch = useGet<BatchResponse>(
    code ? `/api/operators/me/batches/${encodeURIComponent(code)}` : null,
  )
  const operator = useGet<OperatorResponse>(code ? null : '/api/operators/me', undefined, { retry: false })
  const normalized = normalizeLegacyBatchStep(params.get('buoc'))
  const step: WizardStep = !code ? draftPart : normalized
  const go = (next: WizardStep) =>
    code
      ? setParams({ buoc: next }, { replace: true })
      : setDraftPart(next === 'gia-ban' ? 'gia-ban' : 'ke-hoach')
  const b = batch.data
  const op = operator.data

  const heading = (
    <OpHeading
      crumb={
        <OpBack href={code ? `/operator/batches/${encodeURIComponent(code)}` : '/operator/batches'}>
          <ArrowLeft size={16} /> {code ? 'Về trang của Lô' : 'Lô của tôi'}
        </OpBack>
      }
      eyebrow={
        b
          ? `${b.batchCode} · ${label('crabType', b.crabType)}`
          : 'Lô P · bạn nuôi hộp RAS, nhà đầu tư góp vốn'
      }
      title={b ? b.title : 'Tạo Lô P'}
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

    const completed = new Set<WizardStep>()
    if (step1Ready) completed.add('ke-hoach')

    return (
      <div className="bf-page">
        {heading}
        <StepNav step={step} saved={false} completedSteps={completed} onChange={go} />
        <BatchTermsForm
          batch={null}
          operatorName={op?.legalName ?? null}
          part={draftPart}
          onPart={setDraftPart}
          onStep1ReadyChange={setStep1Ready}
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

  const completed = new Set<WizardStep>()
  if (b.costPlan && b.costPlan.status === 'Draft' && b.costPlan.items.length > 0) completed.add('ke-hoach')
  if (b.offers.length > 0) completed.add('gia-ban')

  const onTerms = step === 'ke-hoach' || step === 'gia-ban'
  return (
    <div className="bf-page">
      {heading}
      {b.rejectionReason && (
        <OpNote tone="danger">
          <b>Admin yêu cầu sửa:</b> {b.rejectionReason}
        </OpNote>
      )}
      <StepNav step={step} saved completedSteps={completed} onChange={go} />
      {/* Giữ form điều khoản trong cây khi sang Bước 3 để không mất số đang chỉnh dở nếu quay lại. */}
      <div hidden={!onTerms}>
        <BatchTermsForm
          key={`${b.batchCode}-${b.costPlan?.versionNo ?? 0}`}
          batch={b}
          operatorName={b.executor?.legalName ?? op?.legalName ?? null}
          part={step === 'gia-ban' ? 'gia-ban' : 'ke-hoach'}
          onPart={go}
          onSaved={() => go('gui-duyet')}
        />
      </div>
      {step === 'gui-duyet' && <SubmitStep batch={b} onBack={() => go('gia-ban')} />}
    </div>
  )
}
