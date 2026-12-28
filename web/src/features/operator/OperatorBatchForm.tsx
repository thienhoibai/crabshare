import { useEffect, useRef, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useParams, useSearchParams } from 'react-router'
import { ArrowLeft, Ban, Check, FileText, Send } from '../../shared/ui/icons'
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
  OpTabs,
  StatusBadge,
  TextArea,
  formatVnd,
  label,
  toast,
  useGet,
  useSend,
  type FlowStep,
} from '../../shared/ui/console'
import { BatchReviewFeedback } from '../../shared/batch/batchReviewSections'
import BatchContractPreview from './BatchContractPreview'
import BatchInvestorPreview from './BatchInvestorPreview'
import BatchTermsForm from './BatchTermsForm'
import { fundingLimits } from './fundingSplit'
import { SupplierAccountPanel, supplierAccountReady, useSupplierAccount } from './SupplierAccountPanel'
import { paysSupplierDirectly } from '../../shared/batch/supplierPayout'
import { normalizeLegacyBatchStep, type WizardStep } from './rasBatchModel'
import './operatorBatchForm.css'
import { LotName } from '../../shared/lots/lots'

const STEPS: { key: WizardStep; shortLabel: string }[] = [
  { key: 'setup', shortLabel: 'Thiết lập & Dự toán' },
  { key: 'review', shortLabel: 'Xem lại & Gửi duyệt' },
]

function StepNav({ step, onSelect, canJump }: { step: WizardStep; onSelect?: (next: WizardStep) => void; canJump: boolean }) {
  const activeIdx = STEPS.findIndex((s) => s.key === step)
  return (
    <nav className="bf-steps" aria-label="Các bước soạn Lô">
      {STEPS.map((item, idx) => {
        const active = step === item.key
        const done = idx < activeIdx
        const clickable = canJump && !active && done
        return (
          <button key={item.key} type="button" aria-current={active ? 'step' : undefined}
            className={done ? 'is-done' : ''} disabled={!clickable}
            aria-label={`${idx + 1}. ${item.shortLabel}`} onClick={clickable ? () => onSelect?.(item.key) : undefined}>
            <span>{done ? <Check size={15} /> : idx + 1}</span>
            {item.shortLabel}
          </button>
        )
      })}
    </nav>
  )
}

/** Những trang hợp đồng người tạo lô đã kéo tới cuối, theo đúng phiên bản mẫu đang xem. */
interface ContractReadProgress { pages: number[]; total: number; templateVersion: string | null }
const NOTHING_READ: ContractReadProgress = { pages: [], total: 0, templateVersion: null }

function SubmitStep({ batch, onBack }: { batch: BatchResponse; onBack: () => void }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [dialog, setDialog] = useState<'submit' | 'cancel' | null>(null)
  const [previewTab, setPreviewTab] = useState<'investor' | 'contract'>('investor')
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [contractRead, setContractRead] = useState<ContractReadProgress>(NOTHING_READ)
  const docRef = useRef<HTMLDivElement | null>(null)
  const [conflictNote, setConflictNote] = useState<string | null>(null)
  const base = `/api/batches/${encodeURIComponent(batch.batchCode)}`
  const workspace = `/operator/batches/${encodeURIComponent(batch.batchCode)}`
  const payout = useGet<PayoutProfileResponse>(
    '/api/me/payout-account',
    { ownerType: 'Operator' },
    { retry: false },
  )
  const restrictions = useGet<{ restrictionId: number; status: string; reason: string; batchCode: string }[]>(
    '/api/operators/me/restrictions',
    undefined,
    { retry: false },
  )
  const activeRestriction = restrictions.data?.find((r) => r.status === 'Active')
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
  const cancel = useSend<BatchResponse, CancelBatchRequest>('post', `${base}/cancel`, {
    success: 'Đã huỷ Lô.',
    onSuccess: () => navigate(workspace),
    quietError: true,
  })
  const params = useGet<Record<string, number>>('/api/parameters', undefined, { retry: false })
  const tooSmall = fundingLimits(batch.targetCapital, batch.minViableCapital, params.data)?.splittable === false
  const plan = batch.costPlan
  const planReady = !!plan && plan.status === 'Draft' && plan.items.length > 0
  const payoutAccount = payout.data?.account ?? null
  const payoutReady = payoutAccount?.status === 'Active' && payoutAccount?.nameMatchStatus === 'Matched'
  const isV2 = (batch.sourcingTermsVersion ?? 1) === 2
  const st = batch.supplierTerms
  const paysDirect = paysSupplierDirectly(batch)
  const supplierAccount = useSupplierAccount(paysDirect ? batch.batchCode : null)

  // Lô đổi số liệu thì hợp đồng cũng đổi, nên phải đọc và xác nhận lại.
  const contractKey = `${batch.batchCode}-${plan?.versionNo ?? 0}-${st?.termsVersion ?? 0}`
  useEffect(() => {
    setConfirmed(false)
    setContractRead(NOTHING_READ)
  }, [contractKey])

  const onPageRead = (page: number, total: number, templateVersion: string) =>
    setContractRead((prev) => {
      const pages = prev.templateVersion === templateVersion && prev.total === total ? prev.pages : []
      return pages.includes(page) ? prev : { pages: [...pages, page], total, templateVersion }
    })
  const contractDone = contractRead.total > 0 && contractRead.pages.length >= contractRead.total
  const openContract = () => {
    setPreviewTab('contract')
    docRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }

  const checks: FlowStep[] = [
    {
      title: 'Tài khoản nhận tiền (Bên A)',
      sub: payout.isPending
        ? 'Đang kiểm tra…'
        : payoutReady && payoutAccount
          ? `${payoutAccount.bankCode} · ${payoutAccount.accountNo}`
          : 'Chưa khai hoặc chưa khớp tên hộ nuôi',
      state: payout.isPending ? 'todo' : payoutReady ? 'done' : 'bad',
    },
    ...(paysDirect ? [{
      title: 'Tài khoản nhà cung cấp',
      sub: supplierAccount.isPending
        ? 'Đang kiểm tra…'
        : !supplierAccountReady(supplierAccount.data)
          ? 'Chưa khai'
          : supplierAccount.data?.verified ? 'Đã xác minh' : 'Đã khai, Admin xác minh khi duyệt lô',
      state: supplierAccount.isPending ? 'todo' as const : supplierAccountReady(supplierAccount.data) ? 'done' as const : 'bad' as const,
    }] : []),
    {
      title: 'Kế hoạch nuôi RAS',
      sub: `${batch.plannedQuantity} con · ${batch.holdingDays ?? 0} ngày${batch.plannedSupplier ? ` · ${batch.plannedSupplier.legalName}` : ''}`,
      state: 'done',
    },
    {
      title: 'Giá bán sỉ',
      sub:
        batch.offers.length > 0
          ? `${batch.offers.length} khoảng cân${batch.floorPricePerKg ? ` · sàn ${formatVnd(batch.floorPricePerKg)}/kg` : ''}`
          : 'Chưa đủ',
      state: batch.offers.length > 0 ? 'done' : 'bad',
    },
    {
      title: 'Dự toán & mở lô',
      sub: !planReady
        ? 'Cần lưu lại ở bước 1'
        : tooSmall
          ? 'Lô quá nhỏ để chia cho nhiều nhà đầu tư. Quay lại bước 1 để tăng số con.'
        : batch.minViableCapital <= batch.targetCapital
          ? `Tối thiểu ${formatVnd(batch.minViableCapital)} · Tối đa ${formatVnd(batch.targetCapital)}`
          : 'Vui lòng kiểm tra dự toán',
      state: !planReady || tooSmall ? 'bad' : batch.minViableCapital <= batch.targetCapital ? 'done' : 'bad',
    },
  ]
  const ready = checks.every((c) => c.state === 'done')

  const checklistBlock = ready ? (
    <details className="bf-checks-collapse">
      <summary>
        <Check size={15} /> Đủ điều kiện gửi duyệt ({checks.length}/{checks.length})
      </summary>
      <div className="bf-checks-collapse__body">
        <OpFlow steps={checks} />
      </div>
    </details>
  ) : (
    <OpPanel title="Kiểm tra trước khi gửi">
      <OpFlow steps={checks} />
    </OpPanel>
  )

  const submitAside = (
    <OpAside className="bf-summary">
      {contractDone ? (
        <p className="bf-read is-done"><Check size={15} /> Đã xem hết {contractRead.total} trang hợp đồng</p>
      ) : (
        <div className="bf-read">
          <p id="bf-read-hint">
            Đọc hết hợp đồng rồi mới xác nhận được.
            {contractRead.total > 0 && ` Đã xem ${contractRead.pages.length}/${contractRead.total} trang.`}
          </p>
          {previewTab !== 'contract' && (
            <OpBtn full variant="ghost" onClick={openContract}>
              <FileText size={16} /> Đọc hợp đồng
            </OpBtn>
          )}
        </div>
      )}
      <Checkbox checked={confirmed} onChange={setConfirmed} disabled={!ready || !contractDone}
        aria-describedby={contractDone ? undefined : 'bf-read-hint'}>
        Tôi đã đọc hợp đồng, thông tin lô là đúng và đồng ý gửi duyệt. Admin duyệt xong thì không sửa được nữa.
      </Checkbox>

      {batch.canSubmit && (
        <OpBtn full disabled={!ready || !confirmed} onClick={() => setDialog('submit')}>
          <Send size={16} /> Gửi Admin duyệt
        </OpBtn>
      )}
      <OpBtn full variant="ghost" onClick={onBack}>
        <ArrowLeft size={16} /> Quay lại Bước 1
      </OpBtn>
      {batch.canCancel && (
        <OpBtn full variant="danger" onClick={() => setDialog('cancel')}>
          <Ban size={16} /> Huỷ Lô
        </OpBtn>
      )}
    </OpAside>
  )

  return (
    <div className="bf-submit-layout">
      <div ref={docRef} className="bf-submit-doc op-stack">
        <OpTabs
          value={previewTab}
          onChange={setPreviewTab}
          label="Chế độ xem trước trước khi gửi duyệt"
          items={[
            { key: 'investor', label: 'Góc nhìn Nhà đầu tư' },
            { key: 'contract', label: 'Hợp đồng điện tử' },
          ]}
        />
        {previewTab === 'investor' ? (
          <BatchInvestorPreview batch={batch} />
        ) : (
          <BatchContractPreview key={contractKey} batch={batch} onPageRead={onPageRead} />
        )}
      </div>

      <div className="bf-submit-side">
        {conflictNote && <OpNote tone="warn">{conflictNote}</OpNote>}
        {activeRestriction && (
          <OpNote tone="danger">
            Trại đang bị tạm khoá tạo lô mới (<LotName code={activeRestriction.batchCode} />): {activeRestriction.reason}. Lô hiện tại vẫn vận hành bình thường; liên hệ Admin để xem xét mở lại.
          </OpNote>
        )}
        {payout.isSuccess && !payoutReady && (
          <OpNote tone="danger">
            Cần tài khoản ngân hàng nhận tiền khớp tên hộ nuôi trước khi gửi duyệt.{' '}
            <a className="op-link" href="/operator/payout-account">
              Khai tài khoản nhận tiền ngay →
            </a>
          </OpNote>
        )}
        {paysDirect && <SupplierAccountPanel code={batch.batchCode} />}
        {ready ? (
          <>
            {submitAside}
            {checklistBlock}
          </>
        ) : (
          <>
            {checklistBlock}
            {submitAside}
          </>
        )}
      </div>

      {dialog === 'submit' && (
        <OpConfirm
          title="Gửi Lô cho Admin duyệt"
          sub={batch.title}
          confirmLabel="Gửi duyệt"
          pending={submit.isPending}
          error={submit.error}
          onConfirm={() => submit.mutate(isV2
            ? {
                termsVersion: st?.termsVersion ?? null,
                supplierTermsConfirmed: confirmed,
                contractReadVersion: contractRead.templateVersion,
              }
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
          <Field name="reason" label="Lý do huỷ" required>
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
  const createRestrictions = useGet<{ restrictionId: number; status: string; reason: string; batchCode: string }[]>(
    code ? null : '/api/operators/me/restrictions',
    undefined,
    { retry: false },
  )
  const createActiveRestriction = createRestrictions.data?.find((r) => r.status === 'Active')
  const step: WizardStep = !code ? 'setup' : normalizeLegacyBatchStep(params.get('step') ?? params.get('buoc'))
  const go = (next: WizardStep) => {
    if (code) setParams({ step: next }, { replace: true })
  }
  // Bấm góp ý của Admin ở bước nào cũng tới đúng phần cần sửa của bước 1.
  const pendingJump = useRef<string | null>(null)
  const scrollToSection = (anchor: string) => document.getElementById(anchor)?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  const jumpTo = (anchor: string) => {
    if (step === 'setup') return scrollToSection(anchor)
    pendingJump.current = anchor
    go('setup')
  }
  useEffect(() => {
    if (pendingJump.current) scrollToSection(pendingJump.current)
    else window.scrollTo({ top: 0 })
    pendingJump.current = null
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
        <div className="bf-header">{heading}<StepNav step={step} canJump={false} /></div>
        {createActiveRestriction && (
          <OpNote tone="danger">
            Trại đang bị tạm khoá tạo lô mới (<LotName code={createActiveRestriction.batchCode} />): {createActiveRestriction.reason}. Lô đang chạy vẫn vận hành bình thường; liên hệ Admin để xem xét mở lại.
          </OpNote>
        )}
        <BatchTermsForm
          batch={null}
          operatorName={op?.legalName ?? null}
          onSaved={(saved) =>
            navigate(`/operator/batches/${encodeURIComponent(saved.batchCode)}/edit?step=review`, {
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

  const onSetup = step === 'setup'
  return (
    <div className="bf-page">
      <div className="bf-header">{heading}<StepNav step={step} canJump onSelect={go} /></div>
      <BatchReviewFeedback issues={b.reviewIssues} reason={b.rejectionReason} lead="Admin yêu cầu sửa" onJump={jumpTo} />
      {/* Giữ form Bước 1 trong cây khi sang Bước 2 để không mất số đang chỉnh dở nếu quay lại. */}
      <div hidden={!onSetup}>
        <BatchTermsForm
          key={`${b.batchCode}-${b.costPlan?.versionNo ?? 0}`}
          batch={b}
          operatorName={b.executor?.legalName ?? op?.legalName ?? null}
          onSaved={() => go('review')}
        />
      </div>
      {step === 'review' && (
        <SubmitStep
          batch={b}
          onBack={() => go('setup')}
        />
      )}
    </div>
  )
}
