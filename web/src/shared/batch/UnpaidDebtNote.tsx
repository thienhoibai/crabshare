import type { UnpaidDebtSummary } from '../api/api.gen'
import { OpNote, formatVnd } from '../ui/console'

/** Tiền hàng đã giao mà người mua quá hạn chưa trả. Không chặn quyết toán, chỉ cho trại và Admin biết còn thu được hay không. */
export function UnpaidDebtNote({ debt }: { debt?: UnpaidDebtSummary | null }) {
  if (!debt) return null
  const fromPayout = debt.investorAmount ?? 0
  return (
    <OpNote tone="warn">
      Người mua còn nợ {formatVnd(debt.amount)} ({debt.orders} đơn), chưa tính vào doanh thu Lô.{' '}
      {debt.payable ? 'Họ trả được trên trang đơn của mình tới khi Lô công bố quyết toán.' : 'Lô đã công bố quyết toán nên web không thu khoản này nữa.'}
      {debt.payable && fromPayout > 0 && ` Trong đó ${formatVnd(fromPayout)} là của nhà đầu tư góp vốn vào Lô này: không trả thì trừ vào tiền chia của họ khi quyết toán.`}
    </OpNote>
  )
}
