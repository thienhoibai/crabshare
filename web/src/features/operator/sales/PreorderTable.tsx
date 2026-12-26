import { useState } from 'react'
import type { PreorderResponse } from '../../../shared/api/api.gen'
import { Money, OpKv, OpModal, OpTable, StatusBadge, formatDate, formatDateTime } from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { batchHref, fmtKg, fmtNum } from './common'
import './sales.css'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

export function PreorderTable({ rows, showBatch = false, empty = 'Chưa có đơn đặt trước nào' }: { rows: PreorderResponse[]; showBatch?: boolean; empty?: string }) {
  const { specName } = useSpecName()
  const [orderNo, setOrderNo] = useState<string | null>(null)
  const selected = rows.find(o => o.orderNo === orderNo)
  return (
    <>
      <OpTable
        rows={rows}
        rowKey={(o) => o.orderNo}
        empty={empty}
        onRowClick={o => setOrderNo(o.orderNo)}
        columns={[
          {
            key: 'no', header: 'Đơn', cell: (o) => (
              <>
                <button type="button" className="os-order-link op-mono" aria-haspopup="dialog" onClick={e => {
                  e.stopPropagation()
                  setOrderNo(o.orderNo)
                }}>{shortCode(o.orderNo)}</button>
                <span className="os-sub">Đặt lúc {formatDateTime(o.placedAt)}{showBatch && <> · <LotName code={o.batchCode} /></>}</span>
                <span className="os-sub">{o.deliveryDistanceKm == null ? 'Khoảng cách chưa ghi nhận' : `Cách trại ≈ ${fmtNum(o.deliveryDistanceKm, 'km')}`}{o.outsideRadius && ' · Giao xa'}</span>
              </>
            ),
          },
          {
            key: 'lines', header: 'Quy cách', cell: (o) => (
              <div className="os-lines">
                {o.lines.map((l) => <span key={l.lineId}>{specName(l.specCode, l.specName)}: <b>{l.convertedCrabs} con</b></span>)}
              </div>
            ),
          },
          { key: 'value', header: 'Giá trị ước tính', num: true, cell: (o) => <Money value={o.estimatedValue} /> },
          { key: 'deposit', header: 'Đặt cọc', num: true, cell: (o) => <><Money value={o.depositAmount} /><span className="os-sub">{o.depositedAt ? 'Đã cọc' : 'Chưa cọc'}</span></> },
          {
            key: 'tranches', header: 'Đợt giao', cell: (o) => o.tranches.length === 0 ? '—' : (
              <div className="os-lines">
                {o.tranches.map((t) => <span key={t.trancheId}>Đợt {t.seq} · {formatDate(t.dueDate)}</span>)}
              </div>
            ),
          },
          { key: 'status', header: 'Trạng thái', cell: (o) => <><StatusBadge kind="order" value={o.status} />{o.cancelReason && <span className="os-sub">{o.cancelReason}</span>}{!!o.unpaidDebt && <span className="os-sub op-danger">Còn nợ <Money value={o.unpaidDebt} /></span>}</> },
        ]}
      />
      {selected && <PreorderDetails order={selected} showBatchLink={showBatch} onClose={() => setOrderNo(null)} />}
    </>
  )
}

function PreorderDetails({ order: o, showBatchLink, onClose }: { order: PreorderResponse; showBatchLink: boolean; onClose: () => void }) {
  const { specName } = useSpecName()
  const specNames = new Map(o.lines.map(l => [l.specCode, specName(l.specCode, l.specName)]))
  return (
    <OpModal wide title={`Đơn ${shortCode(o.orderNo)}`} sub={<><LotName code={o.batchCode} /> · Đặt lúc {formatDateTime(o.placedAt)}</>} onClose={onClose}>
      <div className="op-stack">
        <OpKv items={[
          { label: 'Địa chỉ nhận đã chốt', value: o.deliveryAddress || 'Chưa ghi nhận' },
          { label: 'Bán kính từ trại tới nơi nhận', value: o.deliveryDistanceKm == null ? 'Chưa ghi nhận' : fmtNum(o.deliveryDistanceKm, 'km') },
          { label: 'Trạng thái đơn', value: <StatusBadge kind="order" value={o.status} /> },
          { label: 'Giá trị ước tính', value: <Money value={o.estimatedValue} /> },
          { label: `Tiền cọc ${o.depositRatePct}%`, value: <><Money value={o.depositAmount} /><span className="os-sub">{o.depositedAt ? `Đã cọc lúc ${formatDateTime(o.depositedAt)}` : 'Chưa cọc'}</span></> },
          ...(o.deliveryFeeTotal ? [{ label: 'Tổng phụ phí giao xa đã chốt', value: <Money value={o.deliveryFeeTotal} /> }] : []),
          ...(o.deliveryTerms ? [{ label: o.deliveryFeeTotal ? 'Điều kiện giao đã chốt' : 'Cam kết giao xa của khách', value: o.deliveryTerms }] : []),
          ...(o.cancelReason ? [{ label: 'Lý do huỷ', value: o.cancelReason }] : []),
          ...(o.unpaidDebt ? [{ label: 'Người mua còn nợ', value: <Money value={o.unpaidDebt} /> }] : []),
        ]} />
        <section>
          <h4 className="rd-h3">Quy cách đã đặt</h4>
          <OpTable rows={o.lines} rowKey={l => l.lineId} columns={[
            { key: 'spec', header: 'Quy cách', cell: l => specName(l.specCode, l.specName) },
            { key: 'qty', header: 'Số lượng', cell: l => l.qtyKg != null ? fmtKg(l.qtyKg) : `${l.qtyCrabs ?? l.convertedCrabs} con` },
            { key: 'price', header: 'Đơn giá/kg', num: true, cell: l => <Money value={l.pricePerKg} /> },
          ]} />
        </section>
        <section>
          <h4 className="rd-h3">Lịch giao</h4>
          <OpTable rows={o.tranches} rowKey={t => t.trancheId} empty="Đơn chưa có đợt giao" columns={[
            { key: 'seq', header: 'Đợt giao', cell: t => <>Đợt {t.seq}<span className="os-sub">{formatDate(t.dueDate)}</span></> },
            { key: 'lines', header: 'Hàng cần giao', cell: t => t.lines.map(l => <div key={l.specCode}>{specNames.get(l.specCode) ?? specName(l.specCode)} · {l.qtyKg != null ? fmtKg(l.qtyKg) : `${l.qtyCrabs ?? l.convertedCrabs} con`}</div>) },
            ...(o.deliveryFeeTotal ? [{ key: 'fee', header: 'Phụ phí', num: true, cell: (t: PreorderResponse['tranches'][number]) => <Money value={t.deliveryFee} /> }] : []),
          ]} />
        </section>
        {showBatchLink && <a className="op-link" href={batchHref(o.batchCode, 'deliveries')}>Mở mục giao hàng của <LotName code={o.batchCode} /></a>}
      </div>
    </OpModal>
  )
}
