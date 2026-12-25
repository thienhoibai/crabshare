/* Cua sỉ của một Lô: chỉ chọn số con từng loại theo giá đã chốt. Nơi nhận, giờ nhận và đặt cọc nằm ở bước sau (WholesaleCheckoutPage),
   để mỗi lần mua chỉ nhập một lần, không lẫn giữa nhiều Lô. GET /api/wholesale. */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import type { WholesaleLot } from '../../shared/api/api.gen'
import { Money, OpBadge, OpBtn, OpNote, formatVnd } from '../../shared/ui/console'
import { useSizeName } from '../../shared/api/useSizeName'
import { isLastPack, quantityProblem, wholesaleHref, wholesaleItemName } from './wholesaleQuantity'
import './resale.css'
import { lotLabel } from '../../shared/lots/lots'

/* Chỉ một Lô được chọn tại một thời điểm: `active` là Lô đang chọn (do trang cha giữ). Bắt đầu chọn ở Lô khác thì số đã chọn ở Lô này mất. */
export function WholesaleOffer({ lot, active, onActive }: { lot: WholesaleLot; active: string | null; onActive: (batchCode: string) => void }) {
  const navigate = useNavigate()
  const sizeName = useSizeName(lot.crabType)
  const nameOf = (item: WholesaleLot['items'][number]) => wholesaleItemName(item.specName, item.size, sizeName)
  const [picked, setCounts] = useState<Record<string, number>>({})
  const counts = active === lot.batchCode ? picked : {}
  const lines = lot.items.map(item => ({ item, crabs: counts[item.specCode] ?? 0 })).filter(l => l.crabs > 0)
  const crabs = lines.reduce((n, l) => n + l.crabs, 0)
  const value = lines.reduce((n, l) => n + l.crabs * l.item.averageWeightG / 1000 * l.item.pricePerKg, 0)
  const short = lines.find(l => l.crabs > l.item.available)
  const problem = short ? `${nameOf(short.item)} chỉ còn ${short.item.available} con.` : quantityProblem(crabs, lot)
  const lastPack = isLastPack(lot)
  const takeAll = () => { onActive(lot.batchCode); setCounts(Object.fromEntries(lot.items.map(i => [i.specCode, i.available]))) }

  return <section className="resale-pack wholesale-lot" id={'wholesale-' + lot.batchCode} aria-label={lotLabel(lot.title)}>
    <header className="wholesale-lot__head">
      <div><h3>{lot.title}</h3></div>
      <OpBadge tone="info">Còn {lot.available} con</OpBadge>
    </header>
    <p className="wholesale-lot__rule">{lastPack ? `Gói cuối ${lot.available} con, bán nguyên gói` : `Mỗi đơn từ ${lot.minOrderCrabs} con`}</p>
    {lot.items.map(item => <div key={item.specCode} className="resale-row">
      <div><b>{nameOf(item)}</b> {item.isGrade2 && <OpBadge tone="warn">Loại 2</OpBadge>}
        <p><small>Còn {item.available} con · khoảng {item.averageWeightG} g mỗi con</small></p></div>
      <div className="resale-price"><strong>{formatVnd(item.pricePerKg)}/kg</strong>
        {!lastPack && <label className="resale-count">Số con <input className="op-input op-input--sm" type="number" inputMode="numeric" min={0} max={item.available} step={1}
          aria-label={`Số con ${nameOf(item)}`} value={counts[item.specCode] || ''} placeholder="0"
          onChange={e => { onActive(lot.batchCode); setCounts({ ...counts, [item.specCode]: Math.max(0, Math.floor(Number(e.target.value) || 0)) }) }} /></label>}</div>
    </div>)}
    <OpBtn sm variant="ghost" onClick={takeAll}>{lastPack ? 'Chọn gói cuối' : 'Mua hết'} {lot.available} con</OpBtn>
    {crabs > 0 && <div className="wholesale-lot__next">
      {problem && <div role="alert"><OpNote tone="danger">{problem}</OpNote></div>}
      <p>Đã chọn {crabs} con · tạm tính <b><Money value={Math.round(value)} /></b></p>
      <OpBtn disabled={!!problem} onClick={() => navigate(wholesaleHref(lot.batchCode, lines.map(l => ({ specCode: l.item.specCode, crabs: l.crabs }))))}>
        Tiếp tục: chọn nơi nhận, giờ nhận và đặt cọc</OpBtn>
    </div>}
  </section>
}
