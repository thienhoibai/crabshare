import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { OpBadge, OpBtn, OpNote, OpPanel, OpTable, errorMessage, formatDateTime, formatVnd, http, useGet } from '../../shared/ui/console'
import { shortCode } from '../../shared/lib/shortCode'

interface CaseSummary {
  batchCode: string
  poNo: string
  procurementCaseStatus: string | null
  procurementCaseAt: string | null
  procurementReviewDueAt: string | null
  procurementEscalatedAt: string | null
  procurementCaseOwnerId: number | null
  procurementBlockedReason: string | null
  procurementRequest: string | null
  initialDeliveryDueAt: string | null
  extensionLimitAt: string | null
  caseVersion: number
  supplierChangedAt: string | null
  extensionApprovedAt: string | null
  farmRestricted: boolean
  waitingFor: string
}

interface TermsHistoryItem {
  termsVersionNo: number
  supplierName: string
  unitPrice: number
  creditDays: number
  replacementWindowHours: number
  priceValidUntil: string | null
  reason: string | null
  effectiveAt: string
  isActive: boolean
}

interface RefundObligationRow {
  obligationKind: string
  sourceRecordId: number
  beneficiaryUserId: number
  collectedA: number
  refundedConfirmedB: number
  inFlightC: number
  remainingToReceive: number
  canCreateMore: number
  hasVerifiedPayoutAccount: boolean
}

interface ReconPreview {
  reconciliationVersion: number
  canApproveRefunds: boolean
  totalCollectedA: number
  totalRefundedB: number
  totalInFlightC: number
  totalCanCreateMore: number
  obligations: RefundObligationRow[]
  blockers: string[]
}

interface CaseDetail {
  summary: CaseSummary
  termsHistory: TermsHistoryItem[]
  reconciliationPreview: ReconPreview | null
}

interface RequestInfo {
  Kind: string
  Reason: string
  SupplierId?: number
  EvidenceId?: number
  PricePerKg?: number
  ValidUntil?: string
  Extend?: boolean
}

function CaseCard({ row, refresh }: { row: CaseSummary; refresh: () => void }) {
  const [action, setAction] = useState('')
  const [faultCategory, setFaultCategory] = useState('SupplierFault')
  const detail = useGet<CaseDetail>('/api/admin/procurement-cases/' + encodeURIComponent(row.poNo))
  const request: RequestInfo | null = row.procurementRequest ? JSON.parse(row.procurementRequest) : null
  const recon = detail.data?.reconciliationPreview ?? null
  const history = detail.data?.termsHistory ?? []

  const save = useMutation({
    mutationFn: (data: FormData) => {
      const url = '/api/admin/procurement-cases/' + encodeURIComponent(row.poNo) + (action === 'Refund' ? '/reconcile' : '/decisions')
      const idemKey = `adm-${row.poNo}-${row.caseVersion}-${action}-${Date.now()}`
      return http.post(url, {
        action,
        reason: String(data.get('reason') ?? ''),
        evidenceId: Number(data.get('evidence')) || null,
        faultCategory: action === 'RecordObjectiveCause' ? faultCategory : null,
        expectedReconciliationVersion: action === 'Refund' ? recon?.reconciliationVersion ?? null : null,
        version: row.caseVersion,
        idempotencyKey: idemKey,
      }, { headers: { 'Idempotency-Key': idemKey } })
    },
    onSuccess: () => {
      setAction('')
      void detail.refetch()
      refresh()
    },
  })

  function send(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    save.mutate(new FormData(e.currentTarget))
  }

  return (
    <OpPanel title={`Hồ sơ mua nguồn · ${shortCode(row.poNo)}`} subtitle={row.initialDeliveryDueAt ? `Hạn giao lần đầu ${formatDateTime(row.initialDeliveryDueAt)}` : undefined}>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginBottom: 10 }}>
        {row.procurementCaseStatus && <OpBadge tone="warn">{row.procurementCaseStatus}</OpBadge>}
        {row.procurementEscalatedAt && <OpBadge tone="danger">Đã chuyển cấp SLA</OpBadge>}
        {row.farmRestricted && <OpBadge tone="danger">Trại đang tạm khoá tạo lô</OpBadge>}
        {row.extensionApprovedAt && <OpBadge tone="info">Đã gia hạn 1/1</OpBadge>}
        {row.supplierChangedAt && <OpBadge tone="info">Đã thay vựa 1/1</OpBadge>}
      </div>

      {row.procurementReviewDueAt && (
        <p><small className="rd-muted">Hạn xử lý Admin: {formatDateTime(row.procurementReviewDueAt)}</small></p>
      )}
      {row.procurementBlockedReason && <OpNote tone="warn">{row.procurementBlockedReason}</OpNote>}

      {request && (
        <OpNote tone="info">
          <b>Đề nghị ({request.Kind}):</b> {request.Reason}
          {request.SupplierId && (
            <>
              {' '}· Vựa #{request.SupplierId} · {request.PricePerKg ? formatVnd(request.PricePerKg) + '/kg' : '—'} · giữ giá tới {request.ValidUntil}{' '}
              {request.EvidenceId && (
                <a className="op-link" href={'/api/batches/' + encodeURIComponent(row.batchCode) + '/supplier-agreement-proof/' + request.EvidenceId + '/file'}>
                  Chứng từ
                </a>
              )}
            </>
          )}
          {request.Extend && ' · Kèm gia hạn D10'}
        </OpNote>
      )}

      {history.length > 0 && (
        <div style={{ marginTop: 10 }}>
          <OpTable
            rows={history}
            rowKey={(h) => `${h.termsVersionNo}`}
            columns={[
              { key: 'ver', header: 'Phiên bản', cell: (h) => `v${h.termsVersionNo}${h.isActive ? ' (hiệu lực)' : ' (cũ)'}` },
              { key: 'sup', header: 'Nhà cung cấp', cell: (h) => h.supplierName },
              { key: 'price', header: 'Đơn giá', num: true, cell: (h) => `${formatVnd(h.unitPrice)}/kg` },
              { key: 'credit', header: 'Công nợ', cell: (h) => `${h.creditDays} ngày` },
              { key: 'valid', header: 'Hạn giá', cell: (h) => h.priceValidUntil ?? '—' },
            ]}
          />
        </div>
      )}

      {recon && (
        <div style={{ marginTop: 10 }}>
          <h5>Đối soát vốn & cọc (v{recon.reconciliationVersion})</h5>
          {recon.blockers.length > 0 && <OpNote tone="danger">{recon.blockers.join(' ')}</OpNote>}
          {recon.obligations.length > 0 && (
            <OpTable
              rows={recon.obligations}
              rowKey={(o) => `${o.obligationKind}-${o.sourceRecordId}`}
              columns={[
                { key: 'src', header: 'Nguồn', cell: (o) => `${o.obligationKind} #${o.sourceRecordId}` },
                { key: 'a', header: 'Thực thu (A)', num: true, cell: (o) => formatVnd(o.collectedA) },
                { key: 'b', header: 'Đã hoàn (B)', num: true, cell: (o) => formatVnd(o.refundedConfirmedB) },
                { key: 'c', header: 'Đang chờ (C)', num: true, cell: (o) => formatVnd(o.inFlightC) },
                { key: 'add', header: 'Lập thêm (A-B-C)', num: true, cell: (o) => <b>{formatVnd(o.canCreateMore)}</b> },
              ]}
            />
          )}
        </div>
      )}

      <form onSubmit={send} style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'end', marginTop: 12 }}>
        <label>
          Quyết định{' '}
          <select value={action} onChange={(e) => setAction(e.target.value)} required>
            <option value="">Chọn xử lý</option>
            {request && request.Kind !== 'UnableToSource' && request.Kind !== 'ScheduleSupport' && <option value="Approve">Duyệt đề nghị</option>}
            {request && <option value="Reject">Từ chối đề nghị</option>}
            {row.procurementCaseStatus === 'VerifyArrival' && <option value="VerifyArrival">Xác minh hàng tới khi QC vắng</option>}
            {row.procurementCaseStatus !== 'Closed' && <option value="Reconcile">Chuyển đối soát</option>}
            {(row.procurementCaseStatus === 'Reconciliation' || row.procurementCaseStatus === 'ManualReview') && recon?.canApproveRefunds && (
              <option value="Refund">Xác nhận chấm dứt và lập lệnh hoàn</option>
            )}
            {['Closed', 'Reconciliation', 'ManualReview'].includes(row.procurementCaseStatus ?? '') && !row.farmRestricted && (
              <option value="ConfirmFarmFault">Xác minh lỗi trại và tạm khoá tạo lô</option>
            )}
            {['Closed', 'Reconciliation', 'ManualReview'].includes(row.procurementCaseStatus ?? '') && (
              <option value="RecordObjectiveCause">Ghi nguyên nhân khách quan (miễn vi phạm)</option>
            )}
            {row.farmRestricted && <option value="LiftRestriction">Gỡ hạn chế tạo lô</option>}
          </select>
        </label>
        {action === 'RecordObjectiveCause' && (
          <label>
            Nguyên nhân{' '}
            <select value={faultCategory} onChange={(e) => setFaultCategory(e.target.value)}>
              <option value="SupplierFault">Lỗi nhà cung cấp</option>
              <option value="QcUnavailable">Thiếu QC</option>
              <option value="SystemOrForceMajeure">Lỗi hệ thống / bất khả kháng</option>
            </select>
          </label>
        )}
        {action && (
          <>
            <label>Lý do <input name="reason" required minLength={3} maxLength={300} /></label>
            {action === 'ConfirmFarmFault' && (
              <label>Mã bằng chứng <input name="evidence" type="number" min={1} required /></label>
            )}
            <OpBtn sm disabled={save.isPending}>Xác nhận</OpBtn>
          </>
        )}
      </form>
      {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
    </OpPanel>
  )
}

export default function AdminProcurementCases({ code }: { code: string }) {
  const cases = useGet<CaseSummary[]>('/api/admin/procurement-cases', { batchCode: code })
  const rows = cases.data?.filter((c) => c.batchCode === code && (c.procurementCaseStatus || c.procurementRequest || c.farmRestricted)) ?? []
  return <>{rows.map((row) => <CaseCard key={`${row.poNo}-${row.caseVersion}`} row={row} refresh={() => { void cases.refetch() }} />)}</>
}
