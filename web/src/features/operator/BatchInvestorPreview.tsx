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
      <OpNote tone="info">
        Đây là bản xem trước những gì <b>Nhà đầu tư</b> sẽ thấy trên trang gọi vốn sau khi Admin duyệt.
        Giai đoạn lập Lô chưa phát sinh giao dịch chuyển tiền; trang chỉ hiển thị số liệu dự toán và quy tắc chia thực tế, không cam kết kết quả tài chính.
      </OpNote>

      <OpPanel
        title={batch.title}
        subtitle={`${crabTypeShortLabel(batch.crabType)} · ${batch.plannedQuantity.toLocaleString('vi-VN')} hộp RAS · nuôi ${batch.holdingDays ?? 0} ngày${batch.fundingDeadline ? ` · hạn góp vốn ${formatDate(batch.fundingDeadline)}` : ''}`}
      >
        {ext.capitalPlanSummary ? (
          <BatchCapitalPlanSummary summary={ext.capitalPlanSummary} audience="investor" />
        ) : (
          <OpNote tone="warn">
            Hãy lưu lại Bước 2 (Kế hoạch vốn &amp; Giải ngân) để hiển thị đầy đủ sơ đồ phân bổ vốn và quy tắc giải ngân.
          </OpNote>
        )}
      </OpPanel>

      <OpPanel title="Bảng giá chào bán sỉ B2B (đã khoá khi duyệt)">
        <OpTable
          rows={batch.offers}
          rowKey={(o) => o.specCode}
          columns={[
            { key: 'spec', header: 'Quy cách', cell: (o) => <b>{o.specName}</b> },
            { key: 'price', header: 'Giá bán sỉ (đ/kg)', num: true, cell: (o) => `${formatVnd(o.pricePerKg)}/kg` },
            ...(batch.grade2DiscountPct != null ? [{
              key: 'grade2', header: `Cua loại 2 (giảm ${batch.grade2DiscountPct.toLocaleString('vi-VN')}%)`, num: true,
              cell: (o: OfferResponse) => (o.sizeCode === 'OUT' ? '—' : `${formatVnd(grade2Price(o.pricePerKg, batch.grade2DiscountPct!))}/kg`),
            }] : []),
          ]}
        />
        {batch.floorPricePerKg ? (
          <p className="rd-muted" style={{ fontSize: 13 }}>
            Giá sàn chống bán phá giá tự động: <b>{formatVnd(batch.floorPricePerKg)}/kg</b> (85% giá chào thấp nhất).
          </p>
        ) : null}
      </OpPanel>

      <OpPanel title="Ma trận chia sẻ rủi ro (4 kịch bản thực tế)">
        <OpTable
          rows={[
            {
              key: 'not-open',
              scenario: 'Hết hạn không đủ vốn tối thiểu',
              investor: 'Hoàn 100% vốn góp tự động',
              operator: 'Lô huỷ, không mua cua',
            },
            {
              key: 'profit',
              scenario: `Có lãi · Sống ≥ ${tiers.thresholdPct}%`,
              investor: `Nhận lại vốn + ${tiers.fullInvestorPct}% tiền lời`,
              operator: `Nhận ${tiers.fullOperatorPct}% tiền lời`,
            },
            {
              key: 'mid',
              scenario: `Có lãi · Sống ${tiers.hardFloorPct}%–<${tiers.thresholdPct}%`,
              investor: `Nhận lại vốn + ${tiers.halfInvestorPct}% tiền lời`,
              operator: `Nhận ${tiers.halfOperatorPct}% tiền lời`,
            },
            {
              key: 'loss',
              scenario: 'Hoà vốn, lỗ hoặc sống < 70%',
              investor: 'Chịu lỗ theo tỷ lệ vốn (tối đa 100% vốn góp)',
              operator: '0% thù lao (mất công nuôi & khấu hao trại RAS)',
            },
            {
              key: 'liquidate',
              scenario: 'Thanh lý sớm (chết hàng loạt)',
              investor: 'Dừng mọi mốc chưa chi; hoàn vốn chưa giải ngân trước khi tính Pool',
              operator: 'Không có thù lao; dừng nhận các đợt chi còn lại',
            },
          ]}
          rowKey={(r) => r.key}
          columns={[
            { key: 'scenario', header: 'Kịch bản', cell: (r) => <b>{r.scenario}</b> },
            { key: 'investor', header: 'Nhà đầu tư', cell: (r) => r.investor },
            { key: 'operator', header: 'Người nuôi', cell: (r) => r.operator },
          ]}
        />
      </OpPanel>
    </div>
  )
}
