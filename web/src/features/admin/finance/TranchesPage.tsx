/* /admin/tranches — Trả tiền cua cho nhà cung cấp (tab supplier, SupplierPayoutsTab) và duyệt giải ngân theo mốc cho hộ nuôi
   (GET /api/admin/tranches?q=&status=&page=): duyệt, yêu cầu giải trình trong 72 giờ, dừng chi, hoặc kết luận mốc giữa vụ bị vướng
   (máy chủ trả `conclusion` khi không còn ai khác gỡ được).
   Duyệt thì máy chủ kiểm tra lại điều kiện mốc và lập lệnh chi; tiền chỉ đi khi lệnh chi được gửi ở /admin/finance. */
import { useState } from 'react'
import { Ban, CheckCircle2, Gavel, MessageCircleQuestion } from '../../../shared/ui/icons'
import type { SupplierPayoutPage, TrancheDecisionRequest } from '../../../shared/api/api.gen'
import {
  Field, Money, OpBadge, OpBtn, OpConfirm, OpDl, OpFacts, OpFlow, OpHeading, OpModal, OpNote, OpPanel, OpTable, OpTabs, Pager, QueryView, RadioCards,
  SearchBox, StatusBadge, TextArea, formatDate, formatDateTime, formatVnd, label, openFile, plainText, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { Cell, isPast } from '../quality/shared'
import SupplierPayoutsTab from './SupplierPayoutsTab'
import { BANK_POLL_MS, awaitingBank, canSend, type DisbursementTranche, type DisbursementTranchePage, type TrancheHistoryStep } from './financeModel'
import { LotName } from '../../../shared/lots/lots'

type Tab = 'pending' | 'Released' | 'Blocked' | 'Planned' | 'Stopped'
type Decision = 'release' | 'need-explanation' | 'block'
type Action = Decision | 'conclude' | 'history'

const EMPTY: Record<Tab, string> = {
  pending: 'Không có mốc giải ngân nào chờ duyệt',
  Released: 'Chưa có mốc nào được giải ngân',
  Blocked: 'Không có mốc nào bị dừng chi',
  Planned: 'Không có mốc nào đang chờ người nuôi xin',
  Stopped: 'Không có mốc nào đã dừng hẳn',
}

const ACTIONS: Record<Decision, { title: string; confirm: string; variant: 'primary' | 'danger'; done: string; field?: string; effect: string }> = {
  release: { title: 'Duyệt giải ngân', confirm: 'Duyệt giải ngân', variant: 'primary', done: 'Đã duyệt giải ngân và lập lệnh chi.', effect: 'Lệnh chi được lập. Tiền chỉ đi khi bạn gửi lệnh chi.' },
  'need-explanation': { title: 'Yêu cầu giải trình', confirm: 'Gửi yêu cầu', variant: 'primary', done: 'Đã yêu cầu người nuôi giải trình.', field: 'Cần giải trình điều gì', effect: 'Người nuôi có 72 giờ để bổ sung rồi xin lại.' },
  block: { title: 'Dừng chi', confirm: 'Dừng chi', variant: 'danger', done: 'Đã dừng chi mốc giải ngân.', field: 'Lý do dừng chi', effect: 'Người nuôi không xin lại được mốc này.' },
}

const STEPS: Record<string, string> = {
  request: 'Hộ nuôi gửi yêu cầu', need_explanation: 'Yêu cầu giải trình', resubmit_explanation: 'Hộ nuôi giải trình',
  explanation_expired: 'Quá hạn giải trình', block: 'Dừng chi', release: 'Duyệt giải ngân',
}

const stepName = (s: TrancheHistoryStep) =>
  s.action === 'conclude' ? (s.accepted ? 'Kết luận đủ căn cứ' : 'Kết luận dừng hẳn') : STEPS[s.action] ?? s.action

function HistorySteps({ steps }: { steps: TrancheHistoryStep[] }) {
  return (
    <OpFlow steps={steps.map((s) => ({
      title: stepName(s),
      sub: (
        <>
          {[formatDateTime(s.at), s.byName].filter(Boolean).join(' · ')}
          {s.reason && <><br />{s.reason}</>}
          {s.fileUrl && <><br /><OpBtn sm type="button" variant="ghost" onClick={() => void openFile(s.fileUrl!)}>Xem tệp chứng cứ</OpBtn></>}
        </>
      ),
      state: s.action === 'block' || s.action === 'explanation_expired' || (s.action === 'conclude' && !s.accepted) ? 'bad' : 'done',
    }))} />
  )
}

/** Thông tin của mốc mà người quyết định cần đọc, dùng chung cho hộp duyệt và hộp kết luận. */
function TrancheFacts({ tranche }: { tranche: DisbursementTranche }) {
  return (
    <>
      <OpDl items={[
        { label: 'Điều kiện mở mốc', value: tranche.unlockCondition },
        ...(tranche.stockedAt ? [{ label: 'Bắt đầu lưu nuôi (T0)', value: formatDateTime(tranche.stockedAt) }] : []),
        ...(tranche.midCycleEligibleAt ? [{ label: 'Mở mốc giữa vụ từ', value: formatDateTime(tranche.midCycleEligibleAt) }] : []),
        // Hồ sơ chốt lúc gửi: duyệt đọc đúng bộ này, không tính lại nhật ký hay ảnh theo ngày duyệt.
        ...(tranche.dossier ? [{
          label: 'Hồ sơ lúc gửi',
          value: `${formatDateTime(tranche.dossier.submittedAt)} · Nhật ký ${formatDate(tranche.dossier.journalFrom)} – ${formatDate(tranche.dossier.journalTo)} · Ảnh ${tranche.dossier.boxCount} hộp${tranche.dossier.source === 'Reconstructed' ? ' · dựng lại từ giờ gửi gốc' : ''}`,
        }] : []),
        ...(tranche.m1InstructionStatus ? [{ label: 'Trạng thái lệnh chi M1', value: tranche.m1InstructionStatus }] : []),
        ...((tranche.overduePayableVnd ?? 0) > 0 ? [{ label: 'Công nợ quá hạn', value: `${formatVnd(tranche.overduePayableVnd ?? 0)} (${tranche.overduePayableCount ?? 0} phiếu)${tranche.hasPendingPayableProof ? ' · Có chứng từ chờ xác minh' : ''}` }] : []),
        ...(tranche.explanationNote ? [{ label: 'Phản hồi giải trình', value: `${tranche.explanationNote}${tranche.explanationSubmittedAt ? ` (${formatDateTime(tranche.explanationSubmittedAt)})` : ''}` }] : []),
        { label: 'Số tiền của mốc', value: formatVnd(amountOf(tranche)), total: true },
        ...(tranche.receiptSummary ? [
          {
            label: 'Đầu vào & Ảnh thả',
            value: `Đạt ${tranche.receiptSummary.acceptedCount}/${tranche.receiptSummary.fundedQuantity} con · Ảnh thả ${tranche.receiptSummary.stockPhotoCount} · Ngoại lệ duyệt ${tranche.receiptSummary.approvedExceptionCount}${tranche.receiptSummary.pendingExceptionCount ? ` (chờ ${tranche.receiptSummary.pendingExceptionCount})` : ''}`,
          },
          {
            label: tranche.paysSupplierDirectly ? 'Phần vận hành' : 'Công nợ vựa & Phần vận hành',
            value: `${tranche.paysSupplierDirectly ? '' : `Nợ vựa ${formatVnd(tranche.receiptSummary.supplierPayablesTotalVnd)} · Vận hành `}${formatVnd(tranche.receiptSummary.opsPartVnd)}`,
          },
          ...((tranche.receiptSummary.seedBudgetVnd ?? 0) > 0 ? [{
            label: 'Ngân sách đầu vào & tự bù',
            value: `Ngân sách ${formatVnd(tranche.receiptSummary.seedBudgetVnd ?? 0)} · Tự bù vượt ${formatVnd(tranche.receiptSummary.operatorOverageVnd ?? 0)} · Vận hành bảo toàn ${formatVnd(tranche.receiptSummary.plannedRemainingAfterSeedVnd ?? tranche.receiptSummary.opsPartVnd)}`,
          }] : []),
        ] : []),
      ]} />
      {tranche.paysSupplierDirectly && tranche.milestoneKind === 'Receipt' && (
        <OpNote tone="info">Số tiền này là thức ăn, điện nước cho hộ nuôi. Tiền cua trả ở mục Trả nhà cung cấp.</OpNote>
      )}
      {!tranche.paysSupplierDirectly && tranche.receiptSummary && tranche.receiptSummary.supplierPayables.length > 0 && (
        <OpNote tone="info">
          Giải ngân đợt này chuyển về <b>tài khoản hộ nuôi</b> (hộ nuôi tự trả nhà cung cấp):{' '}
          {tranche.receiptSummary.supplierPayables.map((sp) => `${sp.supplierName}: còn nợ ${formatVnd(sp.remainingVnd)}`).join(' · ')}.
        </OpNote>
      )}
    </>
  )
}

function DecisionDialog({ tranche, action, onClose }: { tranche: DisbursementTranche; action: Decision; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const spec = ACTIONS[action]
  const base = `/api/admin/tranches/${tranche.trancheId}`
  const options = { quietError: true, success: spec.done, onSuccess: onClose }
  const release = useSend<DisbursementTranche, void>('post', `${base}/release`, options)
  const decide = useSend<DisbursementTranche, TrancheDecisionRequest>('post', `${base}/${action}`, options)
  const text = reason.trim()
  // Mốc từng bị vướng rồi được kết luận đủ căn cứ: người duyệt đọc lại căn cứ và tệp trước khi chi.
  const accepted = tranche.history?.filter((s) => s.action === 'conclude' && s.accepted).slice(-1)

  return (
    <OpConfirm
      wide
      title={`${spec.title} · mốc ${tranche.trancheNo}`}
      sub={<><LotName code={tranche.batchCode} /> · {tranche.operatorName}</>}
      confirmLabel={spec.confirm}
      variant={spec.variant}
      pending={release.isPending || decide.isPending}
      error={release.error ?? decide.error}
      disabled={!!spec.field && (text.length < 5 || text.length > 300)}
      onClose={onClose}
      onConfirm={() => (spec.field ? decide.mutate({ reason: text }) : release.mutate())}
    >
      <TrancheFacts tranche={tranche} />
      {!!accepted?.length && <HistorySteps steps={accepted} />}
      {spec.field && (
        <Field label={spec.field} required hint="Từ 5 ký tự.">
          <TextArea rows={3} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
        </Field>
      )}
      <OpNote tone={action === 'block' ? 'danger' : 'info'}>
        {spec.effect}{action === 'block' && tranche.milestoneKind === 'MidCycle' && ' Đối soát xong thì kết luận ở mục Bị dừng chi, Lô mới quyết toán được.'}
      </OpNote>
    </OpConfirm>
  )
}

/** Kết luận một mốc giữa vụ bị vướng. Đủ căn cứ thì mốc về hàng chờ duyệt, không tự chi; dừng hẳn thì không mở lại. */
function ConcludeDialog({ tranche, onClose }: { tranche: DisbursementTranche; onClose: () => void }) {
  const { issues, cannotAccept, evidenceRequired } = tranche.conclusion!
  const [verdict, setVerdict] = useState<'accept' | 'stop' | null>(null)
  const [reason, setReason] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const conclude = useSend<DisbursementTranche, { accepted: boolean; reason: string; file: File | null }>('post', `/api/admin/tranches/${tranche.trancheId}/conclude`, {
    form: true, quietError: true, onSuccess: onClose,
    success: (t) => (t.status === 'Stopped' ? 'Đã kết luận dừng hẳn mốc giải ngân.'
      : t.status === 'Released' ? 'Đã kết luận đủ căn cứ. Gửi lại được lệnh chi của mốc này.'
        : 'Đã kết luận đủ căn cứ. Mốc trở lại hàng chờ duyệt.'),
  })
  const text = reason.trim()
  const needFile = verdict === 'accept' && evidenceRequired

  return (
    <OpConfirm
      wide
      title={`Kết luận · mốc ${tranche.trancheNo}`}
      sub={<><LotName code={tranche.batchCode} /> · {tranche.operatorName}</>}
      confirmLabel="Kết luận"
      variant={verdict === 'stop' ? 'danger' : 'primary'}
      pending={conclude.isPending}
      error={conclude.error}
      disabled={!verdict || text.length < 5 || text.length > 300 || (needFile && !file)}
      onClose={onClose}
      onConfirm={() => conclude.mutate({ accepted: verdict === 'accept', reason: text, file })}
    >
      {issues.length > 0 && (
        <OpNote tone="warn"><b>Hồ sơ còn vướng</b>{issues.map((issue) => <div key={issue}>{plainText(issue)}</div>)}</OpNote>
      )}
      <TrancheFacts tranche={tranche} />
      {!!tranche.history?.length && <HistorySteps steps={tranche.history} />}
      <RadioCards value={verdict} onChange={setVerdict} options={[
        {
          value: 'accept', label: 'Đủ căn cứ, xét chi theo hồ sơ', disabled: !!cannotAccept,
          hint: cannotAccept ? plainText(cannotAccept)
            : tranche.status === 'Released' ? 'Giữ lệnh chi đã lập, gửi được ngay sau khi kết luận.' : 'Mốc về hàng chờ duyệt. Chưa có lệnh chi cho tới khi bấm Duyệt.',
        },
        { value: 'stop', label: 'Không đạt, dừng hẳn mốc này', hint: 'Không mở lại được. Tiền của mốc ở lại Lô, không chuyển cho hộ nuôi.' },
      ]} />
      <Field label="Căn cứ kết luận" required hint="Từ 5 ký tự. Hộ nuôi đọc được nội dung này.">
        <TextArea rows={3} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field label="Tệp chứng cứ (ảnh hoặc PDF)" required={needFile} hint={needFile ? 'Hồ sơ còn chỗ vướng nên cần tệp đối soát.' : undefined}>
        <input type="file" accept="image/*,application/pdf" aria-label="Tệp chứng cứ" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
      </Field>
    </OpConfirm>
  )
}

/** Dòng phụ ở cột tiến trình: hạn giải trình, chỗ đang vướng, hoặc vì sao mốc chưa mở hay bị dừng. */
const progressNote = (t: DisbursementTranche) => {
  if (t.status === 'NeedsExplanation') return t.explanationDeadline ? `Hạn giải trình ${formatDateTime(t.explanationDeadline)}` : undefined
  const why = t.status === 'Requested' || t.status === 'Released' ? t.conclusion?.issues[0] ?? t.conclusion?.cannotAccept : t.blockedReason
  return why ? plainText(why) : undefined
}

const amountOf = (t: DisbursementTranche) => (t.paysSupplierDirectly ? t.operatorAmount ?? t.plannedAmount : t.plannedAmount)

export default function TranchesPage() {
  const filters = useUrlFilters()
  const onSupplier = filters.get('tab') === 'supplier'
  const tab: Tab = filters.get('tab') in EMPTY ? filters.get('tab') as Tab : 'pending'
  const q = filters.get('q')
  const [target, setTarget] = useState<{ tranche: DisbursementTranche; action: Action } | null>(null)
  // Không gửi status thì máy chủ trả các mốc đang chờ xử lý: đã xin giải ngân và cần giải trình.
  const tranches = useGet<DisbursementTranchePage>(onSupplier ? null : '/api/admin/tranches', { q, status: tab === 'pending' ? undefined : tab, page: filters.page, pageSize: 20 }, {
    refetchInterval: (query) => (query.state.data?.items.some((t) => awaitingBank(t.instructionStatus)) ? BANK_POLL_MS : false),
  })

  const supplierWaiting = useGet<SupplierPayoutPage>('/api/admin/supplier-payouts', { pageSize: 1 })
  const summary = tranches.data?.summary
  const waiting = summary && summary.requestedCount + summary.explanationCount + summary.concludeCount

  return (
    <>
      <OpHeading eyebrow="Tiền" title="Duyệt giải ngân" />
      <OpTabs
        value={onSupplier ? 'supplier' : tab}
        onChange={(key) => filters.set({ tab: key === 'pending' ? null : key, view: null })}
        items={[
          { key: 'supplier', label: 'Trả nhà cung cấp', count: supplierWaiting.data?.waitingCount },
          { key: 'pending', label: 'Chờ xử lý', count: waiting },
          { key: 'Released', label: 'Đã giải ngân' },
          { key: 'Blocked', label: 'Bị dừng chi' },
          { key: 'Planned', label: 'Chưa tới mốc' },
          { key: 'Stopped', label: 'Đã dừng hẳn' },
        ]}
      />
      {onSupplier ? <SupplierPayoutsTab /> : <>
      {tab === 'pending' && summary && !!waiting && (
        <OpFacts items={[
          { label: 'Chờ duyệt', value: summary.requestedCount, tone: summary.requestedCount ? 'warn' : undefined },
          { label: 'Tiền chờ duyệt', value: formatVnd(summary.requestedAmount) },
          { label: 'Chờ giải trình', value: summary.explanationCount },
          { label: 'Chờ kết luận', value: summary.concludeCount, tone: summary.concludeCount ? 'warn' : undefined },
        ]} />
      )}
      <div className="op-toolbar">
        <SearchBox label="Tìm mốc giải ngân" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
      </div>
      <QueryView query={tranches}>
        {(page) => (
          <OpPanel>
            <OpTable
              rows={page.items}
              rowKey={(t) => t.trancheId}
              empty={q ? 'Không có mốc giải ngân nào khớp' : EMPTY[tab]}
              columns={[
                { key: 'batch', header: 'Lô', cell: (t) => <Cell main={<b><LotName code={t.batchCode} bare /></b>} sub={t.operatorName} /> },
                {
                  key: 'no',
                  header: 'Mốc',
                  cell: (t) => (
                    <Cell
                      main={`Mốc ${t.trancheNo}`}
                      sub={
                        t.receiptSummary
                          ? `${t.unlockCondition} · Đạt ${t.receiptSummary.acceptedCount}/${t.receiptSummary.fundedQuantity} con (ảnh ${t.receiptSummary.stockPhotoCount}, ngoại lệ ${t.receiptSummary.approvedExceptionCount})${t.paysSupplierDirectly ? '' : ` · Nợ vựa ${formatVnd(t.receiptSummary.supplierPayablesTotalVnd)}`}`
                          : t.unlockCondition
                      }
                    />
                  ),
                },
                { key: 'amount', header: 'Số tiền', num: true, cell: (t) => <Money value={amountOf(t)} /> },
                {
                  key: 'progress', header: 'Tiến trình',
                  cell: (t) => (
                    <Cell
                      main={t.releasedAt ? `Giải ngân ${formatDateTime(t.releasedAt)}` : t.requestedAt ? `Xin ${formatDateTime(t.requestedAt)}` : `Dự kiến ${formatDate(t.plannedDate) || 'chưa có'}`}
                      sub={progressNote(t)}
                    />
                  ),
                },
                {
                  key: 'status', header: 'Trạng thái',
                  cell: (t) => (
                    <Cell
                      main={
                        <span className="op-inline">
                          {t.status === 'Planned' && t.conclusion ? <OpBadge tone="warn">Hộ nuôi chưa gửi</OpBadge> : <StatusBadge kind="tranche" value={t.status} />}
                          {t.status === 'NeedsExplanation' && isPast(t.explanationDeadline) && <OpBadge tone="danger">Quá hạn</OpBadge>}
                        </span>
                      }
                      sub={t.instructionStatus ? `Lệnh chi ${label('instruction', t.instructionStatus).toLowerCase()}` : undefined}
                    />
                  ),
                },
                {
                  key: 'actions', header: '',
                  cell: (t) => (
                    <span className="op-inline">
                      {t.conclusion && <OpBtn sm onClick={() => setTarget({ tranche: t, action: 'conclude' })}><Gavel size={15} /> Kết luận</OpBtn>}
                      {t.status === 'Requested' && (
                        <>
                          {!t.conclusion && <OpBtn sm onClick={() => setTarget({ tranche: t, action: 'release' })}><CheckCircle2 size={15} /> Duyệt</OpBtn>}
                          <OpBtn sm variant="ghost" onClick={() => setTarget({ tranche: t, action: 'need-explanation' })}><MessageCircleQuestion size={15} /> Giải trình</OpBtn>
                        </>
                      )}
                      {!t.conclusion && (t.status === 'Requested' || t.status === 'NeedsExplanation') && (
                        <OpBtn sm variant="danger" onClick={() => setTarget({ tranche: t, action: 'block' })}><Ban size={15} /> Dừng chi</OpBtn>
                      )}
                      {!t.conclusion && t.status === 'Released' && t.instructionStatus && canSend(t.instructionStatus) && (
                        <a className="rd-btn rd-btn--primary rd-btn--sm" href={`/admin/finance?type=Disbursement&batch=${encodeURIComponent(t.batchCode)}`}>Gửi lệnh chi</a>
                      )}
                      {!t.conclusion && ['Released', 'Blocked', 'Stopped'].includes(t.status) && !!t.history?.length && (
                        <OpBtn sm variant="ghost" onClick={() => setTarget({ tranche: t, action: 'history' })}>Lịch sử</OpBtn>
                      )}
                    </span>
                  ),
                },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
          </OpPanel>
        )}
      </QueryView>
      </>}
      {target && (target.action === 'conclude' ? <ConcludeDialog tranche={target.tranche} onClose={() => setTarget(null)} />
        : target.action === 'history' ? (
          <OpModal wide title={`Lịch sử · mốc ${target.tranche.trancheNo}`} sub={<><LotName code={target.tranche.batchCode} /> · {target.tranche.operatorName}</>} onClose={() => setTarget(null)}>
            <HistorySteps steps={target.tranche.history ?? []} />
          </OpModal>
        )
          : <DecisionDialog tranche={target.tranche} action={target.action} onClose={() => setTarget(null)} />)}
    </>
  )
}
