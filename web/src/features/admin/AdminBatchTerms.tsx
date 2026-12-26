/* Ba tab hồ sơ của trang chi tiết Lô, dữ liệu từ GET /api/admin/batches/{code}:
   AdminBatchTerms (điều khoản, vốn và thù lao), BatchOffersPanel (chào giá theo quy cách), BatchCostPanel (kế hoạch chi phí, mốc giải ngân). */
import { useState } from 'react'
import type {
  AdminReopenShortageRequest, AdminRescheduleInitialDeliveryRequest, BatchResponse, CostItemResponse,
  ProcurementOrderResponse, ResolveShortageIncidentRequest,
} from '../../shared/api/api.gen'
import { openFile } from '../../shared/api/hooks'
import {
  Field, Input, Money, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFacts, OpKv, OpMore, OpNote, OpPanel, OpTable, StatusBadge, TextArea, formatDate, formatDateTime, formatVnd, label, useGet, useSend, type KvItem, type Tone,
} from '../../shared/ui/console'
import { BEFORE_APPROVAL } from '../../shared/batch/batchStages'
import { CostPlanStatusBadge, costBearerLabel, formatNumber, milestoneKindLabel, settlementBasisLabel, type AdminBatch } from './adminPartA'
import { BatchCapitalPlanSummary } from '../../shared/batch/BatchCapitalPlanSummary'
import type { CapitalPlanSummaryResponse } from '../../shared/batch/capitalPlanTypes'
import { paysSupplierDirectly } from '../../shared/batch/supplierPayout'
import { SupplierAccountReview } from './SupplierAccountReview'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

const partyLink = (party: { partyId: number; legalName: string } | null) =>
  party ? <a className="op-link" href={`/admin/parties/${party.partyId}`}>{party.legalName}</a> : null
const filled = (items: KvItem[]) => items.filter((i) => i.value !== null && i.value !== undefined && i.value !== '')

function AdminV2ShortagePanel({ batch: b }: { batch: BatchResponse }) {
  const show = (b.sourcingTermsVersion ?? 1) === 2 && ['Sourcing', 'InProduction', 'Harvesting', 'Selling'].includes(b.status)
  const orders = useGet<ProcurementOrderResponse[]>(show ? `/api/batches/${encodeURIComponent(b.batchCode)}/procurement-orders` : null, undefined, { retry: false })
  const [resolving, setResolving] = useState<{ poNo: string; decision: 'ApproveLateDelivery' | 'EscalateInfeasible' } | null>(null)
  const [reopeningPo, setReopeningPo] = useState<string | null>(null)
  const [reschedulingPo, setReschedulingPo] = useState<ProcurementOrderResponse | null>(null)
  const [newExpectedDate, setNewExpectedDate] = useState('')
  const [reason, setReason] = useState('')
  const [lateDueLocal, setLateDueLocal] = useState('')
  const resolve = useSend<ProcurementOrderResponse, ResolveShortageIncidentRequest>(
    'post',
    resolving ? `/api/admin/procurement-orders/${encodeURIComponent(resolving.poNo)}/shortage-resolution` : '',
    {
      success: 'Đã xử lý sự cố quá hạn giao bù.',
      quietError: true,
      onSuccess: () => {
        setResolving(null)
        setReason('')
        void orders.refetch()
      },
    },
  )
  const reopen = useSend<ProcurementOrderResponse, AdminReopenShortageRequest>(
    'post',
    reopeningPo ? `/api/admin/procurement-orders/${encodeURIComponent(reopeningPo)}/reopen-shortage` : '',
    {
      success: 'Đã mở lại đơn mua đang chuyển sự cố không khả thi.',
      quietError: true,
      onSuccess: () => {
        setReopeningPo(null)
        setReason('')
        setLateDueLocal('')
        void orders.refetch()
      },
    },
  )
  const rescheduleInitial = useSend<ProcurementOrderResponse, AdminRescheduleInitialDeliveryRequest>(
    'post',
    reschedulingPo ? `/api/admin/procurement-orders/${encodeURIComponent(reschedulingPo.poNo)}/reschedule-initial-delivery` : '',
    {
      success: 'Đã đặt lại ngày giao đầu tiên cho đơn mua.',
      quietError: true,
      onSuccess: () => {
        setReschedulingPo(null)
        setReason('')
        setNewExpectedDate('')
        void orders.refetch()
      },
    },
  )

  if (!show || !orders.data || orders.data.length === 0) return null
  return (
    <OpPanel title="Đơn mua nguồn duy nhất & Tiến độ giao bù">
      <OpTable
        rows={orders.data}
        rowKey={(o) => o.poNo}
        columns={[
          {
            key: 'po',
            header: 'Mã đơn & Vựa',
            cell: (o) => (
              <>
                Đơn mua <b className="op-mono">{shortCode(o.poNo)}</b>
                {o.isInitialDeliveryDateExpired && <> <OpBadge tone="danger">Quá hạn ngày giao dự kiến</OpBadge></>}
                <br /><small className="rd-muted">{o.supplierName}</small>
              </>
            ),
          },
          { key: 'qty', header: 'Đã đạt / cam kết', num: true, cell: (o) => `${o.receivedCount} / ${o.quantity} con` },
          {
            key: 'shortage',
            header: 'Sự cố giao bù',
            cell: (o) => o.shortageIncidentStatus && o.shortageIncidentStatus !== 'None' ? (
              <>
                <OpBadge tone={o.shortageIncidentStatus === 'Overdue' || o.shortageIncidentStatus === 'InfeasibleEscalated' ? 'danger' : o.shortageIncidentStatus === 'AdminLateApproved' ? 'info' : 'warn'}>
                  {label('shortageIncident', o.shortageIncidentStatus)}
                </OpBadge>
                {o.replacementDueAt && <><br /><small className="rd-muted">Hạn gốc: {formatDateTime(o.replacementDueAt)}</small></>}
                {o.lateDeliveryDueAt && <><br /><small className="op-info">Hạn mới: {formatDateTime(o.lateDeliveryDueAt)}</small></>}
                {o.shortageIncidentNote && <><br /><small className="rd-muted">{o.shortageIncidentNote}</small></>}
              </>
            ) : 'Bình thường',
          },
          {
            key: 'act',
            header: '',
            cell: (o) => (
              <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
                {o.status === 'AwaitingSchedule' && o.isInitialDeliveryDateExpired && (
                  <OpBtn type="button" sm variant="outline" onClick={() => { rescheduleInitial.reset(); setReason(''); setNewExpectedDate(''); setReschedulingPo(o) }}>
                    Đặt lại ngày giao
                  </OpBtn>
                )}
                {o.shortageIncidentStatus === 'Overdue' && (
                  <>
                    <OpBtn type="button" sm variant="ghost" onClick={() => { resolve.reset(); setReason(''); setLateDueLocal(''); setResolving({ poNo: o.poNo, decision: 'ApproveLateDelivery' }) }}>
                      Chấp thuận giao bù trễ
                    </OpBtn>
                    <OpBtn type="button" sm variant="danger" onClick={() => { resolve.reset(); setReason(''); setLateDueLocal(''); setResolving({ poNo: o.poNo, decision: 'EscalateInfeasible' }) }}>
                      Vựa không thể bù đủ
                    </OpBtn>
                  </>
                )}
                {o.shortageIncidentStatus === 'InfeasibleEscalated' && (
                  <OpBtn type="button" sm variant="outline" onClick={() => { reopen.reset(); setReason(''); setLateDueLocal(''); setReopeningPo(o.poNo) }}>
                    Mở lại đơn mua
                  </OpBtn>
                )}
              </div>
            ),
          },
        ]}
      />
      {resolving && (
        <OpConfirm
          title={resolving.decision === 'ApproveLateDelivery' ? 'Chấp thuận giao bù trễ' : 'Xác nhận vựa không thể bù đủ'}
          sub={shortCode(resolving.poNo)}
          confirmLabel="Xác nhận"
          variant={resolving.decision === 'EscalateInfeasible' ? 'danger' : 'primary'}
          pending={resolve.isPending}
          error={resolve.error}
          disabled={reason.trim().length < 5}
          onConfirm={() => resolve.mutate({
            decision: resolving.decision,
            reason: reason.trim(),
            ...(resolving.decision === 'ApproveLateDelivery' && lateDueLocal
              ? { lateDeliveryDueAt: new Date(`${lateDueLocal}:00+07:00`).toISOString() }
              : {}),
          })}
          onClose={() => setResolving(null)}
        >
          {resolving.decision === 'ApproveLateDelivery' && (
            <Field name="lateDeliveryDueAt" label="Thời hạn giao bù mới (tuỳ chọn, giờ VN)" hint="Để trống sẽ gia hạn thêm theo thời hạn giao bù chuẩn kể từ lúc duyệt">
              <Input type="datetime-local" value={lateDueLocal} onChange={(e) => setLateDueLocal(e.target.value)} />
            </Field>
          )}
          <Field name="reason" label="Lý do xử lý" required hint="Ít nhất 5 ký tự">
            <TextArea rows={3} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
      {reopeningPo && (
        <OpConfirm
          title="Mở lại đơn mua đang chuyển sự cố không khả thi"
          sub={reopeningPo}
          confirmLabel="Mở lại"
          pending={reopen.isPending}
          error={reopen.error}
          disabled={reason.trim().length < 5}
          onConfirm={() => reopen.mutate({
            reason: reason.trim(),
            ...(lateDueLocal ? { lateDeliveryDueAt: new Date(`${lateDueLocal}:00+07:00`).toISOString() } : {}),
          })}
          onClose={() => setReopeningPo(null)}
        >
          <Field name="lateDeliveryDueAt" label="Thời hạn giao bù mới (tuỳ chọn, giờ VN)">
            <Input type="datetime-local" value={lateDueLocal} onChange={(e) => setLateDueLocal(e.target.value)} />
          </Field>
          <Field name="reason" label="Lý do mở lại" required hint="Ít nhất 5 ký tự">
            <TextArea rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
      {reschedulingPo && (
        <OpConfirm
          title="Đặt lại ngày giao dự kiến ban đầu"
          sub={shortCode(reschedulingPo.poNo)}
          confirmLabel="Lưu ngày giao mới"
          pending={rescheduleInitial.isPending}
          error={rescheduleInitial.error}
          disabled={!newExpectedDate || reason.trim().length < 5}
          onConfirm={() => rescheduleInitial.mutate({
            newExpectedDeliveryDate: newExpectedDate,
            reason: reason.trim(),
          })}
          onClose={() => setReschedulingPo(null)}
        >
          <Field name="newExpectedDeliveryDate" label="Ngày giao dự kiến mới" required>
            <Input type="date" max={reschedulingPo.priceValidUntil ?? undefined} value={newExpectedDate} onChange={(e) => setNewExpectedDate(e.target.value)} />
          </Field>
          <Field name="reason" label="Lý do dời lịch" required hint="Ít nhất 5 ký tự">
            <TextArea rows={3} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
    </OpPanel>
  )
}

export default function AdminBatchTerms({ detail }: { detail: AdminBatch }) {
  const b = detail.batch
  const isP = b.batchMode === 'P'
  const more = filled([
    { label: 'Số con được cấp vốn', value: b.fundedQuantity !== null ? `${b.fundedQuantity} con` : null },
    { label: 'Hạng dự kiến', value: b.expectedGrade },
    { label: 'Số ngày bán', value: b.saleDays ? `${b.saleDays} ngày` : null },
    { label: 'Bán kính giao tối đa', value: b.deliveryRadiusKm ? `${formatNumber(b.deliveryRadiusKm)} km` : null },
    { label: 'Địa điểm xuất hàng', value: b.dispatchSite ? `${b.dispatchSite.name}, ${b.dispatchSite.addressLine}` : null },
    { label: 'Cơ sở quyết toán', value: settlementBasisLabel(b.settlementBasis) },
    { label: 'Mở gọi vốn', value: formatDateTime(b.fundingOpenAt) },
  ])

  return (
    <>
      <OpPanel title="Kế hoạch">
        <OpKv items={filled([
          { label: 'Hộ nuôi vận hành', value: <>{detail.operatorName} {detail.operatorStatus !== 'Approved' && <StatusBadge kind="operator" value={detail.operatorStatus} />}</> },
          { label: 'Đơn vị thực hiện', value: partyLink(b.executor) },
          {
            label: 'Nhà cung cấp cua dự kiến',
            value: b.plannedSupplier ? (
              <>
                {partyLink(b.plannedSupplier)}
                {b.plannedSupplier.phone ? ` · ${b.plannedSupplier.phone}` : ''}{' '}
                {b.plannedSupplier.verificationStatus !== 'Verified' && (
                  <StatusBadge kind="verification" value={b.plannedSupplier.verificationStatus} />
                )}
              </>
            ) : null,
          },
          { label: 'Bên cam kết thu mua', value: partyLink(b.offtakeBuyer) },
          { label: 'Giá cua loại 2', value: b.grade2DiscountPct != null ? `Giá cua Đạt cùng khoảng cân trừ ${b.grade2DiscountPct.toLocaleString('vi-VN')}%` : null },
          { label: 'Giá sàn đơn hàng cuối', value: b.floorPricePerKg ? `${formatVnd(b.floorPricePerKg)} / kg` : null },
          { label: 'Lưu nuôi', value: b.hasHolding ? `${b.holdingDays ?? '?'} ngày` : 'Không lưu nuôi' },
          { label: 'Khối lượng trung bình', value: b.expectedAvgWeightG ? `${b.expectedAvgWeightG} g` : null },
          { label: isP ? 'Hạn gọi vốn' : 'Hạn đặt trước', value: formatDateTime(isP ? b.fundingDeadline : b.preorderDeadline) },
        ])} />
        {more.length > 0 && <OpMore label="Chi tiết khác"><OpKv items={more} /></OpMore>}
      </OpPanel>

      {b.supplierTerms && (b.sourcingTermsVersion ?? 1) === 2 && (() => {
        const st = b.supplierTerms
        return (
          <OpPanel
            title="Điều khoản nhà cung cấp"
            action={(
              <OpBadge tone={st.agreementStatus === 'Verified' ? 'ok' : st.agreementStatus === 'NeedsReconfirmation' ? 'warn' : 'info'}>
                {st.agreementStatus === 'Verified'
                  ? 'Đã xác minh điều khoản'
                  : st.agreementStatus === 'NeedsReconfirmation'
                    ? 'Cần gia hạn báo giá'
                    : st.agreementDocId
                      ? 'Chờ Admin xác minh'
                      : 'Chưa có chứng từ'}
              </OpBadge>
            )}
          >
            <OpKv items={filled([
              {
                label: 'Nhà cung cấp duy nhất',
                value: st.supplierPartyId ? (
                  <>
                    <a className="op-link" href={`/admin/parties/${st.supplierPartyId}`}>{st.supplierName ?? `Đối tác #${st.supplierPartyId}`}</a>{' '}
                    <OpBadge tone={st.supplierVerificationStatus === 'Verified' && st.supplierRoleActive ? 'ok' : 'warn'}>
                      {st.supplierVerificationStatus === 'Verified' && st.supplierRoleActive ? 'Đã xác minh' : 'Chưa xác minh / chưa kích hoạt'}
                    </OpBadge>
                  </>
                ) : 'Chưa chọn',
              },
              {
                label: 'Cỡ cua đầu vào',
                value: st.inputWeightBracketId
                  ? `${st.inputWeightBracketId} g (${st.inputMinWeightG ?? '?'}–${st.inputMaxWeightG ?? '?'} g · đại diện ${st.inputRepresentativeWeightG ?? '?'} g)`
                  : null,
              },
              { label: 'Đơn giá đầu vào', value: st.pricePerKgVnd != null ? `${formatVnd(st.pricePerKgVnd)} / kg` : null },
              {
                label: 'Sai số khối lượng cua',
                value: detail.batch.costPlan?.seedWeightTolerancePct != null
                  ? `±${detail.batch.costPlan.seedWeightTolerancePct.toLocaleString('vi-VN')}% (người nuôi khai, ghi trong hợp đồng)` : null,
              },
              { label: 'Ngân sách mua cua dự kiến', value: st.plannedSeedBudgetVnd != null ? formatVnd(st.plannedSeedBudgetVnd) : null },
              { label: 'Thời hạn giao bù', value: st.replacementWindowHours != null ? `${st.replacementWindowHours} giờ` : null },
              paysSupplierDirectly(b)
                ? { label: 'Trả tiền cua', value: 'Chuyển thẳng cho nhà cung cấp trong 24 giờ sau khi QC nhận xong cua' }
                : { label: 'Hạn công nợ vựa', value: st.creditDays != null ? `${st.creditDays} ngày` : null },
              { label: 'Hiệu lực báo giá tới', value: st.priceValidUntil ? formatDate(st.priceValidUntil) : 'Không giới hạn ngày' },
              { label: 'Ghi chú thoả thuận', value: st.agreementNote },
              {
                label: 'Chứng từ thoả thuận',
                value: st.agreementDocUrl ? (
                  <OpBtn type="button" sm variant="ghost" onClick={() => void openFile(st.agreementDocUrl!)}>
                    Xem chứng từ thoả thuận
                  </OpBtn>
                ) : 'Chưa tải lên',
              },
            ])} />
          </OpPanel>
        )
      })()}
      {paysSupplierDirectly(b) && b.supplierTerms?.supplierPartyId && <SupplierAccountReview partyId={b.supplierTerms.supplierPartyId} />}

      {isP && (
        <OpPanel title="Vốn và thù lao người nuôi">
          <OpFacts items={[
            { label: 'Vốn mục tiêu', value: formatVnd(b.targetCapital) },
            { label: 'Vốn tối thiểu khả thi', value: formatVnd(b.minViableCapital), tone: b.minViableCapital > b.targetCapital ? 'danger' : undefined },
            // Mức góp chốt cùng lúc với phí nền tảng, khi Admin duyệt Lô.
            { label: 'Góp tối thiểu', value: BEFORE_APPROVAL.includes(b.status) ? 'Chốt khi duyệt' : formatVnd(b.minContribution) },
            { label: 'Tỷ lệ cọc tối thiểu', value: b.minPreorderRatioPct != null ? `${formatNumber(b.minPreorderRatioPct)}%` : 'Chưa khai', tone: b.minPreorderRatioPct == null ? 'danger' : undefined },
            { label: 'Phí nền tảng', value: b.platformFeeRatePct !== null ? `${formatNumber(b.platformFeeRatePct)}% doanh thu` : 'Chốt khi duyệt' },
          ]} />
          {b.remunerationTiers.length > 0 && (
            <OpMore label="Bậc thù lao" count={b.remunerationTiers.length}>
              <OpKv items={filled([
                { label: 'Ngưỡng tỷ lệ sống', value: b.survivalThresholdPct !== null ? `${formatNumber(b.survivalThresholdPct)}%` : null },
                { label: 'Thù lao cơ sở', value: b.baseRemunerationPct !== null ? `${formatNumber(b.baseRemunerationPct)}%` : null },
                { label: 'Căn cứ vốn tối thiểu', value: b.minViableBasis },
              ])} />
              <OpTable
                rows={b.remunerationTiers}
                rowKey={(t) => t.tierNo}
                columns={[
                  { key: 'range', header: 'Tỷ lệ sống', cell: (t) => `${formatNumber(t.survivalFromPct)}% – ${formatNumber(t.survivalToPct)}%` },
                  { key: 'rate', header: 'Thù lao', num: true, cell: (t) => `${formatNumber(t.ratePct)}%` },
                ]}
              />
            </OpMore>
          )}
        </OpPanel>
      )}
      <AdminV2ShortagePanel batch={b} />
    </>
  )
}

export function BatchOffersPanel({ batch: b }: { batch: BatchResponse }) {
  const batchCap = b.fundedQuantity ?? b.plannedQuantity
  const totalOffered = b.offers.reduce((n, o) => n + o.offeredQuantity, 0)
  const isSharedCap =
    b.offers.length > 0 &&
    (totalOffered > batchCap ||
      (b.batchMode === 'P' && b.offers.some((o) => o.offeredQuantity >= batchCap)))

  return (
    <OpPanel title="Chào giá theo quy cách" subtitle="Giá tính theo kg nghiệm thu khi giao.">
      <OpTable
        rows={b.offers}
        rowKey={(o) => o.offerId}
        empty="Lô chưa có chào giá nào"
        columns={[
          { key: 'spec', header: 'Quy cách', cell: (o) => <b>{o.specName}</b> },
          {
            key: 'ref', header: 'Tham khảo lúc đặt (/kg)',
            cell: (o) => o.refMinPricePerKg && o.refMaxPricePerKg
              ? <small className="rd-muted rd-num">{formatVnd(o.refMinPricePerKg)} – {formatVnd(o.refMaxPricePerKg)}</small>
              : '—',
          },
          { key: 'price', header: 'Giá mỗi kg', num: true, cell: (o) => <Money value={o.pricePerKg} /> },
          { key: 'weight', header: 'Mỗi con', num: true, cell: (o) => `${o.conversionWeightG} g` },
          {
            key: 'qty',
            header: 'Chào bán',
            num: true,
            cell: (o) => (isSharedCap ? `Tối đa ${batchCap} con` : `${o.offeredQuantity} con`),
          },
        ]}
        foot={b.offers.length > 1 ? (
          isSharedCap ? (
            <tr>
              <td colSpan={4}>Trần chung toàn Lô</td>
              <td className="is-num"><b>Tối đa {batchCap} con (dùng chung giữa các cỡ)</b></td>
            </tr>
          ) : (
            <tr>
              <td colSpan={4}>Tổng</td>
              <td className="is-num"><b>{totalOffered} con</b></td>
            </tr>
          )
        ) : undefined}
      />
    </OpPanel>
  )
}

const ASSESSMENT_BADGE: Record<string, [string, Tone]> = {
  Ok: ['Đạt chuẩn', 'ok'],
  Warning: ['Lệch nhẹ', 'warn'],
  HighRisk: ['Vượt ngưỡng', 'danger'],
}

export function BatchCostPanel({ detail }: { detail: AdminBatch }) {
  const plan = detail.batch.costPlan
  if (!plan) return detail.batch.canEdit ? null : <OpPanel><OpEmpty title="Lô chưa có kế hoạch chi phí" /></OpPanel>
  const hasActual = plan.items.some((i) => i.actualAmount > 0)
  const hasAssessments = plan.items.some((i) => i.assessment != null)
  const milestones = plan.milestones
  const capitalSummary = (detail.batch as BatchResponse & { capitalPlanSummary?: CapitalPlanSummaryResponse | null }).capitalPlanSummary ?? null

  return (
    <>
      {capitalSummary && (
        <OpPanel title="Tổng quan sử dụng vốn & quy tắc giải ngân (V091)">
          <BatchCapitalPlanSummary summary={capitalSummary} audience="admin" />
        </OpPanel>
      )}
      <OpPanel title="Kế hoạch chi phí" action={<CostPlanStatusBadge status={plan.status} />}>
        {plan.assessment && plan.assessment.overallLevel !== 'Ok' && (
          <OpNote tone={plan.assessment.overallLevel === 'HighRisk' ? 'danger' : 'warn'}>
            {plan.assessment.summary}
          </OpNote>
        )}
        <OpFacts items={[
          { label: 'Tổng chi phí Lô chịu', value: formatVnd(plan.total) },
          { label: 'Chi phí chuẩn mỗi con', value: formatVnd(plan.costPerCrab) },
          { label: 'Phiên bản', value: `${plan.versionNo}${plan.lockedAt ? ` · khoá ${formatDate(plan.lockedAt)}` : ''}` },
        ]} />
        <OpTable
          rows={plan.items}
          rowKey={(i) => i.costItemId}
          empty="Kế hoạch chi phí chưa có khoản nào"
          columns={[
            {
              key: 'desc', header: 'Khoản chi',
              cell: (i) => (
                <>
                  <b>{i.description}</b>
                  <br />
                  <small className="rd-muted">
                    {[label('costCategory', i.category), i.costBearer && i.costBearer !== 'Batch' ? costBearerLabel(i.costBearer) : null].filter(Boolean).join(' · ')}
                  </small>
                  {i.basis && (
                    <>
                      <br />
                      <small className={i.assessment && i.assessment.level !== 'Ok' ? 'op-warn' : 'rd-muted'}>
                        Căn cứ: {i.basis}
                      </small>
                    </>
                  )}
                </>
              ),
            },
            { key: 'qty', header: 'Số lượng', num: true, cell: (i) => (i.category === 'MortalityReserve' && i.quantity === 1 ? 'Khoản dự phòng' : `${formatNumber(i.quantity)} ${i.unit}`) },
            { key: 'price', header: 'Đơn giá', num: true, cell: (i) => (i.category === 'MortalityReserve' && i.quantity === 1 ? '—' : <Money value={i.unitPrice} />) },
            { key: 'amount', header: 'Thành tiền', num: true, cell: (i) => <Money value={i.amount} /> },
            ...(hasAssessments ? [{
              key: 'assessment',
              header: 'Đánh giá định mức',
              cell: (i: CostItemResponse) => {
                const a = i.assessment
                if (!a) return <span className="rd-muted">—</span>
                const [txt, tone] = ASSESSMENT_BADGE[a.level] ?? [a.level, 'mute' as Tone]
                const dev = a.deviationPct != null && a.deviationPct !== 0 ? ` (${a.deviationPct > 0 ? '+' : ''}${formatNumber(a.deviationPct)}%)` : ''
                return (
                  <>
                    <OpBadge tone={tone}>{txt}{dev}</OpBadge>
                    {a.message && <><br /><small className="rd-muted">{a.message}</small></>}
                    {a.referenceLabel && <><br /><small className="rd-muted">{a.referenceLabel}</small></>}
                  </>
                )
              },
            }] : []),
            ...(hasActual ? [{ key: 'actual', header: 'Thực chi', num: true, cell: (i: CostItemResponse) => (i.actualAmount > 0 ? <Money value={i.actualAmount} /> : '—') }] : []),
          ]}
        />
      </OpPanel>

      {plan.assessment?.farmUtilitiesOverlap && (() => {
        const ov = plan.assessment.farmUtilitiesOverlap
        const noteTone = ov.level === 'HighRisk' ? 'danger' : ov.level === 'Warning' ? 'warn' : 'info'
        return (
          <OpPanel
            title="Đối chiếu điện nước dùng chung toàn trại"
            action={<OpBadge tone={ov.level === 'HighRisk' ? 'danger' : ov.level === 'Warning' ? 'warn' : 'ok'}>{ov.concurrentBatches.length} Lô trùng kỳ</OpBadge>}
          >
            {ov.message && <OpNote tone={noteTone}>{ov.message}</OpNote>}
            <OpFacts items={[
              { label: 'Sức chứa trại', value: `${ov.totalFarmBoxes} hộp` },
              { label: 'Hộp đang nuôi trùng kỳ', value: `${ov.combinedBoxes} hộp` },
              {
                label: 'Tổng điện nước/ngày toàn trại',
                value: formatVnd(ov.combinedDailyUtilitiesVnd),
                tone: ov.level === 'HighRisk' ? 'danger' : ov.level === 'Warning' ? 'warn' : undefined,
              },
              { label: 'Mốc chuẩn toàn trại/ngày', value: formatVnd(ov.farmDailyReferenceVnd) },
            ]} />
            <OpTable
              rows={ov.concurrentBatches}
              rowKey={(c) => c.batchCode}
              columns={[
                {
                  key: 'batch',
                  header: 'Lô trùng kỳ',
                  cell: (c) => (
                    <>
                      <a className="op-link" href={`/admin/batches/${encodeURIComponent(c.batchCode)}?tab=cost`}>
                        <b><LotName code={c.batchCode} bare /></b>
                      </a>
                      <br />
                      <small className="rd-muted">{c.title}</small>
                    </>
                  ),
                },
                { key: 'status', header: 'Trạng thái', cell: (c) => <StatusBadge kind="batch" value={c.status} /> },
                { key: 'window', header: 'Khoảng ngày nuôi', cell: (c) => `${formatDate(c.startDate)} – ${formatDate(c.endDate)}` },
                { key: 'boxes', header: 'Số hộp', num: true, cell: (c) => `${c.plannedQuantity} hộp` },
                { key: 'rate', header: 'Đơn giá', num: true, cell: (c) => `${formatVnd(c.ratePerBoxDayVnd)}/hộp/ngày` },
                { key: 'daily', header: 'Điện nước/ngày', num: true, cell: (c) => <Money value={c.dailyUtilitiesVnd} /> },
              ]}
            />
          </OpPanel>
        )
      })()}

      {detail.tranches.length > 0 ? (
        <OpPanel title="Mốc giải ngân" action={<a className="op-link" href="/admin/tranches">Duyệt giải ngân</a>}>
          <OpTable
            rows={detail.tranches}
            rowKey={(t) => t.no}
            columns={[
              {
                key: 'no', header: 'Mốc',
                cell: (t) => (
                  <>
                    <b>{t.no}. {t.name ?? milestoneKindLabel(t.kind)}</b><br />
                    <small className="rd-muted">
                      {t.unlockCondition}
                      {t.kind === 'Receipt' && paysSupplierDirectly(detail.batch) && '. Gồm tiền cua chuyển thẳng nhà cung cấp.'}
                    </small>
                  </>
                ),
              },
              { key: 'pct', header: 'Tỷ lệ', num: true, cell: (t) => (t.pct !== null ? `${formatNumber(t.pct)}%` : '—') },
              { key: 'amount', header: 'Số tiền', num: true, cell: (t) => <Money value={t.plannedAmount} /> },
              { key: 'status', header: 'Trạng thái', cell: (t) => <StatusBadge kind="tranche" value={t.status} /> },
            ]}
          />
        </OpPanel>
      ) : milestones.length > 0 && (
        <OpPanel title="Mốc giải ngân">
          <OpTable
            rows={milestones}
            rowKey={(m) => m.no}
            columns={[
              { key: 'no', header: 'Mốc', cell: (m) => <><b>{m.no}. {m.name}</b><br /><small className="rd-muted">{m.unlockCondition}</small></> },
              { key: 'pct', header: 'Tỷ lệ', num: true, cell: (m) => `${formatNumber(m.pct)}%` },
              { key: 'amount', header: 'Số tiền dự tính', num: true, cell: (m) => <Money value={m.plannedAmount} /> },
            ]}
          />
        </OpPanel>
      )}
    </>
  )
}
