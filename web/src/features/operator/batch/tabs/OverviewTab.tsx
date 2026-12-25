/* Tab Tổng quan của một Lô: việc tiếp theo theo trạng thái, bốn số tiến độ (GET /api/batches/{code}/progress),
   ba số tiền của Lô P (GET /api/batches/{code}/money-summary). Thông tin Lô, bảng chào giá, thù lao nằm trong khối gấp.
   Mở Lô sớm khi đạt đủ 100% vốn mục tiêu qua POST /api/batches/{code}/open-early.
   Huỷ Lô trước khi mở qua POST /api/batches/{code}/cancel. */
import { useState } from 'react'
import { BatchReviewFeedback } from '../../../../shared/batch/batchReviewSections'
import { Ban, ExternalLink, Pencil, Zap } from '../../../../shared/ui/icons'
import type {
  BatchCloseOutcome,
  BatchProgressResponse,
  BatchResponse,
  CancelBatchRequest,
  MoneySummaryResponse,
  SurvivalStatusResponse,
} from '../../../../shared/api/api.gen'
import { BEFORE_APPROVAL } from '../../../../shared/batch/batchStages'
import { SurvivalSummary } from '../../../../shared/batch/survival'
import {
  Field,
  Money,
  OpAside,
  OpBtn,
  OpConfirm,
  OpDl,
  OpFacts,
  OpKv,
  OpMore,
  OpNote,
  OpPanel,
  OpSteps,
  OpTable,
  TextArea,
  formatDate,
  formatDateTime,
  formatVnd,
  label,
  useGet,
  useSend,
  type KvItem,
} from '../../../../shared/ui/console'
import { settlementBasisLabel } from '../../opA'
import { useDirectSale } from '../../sales/useDirectSale'
import FarmVisitCard from '../../../../shared/qc/FarmVisitCard'
import type { BatchTabProps } from '../types'

type Next = { title: string; stage: number; links: { tab: string; text: string }[] }

const filled = (items: KvItem[]) =>
  items.filter((i) => i.value !== null && i.value !== undefined && i.value !== '')

/** Việc tiếp theo của Lô: một câu ngắn, giai đoạn hiện tại (1–5) và các tab cần mở. */
function nextStep(b: BatchResponse): Next {
  switch (b.status) {
    case 'Draft':
    case 'NeedsRevision':
      return { title: 'Hoàn tất Lô và gửi Admin duyệt', stage: 1, links: [] }
    case 'PendingApproval':
      return { title: 'Chờ Admin duyệt', stage: 1, links: [] }
    case 'Funding':
      return {
        title: b.fundingDeadline ? `Đang gọi vốn tới ${formatDate(b.fundingDeadline)}` : 'Đang gọi vốn',
        stage: 2,
        links: [{ tab: 'money', text: 'Tiền của Lô' }],
      }
    case 'Sourcing':
      return b.hasHolding
        ? {
            title: 'Nhận cua và xếp vào hộp',
            stage: 3,
            links: [
              { tab: 'sourcing', text: 'Nguồn cua' },
              { tab: 'holding', text: 'Lưu nuôi' },
            ],
          }
        : {
            title: 'Nhận cua, phân hạng rồi giao',
            stage: 3,
            links: [
              { tab: 'sourcing', text: 'Nguồn cua' },
              { tab: 'harvest', text: 'Phân hạng' },
            ],
          }
    case 'Stocked':
    case 'InProduction':
      return {
        title: 'Chăm sóc và ghi nhật ký mỗi ngày',
        stage: 3,
        links: [
          { tab: 'logs', text: 'Nhật ký' },
          { tab: 'holding', text: 'Lưu nuôi' },
        ],
      }
    case 'Harvesting':
      return {
        title: 'Bắt cua cho kiểm phẩm cân',
        stage: 4,
        links: [
          { tab: 'harvest', text: 'Thu hoạch' },
          { tab: 'deliveries', text: 'Giao hàng' },
        ],
      }
    case 'Selling':
    case 'Liquidating':
      return {
        title: 'Bán và giao hàng',
        stage: 4,
        links: [
          { tab: 'deliveries', text: 'Giao hàng' },
          { tab: 'sales', text: 'Bán có hoá đơn' },
        ],
      }
    case 'ClosingNoStock':
      return {
        title: 'Lô hết cua để giao sau kiểm phẩm',
        stage: 4,
        links: [
          { tab: 'deliveries', text: 'Xử lý đợt giao còn mở' },
          { tab: 'money', text: 'Theo dõi hoàn tiền và quyết toán' },
        ],
      }
    case 'Closed':
      return { title: 'Lô đã đóng', stage: 5, links: [{ tab: 'money', text: 'Quyết toán' }] }
    case 'Cancelled':
      return { title: 'Lô đã huỷ', stage: 0, links: [] }
    case 'Rejected':
      return { title: 'Lô bị Admin từ chối', stage: 0, links: [] }
    default:
      return { title: 'Chờ quyết toán', stage: 5, links: [{ tab: 'money', text: 'Quyết toán' }] }
  }
}

export default function OverviewTab({ code, batch: b }: BatchTabProps) {
  const base = `/operator/batches/${encodeURIComponent(code)}`
  const api = `/api/batches/${encodeURIComponent(code)}`
  const opened = !BEFORE_APPROVAL.includes(b.status)
  const progress = useGet<BatchProgressResponse>(opened ? `${api}/progress` : null, undefined, { retry: false })
  const money = useGet<MoneySummaryResponse>(
    opened && b.batchMode === 'P' ? `${api}/money-summary` : null,
    undefined,
    { retry: false },
  )
  // Tỷ lệ sống chỉ có ý nghĩa từ lúc Lô đã chốt vốn.
  const survival = useGet<SurvivalStatusResponse>(
    opened && b.batchMode === 'P' && b.status !== 'Funding' && b.status !== 'Cancelled' ? `${api}/survival-status` : null,
    undefined,
    { retry: false },
  )
  const [cancelling, setCancelling] = useState(false)
  const [openingEarly, setOpeningEarly] = useState(false)
  const [reason, setReason] = useState('')
  const cancel = useSend<BatchResponse, CancelBatchRequest>('post', `${api}/cancel`, {
    success: 'Đã huỷ Lô.',
    onSuccess: () => setCancelling(false),
    quietError: true,
  })
  const openEarly = useSend<BatchCloseOutcome, void>('post', `${api}/open-early`, {
    success: 'Đã mở Lô sớm và chuyển sang mua nguồn bắt cua.',
    onSuccess: () => setOpeningEarly(false),
    quietError: true,
  })
  const p = progress.data
  const plan = b.costPlan
  const step = nextStep(b)
  // Nút "Bán có hoá đơn" chỉ hiện khi Lô có lý do lập đơn; bình thường khách tự đặt trên trang mua sỉ.
  const direct = useDirectSale(code, b, step.links.some((l) => l.tab === 'sales'))
  const next = { ...step, links: step.links.filter((l) => l.tab !== 'sales' || direct.canInvoice || direct.canFinal) }
  const problem =
    b.status === 'Cancelled'
      ? b.cancelReason
      : b.status === 'NeedsRevision' || b.status === 'Rejected'
        ? b.rejectionReason
        : null

  const canOpenEarly =
    b.batchMode === 'P' &&
    b.status === 'Funding' &&
    b.targetCapital > 0 &&
    (money.data?.batch.contributed ?? 0) >= b.targetCapital

  const batchCap = b.fundedQuantity ?? b.plannedQuantity
  const totalOffered = b.offers.reduce((n, o) => n + o.offeredQuantity, 0)
  const isSharedCap =
    b.offers.length > 0 &&
    (totalOffered > batchCap ||
      (b.batchMode === 'P' && b.offers.some((o) => o.offeredQuantity >= batchCap)))

  const hasRestocked = Boolean(p?.restockedCrabs && p.restockedCrabs > 0)

  return (
    <div className="op-split">
      <div>
        <FarmVisitCard batch={b} />
        <OpPanel
          accent={canOpenEarly}
          title={next.title}
          lead={problem ? undefined : `Giai đoạn ${Math.max(next.stage, 1)} trên 5`}
        >
          {next.stage > 0 && <OpSteps step={next.stage} />}
          {b.status === 'Cancelled'
            ? problem && <OpNote tone="danger">{problem}</OpNote>
            : problem && <BatchReviewFeedback issues={b.reviewIssues} reason={problem} lead={b.status === 'Rejected' ? 'Admin từ chối' : 'Admin yêu cầu sửa'} />}
          {b.batchMode === 'P' && b.status === 'Funding' && !canOpenEarly && (
            <OpNote tone="info">
              Đủ 100% vốn mục tiêu ({formatVnd(b.targetCapital)}) nút Mở Lô sớm sẽ hiện tại đây. Tới hạn góp vốn, đạt từ vốn tối thiểu ({formatVnd(b.minViableCapital)}) hệ thống tự chạy lô; không đủ sẽ tự huỷ và hoàn 100% tiền.
            </OpNote>
          )}
          {(b.canEdit || next.links.length > 0 || canOpenEarly) && (
            <div className="op-actions">
              {canOpenEarly && (
                <OpBtn onClick={() => setOpeningEarly(true)}>
                  <Zap size={16} /> Mở Lô sớm (đã đủ 100% vốn)
                </OpBtn>
              )}
              {b.canEdit && (
                <a className="rd-btn rd-btn--primary" href={`${base}/edit`}>
                  <Pencil size={16} /> Sửa Lô
                </a>
              )}
              {b.canEdit && plan && (
                <a className="rd-btn rd-btn--ghost" href={`${base}/edit?step=review`}>
                  Gửi duyệt
                </a>
              )}
              {next.links.map((l, i) => (
                <a
                  key={l.tab}
                  className={`rd-btn ${i === 0 && !b.canEdit && !canOpenEarly ? 'rd-btn--primary' : 'rd-btn--ghost'}`}
                  href={`${base}/${l.tab}`}
                >
                  {l.text}
                </a>
              ))}
            </div>
          )}
        </OpPanel>

        {p && (
          <OpFacts
            items={[
              { label: 'Cua đang ở trại', value: `${p.crabsAlive} con`, tone: 'ok' },
              { label: 'Ngày nuôi', value: p.daysRaised ?? '—' },
              { label: 'Đã chết', value: p.deadCrabs ?? 0, tone: p.deadCrabs ? 'danger' : undefined },
              ...(p.lostCrabs ? [{ label: 'Thất thoát', value: p.lostCrabs, tone: 'danger' as const }] : []),
              { label: 'Đã duyệt hạng', value: p.gradedCrabs ?? 0, tone: 'info' },
            ]}
          />
        )}

        {survival.data && <SurvivalSummary status={survival.data} audience="operator" />}

        {money.data && (
          <OpPanel title="Tiền của Lô" subtitle="Số dư tài khoản của Lô gồm cả tiền cọc và tiền hàng của khách.">
            <OpFacts
              items={[
                { label: 'Đã góp', value: formatVnd(money.data.batch.contributed) },
                { label: 'Đã giải ngân', value: formatVnd(money.data.batch.disbursed), tone: 'info' },
                { label: 'Còn giữ ở tài khoản Lô', value: formatVnd(money.data.batch.heldInAccount) },
              ]}
            />
          </OpPanel>
        )}

        <OpPanel title="Chi tiết Lô">
          <OpMore label="Thông tin Lô">
            <OpKv
              items={filled([
                { label: 'Phương thức', value: label('batchMode', b.batchMode) },
                { label: 'Đơn vị thực hiện', value: b.executor?.legalName },
                { label: 'Số con kế hoạch', value: `${b.plannedQuantity} con` },
                { label: 'Số con được cấp vốn', value: b.fundedQuantity === null ? null : `${b.fundedQuantity} con` },
                { label: 'Lưu nuôi', value: b.hasHolding ? `${b.holdingDays ?? '?'} ngày` : 'Không' },
                ...(hasRestocked
                  ? [
                      { label: 'Hạn thả bù', value: b.hasHolding ? `${b.restockCutoffDays} ngày đầu` : null },
                      { label: 'Đã thả bù', value: p?.restockedCrabs },
                    ]
                  : []),
                { label: 'Đã giao hoặc bán', value: p?.deliveredOrSoldCrabs },
                { label: 'Số ngày bán', value: b.saleDays ? `${b.saleDays} ngày` : null },
                { label: 'Khối lượng trung bình', value: b.expectedAvgWeightG ? `${b.expectedAvgWeightG} g` : null },
                { label: 'Hạng dự kiến', value: b.expectedGrade },
                { label: 'Ngày nhận cua', value: formatDate(b.expectedReceiptDate) },
                { label: 'Bán kính giao tối đa', value: b.deliveryRadiusKm ? `${b.deliveryRadiusKm} km` : null },
                { label: 'Nơi xuất hàng', value: b.dispatchSite?.name },
                { label: 'Cơ sở quyết toán', value: settlementBasisLabel(b.settlementBasis) },
                { label: 'Bên cam kết thu mua', value: b.offtakeBuyer?.legalName },
                { label: 'Giá cua loại 2', value: b.grade2DiscountPct != null ? `Giá cua Đạt cùng khoảng cân trừ ${b.grade2DiscountPct.toLocaleString('vi-VN')}%` : null },
                { label: 'Giá sàn', value: b.floorPricePerKg ? `${formatVnd(b.floorPricePerKg)} / kg` : null },
                { label: 'Phí nền tảng', value: b.platformFeeRatePct === null ? null : `${b.platformFeeRatePct}%` },
                { label: 'Hạn đặt trước', value: formatDateTime(b.preorderDeadline) },
              ])}
            />
          </OpMore>
          {b.offers.length > 0 && (
            <OpMore label="Bảng chào giá" count={b.offers.length}>
              <OpTable
                rows={b.offers}
                rowKey={(o) => o.offerId}
                columns={[
                  { key: 'spec', header: 'Quy cách', cell: (o) => <b>{o.specName}</b> },
                  {
                    key: 'ref',
                    header: 'Tham khảo lúc đặt (/kg)',
                    cell: (o) =>
                      o.refMinPricePerKg && o.refMaxPricePerKg ? (
                        <small className="rd-muted rd-num">
                          {formatVnd(o.refMinPricePerKg)} – {formatVnd(o.refMaxPricePerKg)}
                        </small>
                      ) : (
                        '—'
                      ),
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
                foot={
                  b.offers.length > 1 && isSharedCap ? (
                    <tr>
                      <td colSpan={4}>Trần chung toàn Lô</td>
                      <td className="is-num">
                        <b>Tối đa {batchCap} con (dùng chung giữa các cỡ)</b>
                      </td>
                    </tr>
                  ) : undefined
                }
              />
            </OpMore>
          )}
        </OpPanel>
      </div>

      <OpAside>
        {b.batchMode === 'P' && (
          <>
            <OpDl
              items={[
                { label: 'Vốn mục tiêu', value: plan ? formatVnd(b.targetCapital) : '—' },
                { label: 'Chi phí chuẩn mỗi con', value: plan ? formatVnd(plan.costPerCrab) : '—' },
                { label: 'Góp tối thiểu', value: BEFORE_APPROVAL.includes(b.status) ? 'Chốt khi duyệt' : formatVnd(b.minContribution) },
                ...(b.minPreorderRatioPct != null && b.minPreorderRatioPct > 0
                  ? [{ label: 'Tỷ lệ cọc tối thiểu', value: `${b.minPreorderRatioPct}%` }]
                  : []),
                { label: 'Hạn góp vốn', value: formatDateTime(b.fundingDeadline) || '—' },
              ]}
            />
            <OpMore label="Vốn và thù lao">
              <OpDl
                items={[
                  { label: 'Vốn tối thiểu khả thi', value: b.minViableCapital > 1 ? formatVnd(b.minViableCapital) : '—' },
                  { label: 'Mở gọi vốn', value: formatDateTime(b.fundingOpenAt) || '—' },
                  ...(b.remunerationTiers.length
                    ? b.remunerationTiers.map((t) => ({
                        label: `Thù lao khi sống ${t.survivalFromPct}–${t.survivalToPct}%`,
                        value: `${t.ratePct}%`,
                      }))
                    : b.baseRemunerationPct !== null
                      ? [{ label: 'Thù lao người nuôi', value: `${b.baseRemunerationPct}%` }]
                      : []),
                ]}
              />
              {b.minViableBasis && <small className="rd-muted">{b.minViableBasis}</small>}
            </OpMore>
          </>
        )}
        {opened && b.status !== 'Cancelled' && (
          <a className="rd-btn rd-btn--ghost rd-btn--block" href={`/batches/${encodeURIComponent(code)}`}>
            <ExternalLink size={16} /> Trang công khai
          </a>
        )}
        {b.canCancel && (
          <OpBtn variant="danger" full onClick={() => setCancelling(true)}>
            <Ban size={16} /> Huỷ Lô
          </OpBtn>
        )}
      </OpAside>

      {openingEarly && (
        <OpConfirm
          title="Mở Lô sớm (đã đủ 100% vốn)"
          sub={b.title}
          confirmLabel="Mở Lô ngay"
          pending={openEarly.isPending}
          error={openEarly.error}
          onConfirm={() => openEarly.mutate()}
          onClose={() => setOpeningEarly(false)}
        >
          <p className="rd-muted">
            Lô đã nhận đủ 100% vốn mục tiêu ({formatVnd(b.targetCapital)}). Mở Lô sớm sẽ chốt sổ góp vốn,
            lập 2 đợt giải ngân và chuyển Lô sang giai đoạn mua nguồn bắt cua ngay hôm nay.
          </p>
        </OpConfirm>
      )}

      {cancelling && (
        <OpConfirm
          title="Huỷ Lô"
          sub={b.title}
          confirmLabel="Huỷ Lô"
          variant="danger"
          pending={cancel.isPending}
          error={cancel.error}
          disabled={!reason.trim()}
          onConfirm={() => cancel.mutate({ reason: reason.trim() })}
          onClose={() => setCancelling(false)}
        >
          <Field label="Lý do huỷ" required>
            <TextArea value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} />
          </Field>
          <p className="rd-muted">Khoản giữ chỗ và tiền cọc đặt trước được hoàn.</p>
        </OpConfirm>
      )}
    </div>
  )
}
