/* /investor/batches/:code — Một Lô đang gọi vốn: số liệu gọi vốn, điều kiện của tôi, khoản tôi đang giữ chỗ (GET /api/funding/batches/{code})
   và thông tin công khai của Lô kèm chi phí chuẩn theo nhóm (GET /api/batches/{code}). Việc chính của trang: nút góp vốn.
   Khi Lô còn gọi vốn có thêm nút xem hợp đồng mẫu (GET /api/batches/{code}/contract-preview), để đọc trước khi giữ chỗ. */
import { useParams } from 'react-router'
import { ArrowLeft, FileText, HandCoins } from '../../shared/ui/icons'
import type { ExploreBatchResponse, FundingBatchResponse } from '../../shared/api/api.gen'
import {
  OpAside, OpBack, OpBtn, OpDl, OpFacts, OpFlow, OpFundingMeter, OpHeading, OpKv, OpMeter, OpMore, OpNote, OpPanel, QueryView, StatusBadge, formatDate, formatDateTime,
  formatVnd, label, openFile, useGet,
} from '../../shared/ui/console'
import { BuyCrabs } from './BuyCrabs'
import { contributeHref, enc, usePortfolio } from './investorShared'
import { BatchCapitalPlanSummary } from '../../shared/batch/BatchCapitalPlanSummary'
import type { CapitalPlanSummaryResponse } from '../../shared/batch/capitalPlanTypes'

/** Nhà đầu tư nhận bản công khai của Lô; vai trò khác nhận kiểu khác nên kiểm tra trước khi dùng. */
const isExplore = (data: unknown): data is ExploreBatchResponse => !!data && typeof data === 'object' && 'costByCategory' in data

const BASIS: Record<string, string> = { StandardCost: 'Theo chi phí chuẩn', ActualCost: 'Theo chi phí thực tế có chứng từ' }

export default function FundingDetailPage() {
  const { code = '' } = useParams()
  const funding = useGet<FundingBatchResponse>(`/api/funding/batches/${enc(code)}`, undefined, { retry: false })
  const info = useGet<unknown>(`/api/batches/${enc(code)}`, undefined, { retry: false })
  const batch = isExplore(info.data) ? info.data : null
  const capitalSummary = (batch as (ExploreBatchResponse & { capitalPlanSummary?: CapitalPlanSummaryResponse | null }) | null)?.capitalPlanSummary ?? null
  const portfolio = usePortfolio()
  const invested = !!portfolio.data?.items.some((i) => i.batch.code === code && i.confirmedAmount > 0)

  return (
    <QueryView query={funding}>
      {(f) => {
        const reservation = f.myActiveReservation
        const verified = f.me.legalDossierVerified ?? f.me.kycVerified
        const verificationTitle = f.me.legalDossierVerified != null ? 'Xác minh hồ sơ pháp lý' : 'Xác minh danh tính'
        return (
          <>
            <OpHeading
              crumb={<OpBack href="/investor/batches"><ArrowLeft size={16} /> Lô đang gọi vốn</OpBack>}
              description={`${f.batchCode}, ${label('crabType', f.crabType)}, ${f.operatorName}`}
              title={f.title}
              action={<StatusBadge kind="batch" value={f.status} />}
            />

            <div className="op-split">
              <div>
                <OpPanel title="Gọi vốn" subtitle="Tới hạn mà Lô không đạt điều kiện mở thì huỷ và hoàn toàn bộ khoản đã góp. Phần xanh trên thanh là chỗ đang có người giữ: chưa chuyển khoản nhưng người khác không góp vào được, hết hạn giữ chỗ thì mở lại.">
                  <OpFundingMeter label={`${f.investorCount} nhà đầu tư đã góp`} confirmed={f.confirmedCapital} reserved={f.reservedCapital} target={f.targetCapital} />
                  <OpFacts items={[
                    { label: 'Còn nhận', value: formatVnd(f.remainingCapacity) },
                    { label: 'Góp tối thiểu', value: formatVnd(f.minContribution) },
                    { label: 'Hạn góp vốn', value: formatDate(f.fundingDeadline) || '—' },
                  ]} />
                  <OpMore label="Chi tiết gọi vốn">
                    <OpKv items={[
                      { label: 'Trần vốn', value: formatVnd(f.maxCapital) },
                      { label: 'Mở gọi vốn', value: formatDateTime(f.fundingOpenAt) },
                      { label: 'Hạn góp vốn', value: formatDateTime(f.fundingDeadline) },
                    ]} />
                  </OpMore>
                </OpPanel>

                {batch?.costByCategory && batch.costByCategory.length > 0 && (
                  <OpPanel title="Chi phí chuẩn" action={<b className="rd-num">{formatVnd(batch.standardCostTotal)}</b>}>
                    <div className="op-stack">
                      {batch.costByCategory.map((c) => (
                        <OpMeter key={c.category} label={label('costCategory', c.category)} value={c.amount} max={batch.standardCostTotal} display={formatVnd(c.amount)} />
                      ))}
                    </div>
                    {batch.standardCostPerCrab && batch.peerMedianCostPerCrab && (batch.peerBatchCount ?? 0) > 0 && (() => {
                      const diffPct = Math.round(((batch.standardCostPerCrab - batch.peerMedianCostPerCrab) * 1000) / batch.peerMedianCostPerCrab) / 10
                      const tone = diffPct > 20 ? 'warn' : 'info'
                      return (
                        <OpNote tone={tone}>
                          Chi phí chuẩn <b>{formatVnd(batch.standardCostPerCrab)}/con</b>{' '}
                          {diffPct === 0
                            ? 'bằng đúng'
                            : diffPct > 0
                              ? `cao hơn ${diffPct.toLocaleString('vi-VN')}% so với`
                              : `thấp hơn ${Math.abs(diffPct).toLocaleString('vi-VN')}% so với`}{' '}
                          trung vị {formatVnd(batch.peerMedianCostPerCrab)}/con của {batch.peerBatchCount} Lô cùng loại cua.
                        </OpNote>
                      )
                    })()}
                    {batch.costNotes && batch.costNotes.length > 0 && (
                      <div className="op-stack">
                        {batch.costNotes.map((n, idx) => (
                          <OpNote key={`${n.category}-${idx}`} tone={n.level === 'HighRisk' ? 'danger' : 'warn'}>
                            <b>{n.description}</b>
                            {n.deviationPct != null && ` (${n.deviationPct > 0 ? '+' : ''}${n.deviationPct.toLocaleString('vi-VN')}%)`}
                            {n.basis ? `: "${n.basis}"` : n.message ? `: ${n.message}` : ''}
                          </OpNote>
                        ))}
                      </div>
                    )}
                    <OpMore label="Thông tin Lô">
                      <OpKv items={[
                        { label: 'Số cua dự kiến', value: `${batch.plannedQuantity} con` },
                        { label: 'Lưu nuôi', value: batch.hasHolding ? `${batch.holdingDays ?? '?'} ngày` : 'Không lưu nuôi' },
                        { label: 'Chi phí chuẩn mỗi con', value: batch.standardCostPerCrab ? formatVnd(batch.standardCostPerCrab) : null },
                        ...(batch.peerMedianCostPerCrab ? [{ label: `Trung vị ${batch.peerBatchCount ?? 1} Lô cùng loại`, value: formatVnd(batch.peerMedianCostPerCrab) }] : []),
                        { label: 'Ngày nhận cua dự kiến', value: formatDate(batch.expectedReceiptDate) },
                        { label: 'Bên cam kết thu mua', value: batch.offtakeBuyerName },
                        { label: 'Giá cua loại 2', value: batch.grade2DiscountPct != null ? `Giá cua Đạt cùng khoảng cân trừ ${batch.grade2DiscountPct.toLocaleString('vi-VN')}%` : null },
                        { label: 'Giá sàn đơn hàng cuối', value: batch.floorPricePerKg ? `${formatVnd(batch.floorPricePerKg)} / kg` : null },
                      ]} />
                    </OpMore>
                  </OpPanel>
                )}

                {capitalSummary && (
                  <OpPanel title="Quy tắc giải ngân & bảo vệ vốn">
                    <BatchCapitalPlanSummary summary={capitalSummary} audience="investor" />
                  </OpPanel>
                )}
              </div>

              <div className="op-stack">
                <OpPanel title="Trước khi góp vốn" className="inv-funding-terms">
                  <p>Lô mở khi đạt vốn tối thiểu. Bao tiêu là tuỳ chọn, không bắt buộc.</p>
                  <OpDl items={[
                    { label: 'Vốn tối thiểu để Lô chạy', value: formatVnd(f.minViableCapital) },
                    { label: 'Đã được bao tiêu', value: batch ? `${batch.preorderRatioPct.toLocaleString('vi-VN')}%` : 'Chưa có dữ liệu' },
                    { label: 'Phí nền tảng', value: batch?.platformFeeRatePct != null ? `${batch.platformFeeRatePct.toLocaleString('vi-VN')}% doanh thu thực thu` : 'Chưa có dữ liệu' },
                    { label: 'Trừ chi phí khi quyết toán', value: batch ? BASIS[batch.settlementBasis] ?? batch.settlementBasis : 'Chưa có dữ liệu' },
                  ]} />
                </OpPanel>
                <OpAside>
                  <OpFlow steps={[
                    { title: verificationTitle, state: verified ? 'done' : 'now' },
                    { title: 'Xác nhận công bố rủi ro', state: f.me.riskAcknowledged ? 'done' : verified ? 'now' : 'todo' },
                    ...(f.signFirst ? [
                      {
                        title: 'Giữ chỗ và ký hợp đồng', sub: reservation ? `Đang giữ ${formatVnd(reservation.amount)}` : undefined,
                        state: !reservation ? 'todo' as const : reservation.investorSigned ? 'done' as const : 'now' as const,
                      },
                      {
                        title: 'Chuyển khoản', sub: reservation?.paid ? 'Đã nhận tiền, chờ người nuôi ký' : 'Sau khi bạn ký hợp đồng',
                        state: reservation?.paid ? 'done' as const : reservation?.investorSigned ? 'now' as const : 'todo' as const,
                      },
                    ] : [
                      { title: 'Giữ chỗ và chuyển khoản', sub: reservation ? `Đang giữ ${formatVnd(reservation.amount)}` : undefined, state: reservation ? 'now' as const : 'todo' as const },
                      { title: 'Ký hợp đồng', sub: 'Có thể ký trong lúc chờ chuyển khoản' },
                    ]),
                  ]} />

                  {reservation && !(f.signFirst && reservation.paid) && (
                    <OpDl items={[{ label: 'Hết hạn giữ chỗ', value: formatDateTime(reservation.expiresAt) }]} />
                  )}

                  {f.isOpen || reservation ? (
                    <a className="rd-btn rd-btn--primary rd-btn--block" href={contributeHref(f.batchCode)}>
                      <HandCoins size={17} /> {!reservation ? 'Góp vốn vào Lô'
                        : !f.signFirst ? 'Tiếp tục chuyển khoản'
                          : reservation.paid ? 'Xem khoản đang chờ ký' : reservation.investorSigned ? 'Tiếp tục chuyển khoản' : 'Tiếp tục ký hợp đồng'}
                    </a>
                  ) : (
                    <OpNote tone="info">Lô đã hết hạn hoặc đã chốt vốn.</OpNote>
                  )}
                  {f.status === 'Funding' && (
                    <OpBtn variant="ghost" full onClick={() => void openFile(`/api/batches/${enc(f.batchCode)}/contract-preview`)}>
                      <FileText size={17} /> Xem hợp đồng mẫu
                    </OpBtn>
                  )}
                  <p className="rd-muted" style={{ fontSize: 13 }}>Bạn có thể mất toàn bộ số tiền đã góp.</p>
                  <a className="op-link" href={`/batches/${enc(f.batchCode)}`}>Trang công khai của Lô</a>
                </OpAside>
                <BuyCrabs code={f.batchCode} batch={batch} invested={invested} />
              </div>
            </div>
          </>
        )
      }}
    </QueryView>
  )
}
