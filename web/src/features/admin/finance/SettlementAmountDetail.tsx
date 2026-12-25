import type { SettlementResponse, SettlementSourcesResponse } from '../../../shared/api/api.gen'
import { Money, OpDl, OpModal, OpTable, QueryView, formatDate, formatDateTime, formatVnd, label, useGet } from '../../../shared/ui/console'
import { settlementAmounts, type AmountKey } from './settlementAmounts'
import './settlementAmounts.css'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

const sourceTypes = {
  preorders: 'PreOrderDelivered', invoices: 'InvoicedSale', finalOrders: 'FinalOrder', deposits: 'ForfeitedDeposit',
}

function Costs({ s, sources }: { s: SettlementResponse; sources: SettlementSourcesResponse }) {
  const b = s.breakdown
  const standard = b.mode === 'P' && (b.basis !== 'ActualCost' || b.isLiquidation)
  const documents = sources.documentedCosts.filter(c => b.mode !== 'T' || c.category !== 'Seed')
  return <>
    {standard && <>
      <h4>Định mức của lô</h4>
      {sources.unitCost !== null && <p>{sources.fundedQuantity} con × {formatVnd(sources.unitCost)}/con = <strong>{formatVnd(sources.fundedQuantity * sources.unitCost)}</strong></p>}
      {sources.plannedCosts.length ? <>
        <p>Đơn giá chuẩn được làm tròn lên từ tổng dự toán chia cho {sources.plannedQuantity} con theo kế hoạch.</p>
        <ul className="settlement-source-list">{sources.plannedCosts.map((c, i) =>
          <li key={i}><span>{c.description || label('costCategory', c.category)}</span><b>{formatVnd(c.amount)}</b></li>)}</ul>
        <p>Tổng dự toán đã khóa: <strong>{formatVnd(sources.plannedCosts.reduce((v, c) => v + c.amount, 0))}</strong></p>
      </> : <p>Hồ sơ lô chưa có bảng kê hạng mục định mức đã khóa.</p>}
      {sources.unitCost !== null && sources.fundedQuantity * sources.unitCost !== b.standardCostDeductible &&
        <p role="note">Định mức trong hồ sơ hiện tại khác số chuẩn {formatVnd(b.standardCostDeductible)} đã lưu khi tính bảng.</p>}
    </>}
    {(!standard || b.isLiquidation || documents.length > 0) && <>
      <h4>Chi phí thực tế có chứng từ</h4>
      {standard && !b.isLiquidation && <p>Chứng từ dưới đây để đối chiếu. Số tiền trừ trên bảng đã tính theo định mức ở trên.</p>}
      {documents.length ? <ul className="settlement-source-list">{documents.map((c, i) =>
        <li key={i}><span>{c.description || label('costCategory', c.category)}<small>{c.reference} · {formatDate(c.incurredOn)}</small></span><b>{formatVnd(c.amount)}</b></li>
      )}</ul> : <p>Chưa có chi phí kèm chứng từ trong hồ sơ lô.</p>}
      {b.mode === 'T' && <><h4>Giá vốn theo phiếu mua</h4>{sources.purchases.length ? <OpDl items={sources.purchases.map(p => ({
        label: `${shortCode(p.poNo)} · ${(p.acceptedWeightG / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 6 })} kg × ${formatVnd(p.unitPrice)}/kg`,
        value: p.amount === undefined ? 'Chưa có số tiền' : formatVnd(p.amount),
      }))} /> : <p>Chưa có phiếu mua cua cho lô.</p>}</>}
    </>}
  </>
}

function Revenue({ amountKey, s, sources }: { amountKey: AmountKey; s: SettlementResponse; sources: SettlementSourcesResponse }) {
  const kind = sourceTypes[amountKey as keyof typeof sourceTypes]
  const rows = sources.revenue.filter(r => !kind || r.sourceType === kind)
  const total = rows.reduce((v, r) => v + r.amount, 0)
  return <>
    <h4>Các đơn và khoản hoàn trong sổ doanh thu</h4>
    <ul className="settlement-source-list">{rows.map((r, i) =>
      <li key={i}><span>{r.amount < 0 ? 'Hoàn tiền' : r.debtCollected ? 'Trả nợ đơn' : r.debtOffset ? 'Trừ nợ vào tiền chia, đơn' : 'Đơn'} {shortCode(r.orderNo)}<small>{formatDateTime(r.recordedAt)}</small></span><b>{formatVnd(r.amount)}</b></li>
    )}</ul>
    {!rows.length && <p>Chưa có dòng doanh thu thuộc mục này.</p>}
    {total !== settlementAmounts(s)[amountKey].amount && <p role="note">Tổng theo sổ hiện tại là {formatVnd(total)}. Số trên đầu là số của bảng quyết toán đang xem.</p>}
  </>
}

export function SettlementAmountDetail({ s, amountKey, onClose }: { s: SettlementResponse; amountKey: AmountKey; onClose: () => void }) {
  const detail = settlementAmounts(s)[amountKey]
  const needsSources = amountKey === 'cost' || amountKey === 'revenue' || Object.hasOwn(sourceTypes, amountKey)
  const sources = useGet<SettlementSourcesResponse>(needsSources ? `/api/admin/settlements/${s.settlementId}/sources` : null)
  return <OpModal title={detail.title} sub={<><LotName code={s.batchCode} /> · Bảng lần {s.revisionNo}</>} onClose={onClose}>
    <div className="settlement-explanation">
      <strong className="settlement-explanation__total">{formatVnd(detail.amount)}</strong>
      <p>{detail.note}</p>
      {detail.rows.length > 0 && <OpDl items={detail.rows.map(([name, value]) => ({ label: name, value: formatVnd(value) }))} />}
      {needsSources && <QueryView query={sources}>{data => amountKey === 'cost'
        ? <Costs s={s} sources={data} /> : <Revenue amountKey={amountKey} s={s} sources={data} />}</QueryView>}
      {amountKey === 'investor' && <div className="settlement-investors"><OpTable rows={s.lines} rowKey={l => l.settlementLineId} empty="Bảng chưa có nhà đầu tư." columns={[
        { key: 'investor', header: 'Nhà đầu tư', cell: l => l.investorName },
        { key: 'capital', header: 'Vốn góp', num: true, cell: l => <Money value={l.capitalReturn} /> },
        { key: 'share', header: 'Lãi / lỗ', num: true, cell: l => <Money value={l.profitShare} /> },
        ...(s.lines.some(l => l.debtOffset) ? [{ key: 'debt', header: 'Trừ tiền cua còn nợ', num: true, cell: (l: SettlementResponse['lines'][number]) => <Money value={l.debtOffset ? -l.debtOffset : 0} /> }] : []),
        { key: 'net', header: 'Thực nhận', num: true, cell: l => <><b><Money value={l.netPayout} /></b>{l.payoutStatus && <small className="os-sub">{label('instruction', l.payoutStatus)}</small>}</> },
      ]} /></div>}
    </div>
  </OpModal>
}
