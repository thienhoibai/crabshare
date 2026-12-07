/* /operator/batches/new và /operator/batches/:code/edit — Soạn một Lô P (WF-02) qua bốn bước ngắn:
   Lô → Giá và vốn (POST /api/batches hoặc PUT /api/batches/{code}) → Chi phí (PUT …/cost-plan) → Gửi duyệt (POST …/submit) hoặc huỷ (POST …/cancel). */
import { useEffect, useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router'
import { ArrowLeft, Ban, Check, Send } from '../../shared/ui/icons'
import type { BatchResponse, CancelBatchRequest, OperatorResponse } from '../../shared/api/api.gen'
import {
  Checkbox, Field, OpAside, OpBack, OpBtn, OpConfirm, OpDl, OpError, OpFlow, OpHeading, OpLoading, OpNote, OpPanel, StatusBadge, TextArea, formatVnd, label, useGet, useSend,
  type FlowStep,
} from '../../shared/ui/console'
import BatchContractPreview from './BatchContractPreview'
import BatchTermsForm, { type TermsPart } from './BatchTermsForm'
import CostPlanEditor from './CostPlanEditor'
import './operatorBatchForm.css'

type Step = 'lo' | 'gia' | 'chi-phi' | 'gui-duyet'
const STEPS: { key: Step; shortLabel: string }[] = [
  { key: 'lo', shortLabel: 'Lô' },
  { key: 'gia', shortLabel: 'Giá và vốn' },
  { key: 'chi-phi', shortLabel: 'Chi phí' },
  { key: 'gui-duyet', shortLabel: 'Gửi duyệt' },
]
const isStep = (value: string | null): value is Step => STEPS.some((s) => s.key === value)

function StepNav({
  step,
  saved,
  completedSteps,
  onChange,
}: {
  step: Step
  saved: boolean
  completedSteps: Set<Step>
  onChange: (next: Step) => void
}) {
  const currentIdx = STEPS.findIndex((s) => s.key === step)
  return (
    <div className="bf-stepper">
      <span className="bf-stepper__count">Bước {currentIdx + 1}/{STEPS.length}</span>
      <nav className="bf-steps" aria-label="Các bước soạn Lô">
        {STEPS.map((s, idx) => {
          // Hai bước sau cần Lô đã được lưu trên hệ thống.
          const locked = !saved && (s.key === 'chi-phi' || s.key === 'gui-duyet')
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
              ].filter(Boolean).join(' ')}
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

function SubmitStep({ batch }: { batch: BatchResponse }) {
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'submit' | 'cancel' | null>(null)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const base = `/api/batches/${encodeURIComponent(batch.batchCode)}`
  const workspace = `/operator/batches/${encodeURIComponent(batch.batchCode)}`
  const submit = useSend<BatchResponse, void>('post', `${base}/submit`, { success: 'Đã gửi Lô cho Admin duyệt.', onSuccess: () => navigate(workspace), quietError: true })
  const cancel = useSend<BatchResponse, CancelBatchRequest>('post', `${base}/cancel`, { success: 'Đã huỷ Lô.', onSuccess: () => navigate(workspace), quietError: true })
  const plan = batch.costPlan
  const planReady = !!plan && plan.status === 'Draft' && plan.items.length > 0

  useEffect(() => {
    setConfirmed(false)
  }, [batch.batchCode, plan?.versionNo])

  const checks: FlowStep[] = [
    { title: 'Thông tin Lô', sub: `${batch.plannedQuantity} con · ${batch.hasHolding ? `nuôi ${batch.holdingDays} ngày` : 'không lưu nuôi'}`, state: 'done' },
    {
      title: 'Giá bán và bên thu mua',
      sub: batch.offers.length && batch.offtakeBuyer ? `${batch.offers.length} quy cách · ${batch.offtakeBuyer.legalName}` : 'Chưa đủ',
      state: batch.offers.length && batch.offtakeBuyer ? 'done' : 'bad',
    },
    {
      title: 'Chi phí và mốc giải ngân',
      sub: !plan ? 'Chưa lưu' : plan.status !== 'Draft' ? 'Cần lưu lại ở bước 3' : `${plan.items.length} khoản · ${plan.milestones.length} mốc · ${formatVnd(plan.total)}`,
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
        <OpPanel title="Kiểm tra trước khi gửi">
          <OpFlow steps={checks} />
        </OpPanel>

        <OpAside className="bf-summary">
          <div className="bf-summary__head">
            <span className="bf-summary__eyebrow">Tóm tắt lô</span>
            <b className="bf-summary__title">{batch.title}</b>
            <span className="bf-summary__sub">{label('crabType', batch.crabType)} · {batch.plannedQuantity} con</span>
          </div>
          <OpDl items={[
            { label: 'Chi phí chuẩn mỗi con', value: plan ? formatVnd(plan.costPerCrab) : '—' },
            { label: 'Vốn mục tiêu', value: plan ? formatVnd(batch.targetCapital) : '—' },
            { label: 'Thù lao người nuôi', value: batch.baseRemunerationPct === null ? '—' : `${batch.baseRemunerationPct}%` },
          ]} />

          <div className="bf-confirm-box">
            <span className="bf-summary__eyebrow">Xác nhận trước khi gửi Lô</span>
            <ul className="bf-confirm-list">
              <li>Đã kiểm tra thông tin Lô, giá bán, bên thu mua, chi phí chuẩn và các mốc giải ngân.</li>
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
          {batch.canCancel && <OpBtn full variant="danger" onClick={() => setDialog('cancel')}><Ban size={16} /> Huỷ Lô</OpBtn>}
        </OpAside>
      </div>

      <div className="bf-submit-doc">
        <BatchContractPreview batch={batch} />
      </div>

      {dialog === 'submit' && (
        <OpConfirm title="Gửi Lô cho Admin duyệt" sub={batch.title} confirmLabel="Gửi duyệt" pending={submit.isPending} error={submit.error}
          onConfirm={() => submit.mutate()} onClose={() => setDialog(null)}>
          <p className="rd-muted">Trong lúc chờ duyệt Lô không sửa được.</p>
        </OpConfirm>
      )}
      {dialog === 'cancel' && (
        <OpConfirm title="Huỷ Lô" sub={batch.title} confirmLabel="Huỷ Lô" variant="danger" pending={cancel.isPending} error={cancel.error}
          disabled={!reason.trim()} onConfirm={() => cancel.mutate({ reason: reason.trim() })} onClose={() => setDialog(null)}>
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
  const [draftPart, setDraftPart] = useState<TermsPart>('lo')
  const [lotReady, setLotReady] = useState(false)
  const batch = useGet<BatchResponse>(code ? `/api/operators/me/batches/${encodeURIComponent(code)}` : null)
  const operator = useGet<OperatorResponse>(code ? null : '/api/operators/me', undefined, { retry: false })
  const wanted = params.get('buoc')
  const step: Step = !code ? draftPart : isStep(wanted) ? wanted : 'lo'
  const go = (next: Step) => (code ? setParams({ buoc: next }, { replace: true }) : setDraftPart(next === 'gia' ? 'gia' : 'lo'))
  const b = batch.data

  const heading = (
    <OpHeading
      crumb={<OpBack href={code ? `/operator/batches/${encodeURIComponent(code)}` : '/operator/batches'}><ArrowLeft size={16} /> {code ? 'Về trang của Lô' : 'Lô của tôi'}</OpBack>}
      eyebrow={b ? `${b.batchCode} · ${label('crabType', b.crabType)}` : 'Lô P · bạn nuôi, nhà đầu tư góp vốn'}
      title={b ? b.title : 'Tạo Lô P'}
      action={b ? <StatusBadge kind="batch" value={b.status} /> : undefined}
    />
  )

  if (!code) {
    const op = operator.data
    const blocked = op && (op.status !== 'Approved' || op.memberRole !== 'Owner')
    const blockedText = op?.status === 'Suspended'
      ? 'Hộ nuôi đang bị tạm dừng nên không tạo được Lô mới (các Lô đang chạy vẫn tiếp tục tới quyết toán).'
      : op?.status === 'Rejected'
        ? `Hồ sơ hộ nuôi đã bị từ chối${op.rejectionReason ? ` (${op.rejectionReason})` : ''} nên không tạo được Lô.`
        : op?.memberRole && op.memberRole !== 'Owner'
          ? 'Chỉ chủ hộ nuôi mới được tạo Lô.'
          : 'Hồ sơ hộ nuôi chưa được duyệt nên chưa tạo được Lô.'
    const completed = new Set<Step>()
    if (lotReady) completed.add('lo')

    return (
      <div className="bf-page">
        {heading}
        {blocked && <OpNote tone="danger">{blockedText} <a className="op-link" href="/operator/register">Xem hồ sơ</a></OpNote>}
        <StepNav step={step} saved={false} completedSteps={completed} onChange={go} />
        <BatchTermsForm
          batch={null}
          part={draftPart}
          onPart={setDraftPart}
          onLotReadyChange={setLotReady}
          onSaved={(saved) => navigate(`/operator/batches/${encodeURIComponent(saved.batchCode)}/edit?buoc=chi-phi`, { replace: true })}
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
          {b.batchMode !== 'P' ? `Lô ${b.batchMode} do Admin soạn.` : `Lô ${label('batch', b.status).toLowerCase()} nên không sửa được.`}{' '}
          <a className="op-link" href={`/operator/batches/${encodeURIComponent(b.batchCode)}`}>Về trang của Lô</a>
        </OpNote>
      </div>
    )
  }

  const completed = new Set<Step>(['lo'])
  if (b.offers.length > 0 && b.offtakeBuyer) completed.add('gia')
  if (b.costPlan && b.costPlan.status === 'Draft' && b.costPlan.items.length > 0) completed.add('chi-phi')

  const onTerms = step === 'lo' || step === 'gia'
  return (
    <div className="bf-page">
      {heading}
      {b.rejectionReason && <OpNote tone="danger"><b>Admin yêu cầu sửa:</b> {b.rejectionReason}</OpNote>}
      <StepNav step={step} saved completedSteps={completed} onChange={go} />
      {/* Giữ form điều khoản trong cây khi sang bước khác để số đang sửa dở không mất. */}
      <div hidden={!onTerms}>
        <BatchTermsForm key={b.batchCode} batch={b} part={step === 'gia' ? 'gia' : 'lo'} onPart={go} onSaved={() => go('chi-phi')} />
      </div>
      {step === 'chi-phi' && (
        <div className="bf-layout">
          <div className="bf-main">
            <CostPlanEditor key={`${b.batchCode}-${b.costPlan?.versionNo ?? 0}`} batch={b} onSaved={() => go('gui-duyet')} />
          </div>
          <OpAside className="bf-summary">
            <div className="bf-summary__head">
              <span className="bf-summary__eyebrow">Tóm tắt lô</span>
              <b className="bf-summary__title">{b.title}</b>
              <span className="bf-summary__sub">{label('crabType', b.crabType)}</span>
            </div>
            <OpDl items={[
              { label: 'Hình thức', value: b.hasHolding ? `Có lưu nuôi (${b.holdingDays ?? 0} ngày)` : 'Không lưu nuôi' },
              { label: 'Số con', value: `${b.plannedQuantity} con` },
              { label: 'Chi phí chuẩn mỗi con', value: b.costPlan ? formatVnd(b.costPlan.costPerCrab) : 'Chưa lưu' },
              { label: 'Vốn mục tiêu', value: b.costPlan ? formatVnd(b.targetCapital) : 'Chưa lưu', total: true },
            ]} />
          </OpAside>
        </div>
      )}
      {step === 'gui-duyet' && <SubmitStep batch={b} />}
    </div>
  )
}
