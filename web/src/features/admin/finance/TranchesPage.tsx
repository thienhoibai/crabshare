/* /admin/tranches — Trả tiền cua cho nhà cung cấp (tab supplier, SupplierPayoutsTab) và duyệt giải ngân theo mốc cho hộ nuôi (GET /api/admin/tranches?q=&status=&page=): duyệt, yêu cầu giải trình trong 72 giờ, hoặc dừng chi.
   Duyệt thì máy chủ kiểm tra lại điều kiện mốc và lập lệnh chi; tiền chỉ đi khi lệnh chi được gửi ở /admin/finance. */
import { useState } from 'react'
import { Ban, CheckCircle2, MessageCircleQuestion } from '../../../shared/ui/icons'
import type { SupplierPayoutPage, TrancheDecisionRequest } from '../../../shared/api/api.gen'
import {
  Field, Money, OpBadge, OpBtn, OpConfirm, OpDl, OpFacts, OpHeading, OpNote, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, StatusBadge,
  TextArea, formatDate, formatDateTime, formatVnd, label, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { Cell, isPast } from '../quality/shared'
import SupplierPayoutsTab from './SupplierPayoutsTab'
import { BANK_POLL_MS, awaitingBank, canSend, type DisbursementTranche, type DisbursementTranchePage } from './financeModel'
import { LotName } from '../../../shared/lots/lots'

type Tab = 'pending' | 'Released' | 'Blocked' | 'Planned' | 'Stopped'
type Action = 'release' | 'need-explanation' | 'block'

const EMPTY: Record<Tab, string> = {
  pending: 'Không có mốc giải ngân nào chờ duyệt',
  Released: 'Chưa có mốc nào được giải ngân',
  Blocked: 'Không có mốc nào bị dừng chi',
  Planned: 'Không có mốc nào đang chờ người nuôi xin',
  Stopped: 'Không có mốc nào dừng do thanh lý sớm',
}

const ACTIONS: Record<Action, { title: string; confirm: string; variant: 'primary' | 'danger'; done: string; field?: string; effect: string }> = {
  release: { title: 'Duyệt giải ngân', confirm: 'Duyệt giải ngân', variant: 'primary', done: 'Đã duyệt giải ngân và lập lệnh chi.', effect: 'Lệnh chi được lập. Tiền chỉ đi khi bạn gửi lệnh chi.' },
  'need-explanation': { title: 'Yêu cầu giải trình', confirm: 'Gửi yêu cầu', variant: 'primary', done: 'Đã yêu cầu người nuôi giải trình.', field: 'Cần giải trình điều gì', effect: 'Người nuôi có 72 giờ để bổ sung rồi xin lại.' },
  block: { title: 'Dừng chi', confirm: 'Dừng chi', variant: 'danger', done: 'Đã dừng chi mốc giải ngân.', field: 'Lý do dừng chi', effect: 'Người nuôi không xin lại được mốc này.' },
}

function DecisionDialog({ tranche, action, onClose }: { tranche: DisbursementTranche; action: Action; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const spec = ACTIONS[action]
  const base = `/api/admin/tranches/${tranche.trancheId}`
  const options = { quietError: true, success: spec.done, onSuccess: onClose }
  const release = useSend<DisbursementTranche, void>('post', `${base}/release`, options)
  const decide = useSend<DisbursementTranche, TrancheDecisionRequest>('post', `${base}/${action}`, options)
  const text = reason.trim()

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
      {spec.field && (
        <Field name="reason" label={spec.field} required hint="Từ 5 ký tự.">
          <TextArea rows={3} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
        </Field>
      )}
      <OpNote tone={action === 'block' ? 'danger' : 'info'}>{spec.effect}</OpNote>
    </OpConfirm>
  )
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

  return (
    <>
      <OpHeading eyebrow="Tiền" title="Duyệt giải ngân" />
      <OpTabs
        value={onSupplier ? 'supplier' : tab}
        onChange={(key) => filters.set({ tab: key === 'pending' ? null : key, view: null })}
        items={[
          { key: 'supplier', label: 'Trả nhà cung cấp', count: supplierWaiting.data?.waitingCount },
          { key: 'pending', label: 'Chờ xử lý', count: summary && summary.requestedCount + summary.explanationCount },
          { key: 'Released', label: 'Đã giải ngân' },
          { key: 'Blocked', label: 'Bị dừng chi' },
          { key: 'Planned', label: 'Chưa tới mốc' },
          { key: 'Stopped', label: 'Dừng do thanh lý' },
        ]}
      />
      {onSupplier ? <SupplierPayoutsTab /> : <>
      {tab === 'pending' && summary && summary.requestedCount + summary.explanationCount > 0 && (
        <OpFacts items={[
          { label: 'Chờ duyệt', value: summary.requestedCount, tone: summary.requestedCount ? 'warn' : undefined },
          { label: 'Tiền chờ duyệt', value: formatVnd(summary.requestedAmount) },
          { label: 'Chờ giải trình', value: summary.explanationCount },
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
                      sub={t.status === 'NeedsExplanation' && t.explanationDeadline ? `Hạn giải trình ${formatDateTime(t.explanationDeadline)}` : t.status === 'Planned' ? t.blockedReason : undefined}
                    />
                  ),
                },
                {
                  key: 'status', header: 'Trạng thái',
                  cell: (t) => (
                    <Cell
                      main={
                        <span className="op-inline">
                          <StatusBadge kind="tranche" value={t.status} />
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
                      {t.status === 'Requested' && (
                        <>
                          <OpBtn sm onClick={() => setTarget({ tranche: t, action: 'release' })}><CheckCircle2 size={15} /> Duyệt</OpBtn>
                          <OpBtn sm variant="ghost" onClick={() => setTarget({ tranche: t, action: 'need-explanation' })}><MessageCircleQuestion size={15} /> Giải trình</OpBtn>
                        </>
                      )}
                      {(t.status === 'Requested' || t.status === 'NeedsExplanation') && (
                        <OpBtn sm variant="danger" onClick={() => setTarget({ tranche: t, action: 'block' })}><Ban size={15} /> Dừng chi</OpBtn>
                      )}
                      {t.status === 'Released' && t.instructionStatus && canSend(t.instructionStatus) && (
                        <a className="rd-btn rd-btn--primary rd-btn--sm" href={`/admin/finance?type=Disbursement&batch=${encodeURIComponent(t.batchCode)}`}>Gửi lệnh chi</a>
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
      {target && <DecisionDialog tranche={target.tranche} action={target.action} onClose={() => setTarget(null)} />}
    </>
  )
}
