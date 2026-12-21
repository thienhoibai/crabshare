import type { BatchResponse, OfferResponse } from '../../shared/api/api.gen'
import { grade2Price } from '../../shared/batch/grade2Price'
import { OpNote, OpPanel, OpTable, formatDate, formatVnd } from '../../shared/ui/console'
import { BatchCapitalPlanSummary } from '../../shared/batch/BatchCapitalPlanSummary'
import type { CapitalPlanSummaryResponse } from '../../shared/batch/capitalPlanTypes'
import { computeRemunerationTiersPreview, crabTypeShortLabel } from './rasBatchModel'

interface BatchWithCapitalPlan extends BatchResponse {
  capitalPlanSummary?: CapitalPlanSummaryResponse | null
}

export default function BatchInvestorPreview({ batch }: { batch: BatchResponse }) {
  const ext = batch as BatchWithCapitalPlan
  const tiers = computeRemunerationTiersPreview(
    batch.survivalThresholdPct ?? null,
    batch.baseRemunerationPct ?? null,
  )

  return (
    <div className="op-stack">
      <OpPanel
        title="Phân bổ vốn & lịch giải ngân"
        subtitle={`${crabTypeShortLabel(batch.crabType)} · ${batch.plannedQuantity.toLocaleString('vi-VN')} hộp RAS · nuôi ${batch.holdingDays ?? 0} ngày${batch.fundingDeadline ? ` · hạn góp vốn ${formatDate(batch.fundingDeadline)}` : ''}`}
      >
        {ext.capitalPlanSummary ? (
          <BatchCapitalPlanSummary summary={ext.capitalPlanSummary} audience="investor" hideTitle />
        ) : (
          <OpNote tone="warn">
            Lưu kế hoạch chi phí ở Bước 1 để hiển thị sơ đồ phân bổ vốn và lịch giải ngân.
          </OpNote>
        )}
      </OpPanel>

      <OpPanel title="Bảng giá chào bán sỉ">
        <OpTable
          rows={batch.offers}
          rowKey={(o) => o.specCode}
          columns={[
            { key: 'spec', header: 'Khoảng khối lượng', cell: (o) => <b>{o.specName}</b> },
            { key: 'price', header: 'Giá bán sỉ (đ/kg)', num: true, cell: (o) => `${formatVnd(o.pricePerKg)}/kg` },
            ...(batch.grade2DiscountPct != null ? [{
              key: 'grade2', header: `Cua loại 2 (-${batch.grade2DiscountPct.toLocaleString('vi-VN')}%)`, num: true,
              cell: (o: OfferResponse) => (o.sizeCode === 'OUT' ? '—' : `${formatVnd(grade2Price(o.pricePerKg, batch.grade2DiscountPct!))}/kg`),
            }] : []),
          ]}
        />
        {batch.floorPricePerKg ? (
          <p className="rd-muted" style={{ fontSize: 13 }}>
            Giá sàn tự động: <b>{formatVnd(batch.floorPricePerKg)}/kg</b> (85% mức thấp nhất).
          </p>
        ) : null}
      </OpPanel>

      <OpPanel title="Chia tiền lời theo tỷ lệ sống">
        <OpTable
          rows={[
            {
              key: 'profit',
              scenario: `Sống ≥ ${tiers.thresholdPct}% (có lãi)`,
              investor: `Vốn + ${tiers.fullInvestorPct}% lời`,
              operator: `${tiers.fullOperatorPct}% lời`,
            },
            {
              key: 'mid',
              scenario: `Sống ${tiers.hardFloorPct}%–<${tiers.thresholdPct}% (có lãi)`,
              investor: `Vốn + ${tiers.halfInvestorPct}% lời`,
              operator: `${tiers.halfOperatorPct}% lời`,
            },
            {
              key: 'loss',
              scenario: `Hoà vốn, lỗ hoặc sống < ${tiers.hardFloorPct}%`,
              investor: 'Chịu lỗ theo tỷ lệ vốn',
              operator: '0%',
            },
          ]}
          rowKey={(r) => r.key}
          columns={[
            { key: 'scenario', header: 'Tình huống', cell: (r) => <b>{r.scenario}</b> },
            { key: 'investor', header: 'Nhà đầu tư', cell: (r) => r.investor },
            { key: 'operator', header: 'Người nuôi', cell: (r) => r.operator },
          ]}
        />
        <p className="rd-muted" style={{ fontSize: 13 }}>
          Không đủ vốn tối thiểu khi hết hạn: hoàn 100% vốn góp. Thanh lý sớm: dừng mốc chưa chi và hoàn vốn chưa giải ngân.
        </p>
      </OpPanel>
    </div>
  )
}
