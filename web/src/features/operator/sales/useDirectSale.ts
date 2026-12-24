/* Khi nào Lô được lập đơn có hoá đơn hoặc đơn hàng cuối. Dùng chung cho tab "Bán có hoá đơn" và nút dẫn tới tab đó ở Tổng quan,
   để nút chỉ hiện khi thật sự có lý do bán: cua dưới chuẩn, đơn mất cọc, hoặc phần dư đã được phép bán (BR-177…182, BR-210, BR-211). */
import type { BatchResponse, DecisionResponse, DirectSaleResponse, PagedResultOfPreorderResponse, SellableCrab, SellingPermissionSummary } from '../../../shared/api/api.gen'
import { useGet } from '../../../shared/ui/console'
import { enc } from './common'

const SELLING = ['Selling', 'Liquidating']

export function useDirectSale(code: string, batch: BatchResponse, enabled = true) {
  const base = `/api/batches/${enc(code)}`
  const at = (path: string) => (enabled ? path : null)
  const isP = batch.batchMode === 'P'
  const permissions = useGet<SellingPermissionSummary>(at(`${base}/selling-permissions`), undefined, { retry: false })
  const sellable = useGet<SellableCrab[]>(at(`${base}/sellable-crabs`))
  const sales = useGet<DirectSaleResponse[]>(at(`${base}/direct-sales`))
  const decisions = useGet<DecisionResponse[]>(isP ? at(`${base}/decisions`) : null)
  const preorders = useGet<PagedResultOfPreorderResponse>(at('/api/operators/me/preorders'), { batchCode: code, pageSize: 100 })

  const crabs = sellable.data ?? []
  const orders = sales.data ?? []
  const canSell = SELLING.includes(batch.status) || Boolean(permissions.data?.canDirectOffPlatformSale)
  const forfeited = (preorders.data?.items ?? []).filter((o) => o.status === 'Forfeited').map((o) => o.orderNo)
  const substandard = crabs.filter((c) => c.isSubstandard).length
  const votePassed = (decisions.data ?? []).some((d) => d.kind === 'SurplusSale' && d.status === 'Passed')
  const finalOrder = orders.find((o) => o.orderType === 'FinalOrder' && o.status !== 'Cancelled')
  const finalDeclined = orders.some((o) => o.orderType === 'FinalOrder' && o.status === 'Cancelled')
  // BR-182, BR-210, BR-211: phần dư chỉ bán khi bên cam kết không mua; lô P cần biểu quyết thông qua; thanh lý sớm thì bán được.
  // Lô không có bên cam kết thu mua thì cua dư tự lên trang mua sỉ theo giá đã khoá; chỉ lập đơn tay khi biểu quyết đã cho bán giá khác.
  const surplusBlocked = batch.status === 'Liquidating' ? null
    : !batch.offtakeBuyer ? votePassed ? null : 'Khách tự đặt trên trang mua sỉ'
      : !finalDeclined ? 'Bên cam kết chưa từ chối'
        : isP && !votePassed ? 'Cần biểu quyết thông qua'
          : null
  // Đã tải xong những gì cần để biết Lô có lý do bán qua đơn có hoá đơn hay không (lỗi quyền bán không chặn kết luận).
  const ready = sellable.isSuccess && sales.isSuccess && preorders.isSuccess && (!isP || decisions.isSuccess) && !permissions.isLoading
  return {
    permissions, sellable, sales, crabs, forfeited, substandard, surplusBlocked, ready,
    needVote: isP && !!batch.offtakeBuyer && finalDeclined && !votePassed && batch.status !== 'Liquidating',
    canInvoice: canSell && crabs.length > 0 && (substandard > 0 || forfeited.length > 0 || !surplusBlocked),
    canFinal: sales.isSuccess && batch.status === 'Selling' && !!batch.offtakeBuyer && !finalOrder && !finalDeclined && crabs.length > 0,
  }
}
