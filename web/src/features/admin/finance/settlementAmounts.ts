import type { SettlementResponse } from '../../../shared/api/api.gen'
import { formatVnd } from '../../../shared/ui/console'
import { operatorPayout, supplierPayout } from './financeModel'

type Amount = { title: string; amount: number; note: string; rows: [string, number][] }
function amount(title: string, value: number, note: string, rows: [string, number][] = []): Amount {
  return { title, amount: value, note, rows }
}

export function settlementAmounts(s: SettlementResponse) {
  const b = s.breakdown
  // Chỉ bán qua web: đơn có hoá đơn và đơn hàng cuối chỉ còn ở Lô cũ, có tiền mới hiện.
  const revenueRows = ([
    ['Đơn đặt trước đã nghiệm thu', b.preOrderRevenue], ['Đơn có hóa đơn (Lô cũ)', b.invoicedSaleRevenue],
    ['Đơn hàng cuối (Lô cũ)', b.finalOrderRevenue], ['Cọc bị mất', b.forfeitedDeposits],
  ] as [string, number][]).filter(([label, value], i) => value !== 0 || i === 0 || label === 'Cọc bị mất')
  return {
    preorders: amount('Đơn đặt trước đã nghiệm thu', b.preOrderRevenue, 'Tiền hàng được ghi nhận khi chốt đơn đặt trước.'),
    invoices: amount('Đơn có hóa đơn (Lô cũ)', b.invoicedSaleRevenue, 'Tiền bán theo hóa đơn, sau khi trừ các lệnh hoàn tiền hàng mua lại đã thành công.'),
    finalOrders: amount('Đơn hàng cuối (Lô cũ)', b.finalOrderRevenue, 'Các đơn hàng cuối đã được ghi vào sổ doanh thu của lô.'),
    deposits: amount('Cọc bị mất', b.forfeitedDeposits, 'Phần cọc lô được giữ khi khách bỏ cọc.'),
    revenue: amount('Doanh thu thực thu', s.actualRevenue, 'Tổng tiền hàng đã ghi nhận và tiền cọc lô được giữ.', revenueRows),
    fee: amount('Phí nền tảng', b.platformFee, `Doanh thu thực thu × ${b.platformFeeRatePct}% theo tỷ lệ đã chốt của lô.`, [['Doanh thu tính phí', s.actualRevenue]]),
    cost: amount(b.mode === 'T' ? 'Giá vốn mua cua và chi phí trực tiếp' : 'Chi phí trừ', s.lockedStandardCost,
      b.mode === 'T' ? 'Giá vốn theo khối lượng cua đã nghiệm thu (kg) nhân đơn giá mua mỗi kg, cộng chi phí trực tiếp có chứng từ. Chi phí giống đã nằm trong giá vốn.'
      : b.isLiquidation ? 'Khi thanh lý sớm, lấy số lớn hơn giữa chi có chứng từ và tiền đã giải ngân, tối đa bằng chi phí chuẩn.'
      : b.basis === 'ActualCost' ? 'Tổng chi phí phát sinh có chứng từ của lô.'
      : 'Chi phí chuẩn mỗi con nhân với số con được cấp vốn. Đây là định mức dùng khi quyết toán.',
      b.isLiquidation ? [['Chi phí chuẩn tối đa', b.standardCostDeductible], ['Đã giải ngân', b.disbursedTotal], ['Chi có chứng từ', b.actualCostTotal]] : []),
    pool: amount(b.mode === 'T' ? 'Kết quả thương vụ' : 'Còn lại sau phí và chi phí', s.revenuePool,
      'Các khoản trừ mang dấu âm trong phép tính.', b.mode === 'T'
        ? [['Doanh thu thực thu', s.actualRevenue], ['Giá vốn và chi phí trực tiếp', -s.lockedStandardCost]]
        : [['Doanh thu thực thu', s.actualRevenue], ['Phí nền tảng', -b.platformFee], ['Chi phí được trừ', -s.lockedStandardCost]]),
    remuneration: amount('Thù lao người nuôi', s.operatorRemuneration, s.revenuePool > 0
      ? `Lấy ${s.operatorSharePct}% phần còn lại sau phí và chi phí theo bậc tỷ lệ sống của lô.` : 'Thù lao bằng 0 khi phần còn lại sau khi trừ chi phí bằng 0 hoặc âm.', [['Còn lại sau phí và chi phí', s.revenuePool]]),
    share: amount('Phần chia cho nhà đầu tư', s.distributable, 'Phần còn lại sau khi trừ thù lao người nuôi, phân bổ theo vốn góp.',
      [['Còn lại sau phí và chi phí', s.revenuePool], ['Thù lao người nuôi', -s.operatorRemuneration]]),
    investor: amount('Nhà đầu tư thực nhận', s.totalNetPayout, 'Mỗi nhà đầu tư nhận vốn hoàn cộng phần lãi hoặc trừ phần lỗ được phân bổ.' + (s.lines.some((l) => l.debtOffset) ? ' Người còn nợ tiền cua của Lô thì bị trừ khoản đó.' : '')),
    operator: amount('Người nuôi nhận', operatorPayout(s), `Đơn vị nhận: ${s.operatorName}.`, [
      ['Thù lao', s.operatorRemuneration], ['Chi phí chưa giải ngân', b.undisbursedCost],
      ...(s.uncoveredLoss > 0 ? [['Bù lỗ từ phần chưa giải ngân', -Math.min(b.undisbursedCost, s.uncoveredLoss)] as [string, number]] : []),
      ['Phụ phí giao hàng đã thu', b.collectedDeliveryFees ?? 0],
    ]),
    commission: amount('Hoa hồng của nền tảng', b.commissionAmount,
      `Doanh thu tiền hàng ${formatVnd(s.orderRevenue)} × ${b.commissionPct ?? 0}%. Cọc bị mất được hạch toán riêng.`),
    delivery: amount('Phụ phí giao hàng đã thu', b.collectedDeliveryFees ?? 0, 'Tổng phụ phí giao hàng trên hóa đơn còn hiệu lực của lô.'),
    supplier: amount('Trả nhà cung cấp', supplierPayout(s), 'Tiền bán còn lại sau hoa hồng cộng phụ phí giao hàng đã thu.',
      [['Doanh thu thực thu', s.actualRevenue], ['Hoa hồng', -b.commissionAmount], ['Phụ phí giao hàng đã thu', b.collectedDeliveryFees ?? 0]]),
  }
}

export type AmountKey = keyof ReturnType<typeof settlementAmounts>
