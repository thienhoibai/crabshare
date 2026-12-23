/* Mục Bao tiêu trong trang một Lô tôi đã góp: đặt mua trước cua của chính Lô này (tuỳ chọn), đơn của Lô và các chuyến giao.
   Lô đã góp thì đặt được, số con còn lại: GET /api/batches/{code}/availability, đơn: GET /api/preorders?kind=Offtake. */
import { OpNote } from '../../../shared/ui/console'
import { OrdersBoard } from '../../customer/MyOrdersPage'
import { BatchDeliveries } from '../../customer/DeliveriesPage'
import { BuyCrabs } from '../BuyCrabs'

export function OfftakeTab({ code, invested, mine, open }: { code: string; invested: boolean; mine: number; open: boolean }) {
  return (
    <div className="inv-offtake-tab">
      {mine > 0 && !open
        ? <OpNote tone="info">Bạn đã bao tiêu {mine} con của Lô này. Lô đã chốt vốn nên không nhận thêm đơn bao tiêu.</OpNote>
        : <>
          <OpNote tone="info">Bao tiêu là tuỳ chọn: bạn đã góp vốn vào Lô này thì được đặt mua trước cua của đúng Lô này, không đặt cũng không sao.</OpNote>
          <BuyCrabs code={code} invested={invested} />
        </>}
      <OrdersBoard batchCode={code} empty={null} />
      <BatchDeliveries batchCode={code} />
    </div>
  )
}
