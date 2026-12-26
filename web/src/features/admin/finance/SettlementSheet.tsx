/* Bảng tính quyết toán theo BR v1.5 cho ba phương thức Lô P, T, A và các dòng nhà đầu tư (chỉ Lô P).
   Mọi số lấy từ SettlementResponse và SettlementBreakdown; trang không tự tính lại.
   Lô P: còn lại = doanh thu − phí nền tảng − chi phí trừ (BR-187, BR-188); thù lao theo bậc tỷ lệ sống (BR-191); lỗ vượt vốn do người nuôi chịu (BR-196).
   Lô T: kết quả thương vụ của nền tảng (BR-200). Lô A: hoa hồng trên hàng đã thu tiền, còn lại trả nhà cung cấp (BR-201). */
import type { SettlementResponse } from '../../../shared/api/api.gen'
import { lostText } from '../../../shared/settlement/lostText'
import { Money, OpKv, OpMore, OpNote, OpPanel, OpTable, StatusBadge, formatDateTime, formatVnd } from '../../../shared/ui/console'
import { Cell, extraLabel, formatNumber } from '../quality/shared'
import { sum, supplierPayout } from './financeModel'
import { settlementAmounts, type AmountKey } from './settlementAmounts'

type Row = { kind: 'head'; label: string } | {
  kind?: 'sub' | 'total'; label: string; note?: string; amount: number; minus?: boolean; detail: AmountKey
}

function Sheet({ rows, amounts, onDetail }: { rows: Row[]; amounts: ReturnType<typeof settlementAmounts>; onDetail: (key: AmountKey) => void }) {
  return (
    <div className="op-tablewrap">
      <table className="ab-sheet">
        <tbody>
          {rows.map((r, i) => (r.kind === 'head' ? (
            <tr key={i} className="is-head"><th colSpan={2} scope="colgroup">{r.label}</th></tr>
          ) : (
            <tr key={i} className={r.kind ? `is-${r.kind}` : undefined}>
              <th scope="row">{r.label}{r.note && <small>{r.note}</small>}</th>
              <td><button type="button" className="settlement-amount" aria-haspopup="dialog"
                aria-label={`Xem cách tính · ${r.label}`} title={amounts[r.detail].note}
                onClick={() => onDetail(r.detail)}>{r.minus && r.amount ? `− ${formatVnd(r.amount)}` : formatVnd(r.amount)}</button></td>
            </tr>
          )))}
        </tbody>
      </table>
    </div>
  )
}

export function SettlementSheet({ s, onDetail }: { s: SettlementResponse; onDetail: (key: AmountKey) => void }) {
  const b = s.breakdown
  const pct = (value: number | null) => (value === null ? undefined : `${formatNumber(value)}%`)
  const revenue: Row[] = [
    { kind: 'head', label: 'Doanh thu' },
    { kind: 'sub', detail: 'preorders', label: 'Đơn đặt trước đã nghiệm thu', amount: b.preOrderRevenue },
    // Chỉ bán qua web: hai dòng này chỉ còn ở Lô cũ đã có đơn bán ngoài web.
    ...(b.invoicedSaleRevenue ? [{ kind: 'sub', detail: 'invoices', label: 'Đơn có hoá đơn (Lô cũ)', amount: b.invoicedSaleRevenue } as Row] : []),
    ...(b.finalOrderRevenue ? [{ kind: 'sub', detail: 'finalOrders', label: 'Đơn hàng cuối (Lô cũ)', amount: b.finalOrderRevenue } as Row] : []),
    { kind: 'sub', detail: 'deposits', label: 'Cọc bị mất', amount: b.forfeitedDeposits },
    { kind: 'total', detail: 'revenue', label: 'Doanh thu thực thu', amount: s.actualRevenue },
  ]
  const rows: Row[] = b.mode === 'P' ? [
    ...revenue,
    { kind: 'head', label: 'Trừ' },
    { detail: 'fee', label: 'Phí nền tảng', note: pct(b.platformFeeRatePct), amount: b.platformFee, minus: true },
    { detail: 'cost', label: 'Chi phí trừ', note: b.isLiquidation ? 'Thanh lý sớm' : extraLabel('basis', b.basis), amount: s.lockedStandardCost, minus: true },
    { kind: 'total', detail: 'pool', label: 'Còn lại sau phí và chi phí', amount: s.revenuePool },
    { kind: 'head', label: 'Chia' },
    { detail: 'remuneration', label: 'Thù lao người nuôi', note: s.revenuePool > 0 ? `${formatNumber(s.operatorSharePct)}% · tỷ lệ sống ${pct(b.survivalRatePct) ?? 'chưa có'}` : undefined, amount: s.operatorRemuneration, minus: true },
    { kind: 'total', detail: 'share', label: 'Phần chia cho nhà đầu tư', amount: s.distributable },
  ] : b.mode === 'T' ? [
    ...revenue,
    { kind: 'head', label: 'Trừ' },
    { detail: 'cost', label: 'Giá vốn mua cua và chi phí trực tiếp', amount: s.lockedStandardCost, minus: true },
    { kind: 'total', detail: 'pool', label: 'Kết quả thương vụ', amount: s.revenuePool },
  ] : [
    ...revenue,
    { kind: 'head', label: 'Chia' },
    { detail: 'commission', label: 'Hoa hồng của nền tảng', note: pct(b.commissionPct ?? 0), amount: b.commissionAmount, minus: true },
    ...(b.collectedDeliveryFees ? [{ detail: 'delivery' as const, label: 'Phụ phí giao hàng đã thu', amount: b.collectedDeliveryFees }] : []),
    { kind: 'total', detail: 'supplier', label: 'Trả nhà cung cấp', amount: supplierPayout(s) },
  ]

  return (
    <OpPanel>
      {b.mode === 'P' && s.revenuePool < 0 && (
        <OpNote tone="danger">
          Lô không đủ bù chi phí: nhà đầu tư chịu phần thiếu theo tỷ lệ vốn, tối đa bằng vốn đã góp.
          {s.uncoveredLoss > 0 && ` Người nuôi chịu ${formatVnd(s.uncoveredLoss)} vượt tổng vốn.`}
        </OpNote>
      )}
      <Sheet rows={rows} amounts={settlementAmounts(s)} onDetail={onDetail} />
      <OpMore label="Số liệu đối chiếu">
        <OpKv items={b.mode === 'P' ? [
          { label: 'Chi phí chuẩn của Lô', value: formatVnd(b.standardCostDeductible) },
          { label: 'Chi phí thực tế có chứng từ', value: formatVnd(b.actualCostTotal) },
          { label: 'Đã giải ngân theo mốc', value: formatVnd(b.disbursedTotal) },
          { label: 'Chi phí chuẩn chưa giải ngân', value: formatVnd(b.undisbursedCost) },
          { label: 'Chi phí loại do lỗi người nuôi (gồm ngày nuôi quá hạn)', value: formatVnd(b.excludedFaultCost) },
          { label: 'Đã hoàn cho khách', value: formatVnd(b.customerRefunds) },
          { label: 'Cua nhận đạt kiểm đầu vào', value: `${b.receivedCount} con` },
          { label: 'Cua chết', value: `${b.deadCount} con` },
          ...(b.lostCount ? [{ label: 'Cua thất thoát', value: lostText(b) }] : []),
        ] : [
          { label: 'Chi phí thực tế có chứng từ', value: formatVnd(b.actualCostTotal) },
          { label: 'Đã hoàn cho khách', value: formatVnd(b.customerRefunds) },
          { label: 'Cua nhận đạt kiểm đầu vào', value: `${b.receivedCount} con` },
          { label: 'Cua chết', value: `${b.deadCount} con` },
          ...(b.lostCount ? [{ label: 'Cua thất thoát', value: lostText(b) }] : []),
        ]} />
      </OpMore>
      {s.auditAnchors.length > 0 && (
        <OpMore label="Mã neo nhật ký kiểm toán" count={s.auditAnchors.length}>
          <OpTable
            rows={s.auditAnchors}
            rowKey={(a) => a.auditId}
            columns={[
              { key: 'milestone', header: 'Mốc', cell: (a) => <Cell main={a.milestone} sub={`${formatDateTime(a.occurredAt)} · dòng ${a.auditId}`} /> },
              { key: 'hash', header: 'Mã băm', cell: (a) => <span className="op-mono ab-wrap">{a.rowHash}</span> },
            ]}
          />
        </OpMore>
      )}
    </OpPanel>
  )
}

export function InvestorLines({ s }: { s: SettlementResponse }) {
  const paying = s.lines.some((l) => l.payoutStatus)
  const debtTotal = sum(s.lines.map((l) => l.debtOffset ?? 0))
  const shared = s.lines.some((l) => l.inKindKg || l.distributionOffset)
  return (
    <OpPanel title={`${s.investorCount} nhà đầu tư`} subtitle={s.taxNotice}>
      {s.reconciliationDifference !== 0 && (
        <OpNote tone="danger">Tổng các dòng lệch {formatVnd(Math.abs(s.reconciliationDifference))} so với phần chia. Hãy tính lại bảng.</OpNote>
      )}
      <OpTable
        rows={s.lines}
        rowKey={(l) => l.settlementLineId}
        empty="Bảng này chưa có dòng nhà đầu tư nào"
        columns={[
          { key: 'name', header: 'Nhà đầu tư', cell: (l) => l.investorName },
          { key: 'capital', header: 'Vốn đã chốt', num: true, cell: (l) => <Money value={l.capitalReturn} /> },
          { key: 'share', header: 'Phần chia', num: true, cell: (l) => <span className={l.profitShare < 0 ? 'op-danger' : undefined}><Money value={l.profitShare} /></span> },
          ...(debtTotal > 0 ? [{ key: 'debt', header: 'Trừ tiền cua còn nợ', num: true, cell: (l: SettlementResponse['lines'][number]) => <Money value={l.debtOffset ? -l.debtOffset : 0} /> }] : []),
          ...(shared ? [{ key: 'kind', header: 'Cua được chia', num: true, cell: (l: SettlementResponse['lines'][number]) => (l.inKindKg ? `${formatNumber(l.inKindKg)} kg` : '—') },
            { key: 'even', header: 'Bù chênh lệch chia cua', num: true, cell: (l: SettlementResponse['lines'][number]) => <Money value={l.distributionOffset ?? 0} /> }] : []),
          { key: 'net', header: 'Thực nhận', num: true, cell: (l) => <b><Money value={l.netPayout} /></b> },
          ...(paying ? [{ key: 'pay', header: 'Chi trả', cell: (l: SettlementResponse['lines'][number]) => (l.payoutStatus ? <StatusBadge kind="instruction" value={l.payoutStatus} /> : '—') }] : []),
        ]}
        foot={s.lines.length > 1 ? (
          <tr>
            <th scope="row">Tổng</th>
            <td className="is-num"><Money value={s.totalCapital} /></td>
            <td className="is-num"><Money value={sum(s.lines.map((l) => l.profitShare))} /></td>
            {debtTotal > 0 && <td className="is-num"><Money value={-debtTotal} /></td>}
            {shared && <><td /><td className="is-num"><Money value={sum(s.lines.map((l) => l.distributionOffset ?? 0))} /></td></>}
            <td className="is-num"><b><Money value={s.totalNetPayout} /></b></td>
            {paying && <td />}
          </tr>
        ) : undefined}
      />
    </OpPanel>
  )
}
