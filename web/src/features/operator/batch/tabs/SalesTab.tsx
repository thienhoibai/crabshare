/* Mục "Bán có hoá đơn" của một Lô: bốn con số, nút lập đơn chỉ hiện khi có lý do bán áp dụng được (cua dưới chuẩn, đơn mất cọc, phần dư),
   khối đơn hàng cuối chỉ hiện khi Lô đang bán và có bên cam kết, danh sách đơn; cua còn bán được gấp lại.
   GET /api/batches/{code}/sellable-crabs, /direct-sales; POST /invoiced-sales, /final-order; POST /api/direct-sales/{orderNo}/cancel (BR-177…182). */
import { useState } from 'react'
import { Ban, HandCoins, QrCode, Receipt } from '../../../../shared/ui/icons'
import type { DirectSaleResponse } from '../../../../shared/api/api.gen'
import {
  Money, OpBadge, OpBtn, OpEmpty, OpFacts, OpLoading, OpMore, OpNote, OpPanel, OpTable, QueryView, StatusBadge, formatDate, formatVnd,
} from '../../../../shared/ui/console'
import { CancelSaleDialog, DirectSaleDetail, FinalOrderDialog, InvoicedSaleDialog } from '../../sales/DirectSaleDialogs'
import { batchHref, fmtKg } from '../../sales/common'
import { useDirectSale } from '../../sales/useDirectSale'
import '../../sales/sales.css'
import type { BatchTabProps } from '../types'
import { useSizeName, useSpecName } from '../../../../shared/api/useSizeName'
import { shortCode } from '../../../../shared/lib/shortCode'

function reconcileBadge(status: string | null | undefined) {
  if (!status) return null
  if (status === 'Reconciled') return <OpBadge tone="ok">Đã đối soát</OpBadge>
  if (status === 'PaidPendingEvidence') return <OpBadge tone="warn">Đã thu · chờ bằng chứng</OpBadge>
  if (status === 'DeliveredPendingPayment') return <OpBadge tone="info">Đã giao · chờ tiền</OpBadge>
  if (status === 'PendingAdminReview') return <OpBadge tone="danger">Lệch · chờ Admin</OpBadge>
  return <OpBadge tone="mute">{status}</OpBadge>
}

export default function SalesTab({ code, batch }: BatchTabProps) {
  const sizeName = useSizeName(batch.crabType)
  const { specName } = useSpecName()
  const { permissions, sellable, sales, crabs, forfeited, substandard, surplusBlocked, needVote, canInvoice, canFinal } = useDirectSale(code, batch)
  const [dialog, setDialog] = useState<'invoiced' | 'final' | null>(null)
  const [view, setView] = useState<string | null>(null)
  const [cancel, setCancel] = useState<DirectSaleResponse | null>(null)

  return (
    <QueryView query={sales}>
      {(orders) => {
        const listed = batch.status === 'Selling' && !batch.offtakeBuyer
        if (sellable.isPending) return <OpLoading />
        if (orders.length === 0 && crabs.length === 0) return <OpEmpty title="Chưa có cua đã duyệt hạng để bán" />
        return (
          <>
            <OpFacts items={[
              { label: 'Cua còn bán được', value: `${crabs.length} con`, tone: 'info' },
              { label: 'Loại 2 và ngoài cỡ', value: `${substandard} con`, tone: substandard ? 'warn' : undefined },
              { label: 'Đơn chờ thu tiền', value: orders.filter((o) => o.status === 'PendingPayment').length },
              { label: 'Đã thu từ đơn có hoá đơn', value: formatVnd(orders.filter((o) => o.status === 'Completed').reduce((n, o) => n + o.totalAmount, 0)), tone: 'ok' },
            ]} />

            {permissions.data?.blockedReason && <OpNote tone="warn">{permissions.data.blockedReason}</OpNote>}
            {permissions.data?.salesCloseAt && batch.status === 'Selling' && (
              <OpNote tone="info">Hạn đóng bán sỉ 14 ngày: <b>{formatDate(permissions.data.salesCloseAt)}</b>.</OpNote>
            )}
            {needVote && <OpNote tone="danger">Bên cam kết không mua. <a className="op-link" href={batchHref(code, 'money')}>Mở biểu quyết bán phần dư</a></OpNote>}

            {listed && crabs.length > 0 && <OpNote tone="info">Cua còn lại đang bán trên trang mua sỉ theo giá đã khoá. Đơn khách đặt nằm ở mục giao hàng của Lô.</OpNote>}

            {(canInvoice || canFinal) && (
              <div className="op-inline">
                {canInvoice && <OpBtn onClick={() => setDialog('invoiced')}><Receipt size={17} /> Lập đơn có hoá đơn</OpBtn>}
                {canFinal && <OpBtn variant="ghost" onClick={() => setDialog('final')}><HandCoins size={17} /> Đơn hàng cuối cho {batch.offtakeBuyer?.legalName}</OpBtn>}
              </div>
            )}

            {orders.length > 0 && (
              <OpPanel title="Đơn đã lập">
                <OpTable
                  rows={orders}
                  rowKey={(o) => o.orderNo}
                  columns={[
                    {
                      key: 'no', header: 'Đơn', cell: (o) => (
                        <>
                          <StatusBadge kind={o.saleReason ? 'saleReason' : 'orderType'} value={o.saleReason ?? o.orderType} />
                          <span className="os-sub">Đơn <span className="op-mono">{shortCode(o.orderNo)}</span> · {formatDate(o.placedAt)}</span>
                        </>
                      ),
                    },
                    { key: 'buyer', header: 'Bên mua', cell: (o) => o.buyerName },
                    { key: 'qty', header: 'Số lượng', num: true, cell: (o) => <>{o.crabs} con<span className="os-sub">{fmtKg(o.kg)}</span></> },
                    { key: 'total', header: 'Tiền hàng', num: true, cell: (o) => <><b><Money value={o.totalAmount} /></b><span className="os-sub">{formatVnd(o.pricePerKg)} / kg</span></> },
                    { key: 'status', header: 'Trạng thái', cell: (o) => <span className="op-inline"><StatusBadge kind="order" value={o.status} />{reconcileBadge(o.reconciliationStatus)}</span> },
                    {
                      key: 'act', header: '', cell: (o) => (
                        <div className="os-cellbtns">
                          <OpBtn sm variant="ghost" onClick={() => setView(o.orderNo)}><QrCode size={15} /> {o.status === 'PendingPayment' ? 'Mã thanh toán' : 'Xem'}</OpBtn>
                          {o.status === 'PendingPayment' && <OpBtn sm variant="ghost" onClick={() => setCancel(o)} aria-label={o.orderType === 'FinalOrder' ? 'Bên cam kết không mua' : 'Huỷ đơn'} title={o.orderType === 'FinalOrder' ? 'Bên cam kết không mua' : 'Huỷ đơn'}><Ban size={15} /></OpBtn>}
                        </div>
                      ),
                    },
                  ]}
                />
              </OpPanel>
            )}

            {crabs.length > 0 && (
              <OpMore label="Cua còn bán được" count={crabs.length}>
                <OpTable
                  rows={crabs}
                  rowKey={(c) => c.crabCode}
                  columns={[
                    { key: 'code', header: 'Mã cua', cell: (c) => <b className="op-mono">{shortCode(c.crabCode)}</b> },
                    { key: 'grade', header: 'Khoảng cân và hạng', cell: (c) => <span className="op-inline">{c.finalSize && <OpBadge tone={c.finalSize === 'OUT' ? 'warn' : 'mute'}>{sizeName(c.finalSize)}</OpBadge>}{c.finalGrade === 'BELOW' ? <OpBadge tone="warn">Loại 2</OpBadge> : <StatusBadge kind="gradeCode" value={c.finalGrade} />}</span> },
                    { key: 'spec', header: 'Quy cách', cell: (c) => (!c.isSubstandard && specName(c.specCode)) || '—' },
                    { key: 'weight', header: 'Khối lượng', num: true, cell: (c) => (c.weightG === null ? '—' : `${c.weightG} g`) },
                    { key: 'stock', header: 'Tồn', cell: (c) => <StatusBadge kind="crabInventory" value={c.inventoryStatus} /> },
                  ]}
                />
              </OpMore>
            )}

            {dialog === 'invoiced' && <InvoicedSaleDialog code={code} sizeName={sizeName} crabs={crabs} forfeitedOrders={forfeited} surplusBlocked={surplusBlocked} onClose={() => setDialog(null)} />}
            {dialog === 'final' && <FinalOrderDialog batch={batch} crabs={crabs} onClose={() => setDialog(null)} />}
            {view && <DirectSaleDetail orderNo={view} batchCode={code} onClose={() => setView(null)} />}
            {cancel && <CancelSaleDialog order={cancel} onClose={() => setCancel(null)} />}
          </>
        )
      }}
    </QueryView>
  )
}
