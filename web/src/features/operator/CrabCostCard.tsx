import { Shell } from '../../shared/ui/icons'
import { InfoTip, formatVnd } from '../../shared/ui/console'
import { costPerCrabParts, type CostPlanMetrics } from './costPlanLogic'

/** Chi phí nuôi 1 con cua, tách theo ba khoản chi; cập nhật ngay khi người nuôi gõ. */
export default function CrabCostCard({ metrics, quantity, holdingDays }: { metrics: CostPlanMetrics; quantity: number; holdingDays: number }) {
  const parts = costPerCrabParts(metrics, quantity)
  const utilitiesAmount = metrics.rawTotal - metrics.seedAmount - metrics.feed.amount
  const rows = [
    { label: 'Cua đầu vào', perCrab: parts.seed, batch: metrics.seedAmount, color: '#d95324' },
    { label: 'Thức ăn', perCrab: parts.feed, batch: metrics.feed.amount, color: '#1f7a53' },
    { label: 'Điện, nước RAS', perCrab: parts.utilities, batch: utilitiesAmount, color: '#2f65b3' },
  ]
  const missing = rows.filter((r) => r.batch <= 0).map((r) => r.label.toLowerCase())
  return (
    <section className="bf-crab" aria-label="Chi phí nuôi 1 con cua">
      <header>
        <span className="bf-crab__icon" aria-hidden="true"><Shell size={20} /></span>
        <span className="bf-label-with-tip">
          Chi phí nuôi 1 con cua
          <InfoTip
            align="end"
            label="Giải thích chi phí nuôi 1 con cua"
            text="Bằng tổng ba khoản chi cả vụ chia cho số cua nuôi, làm tròn lên tới đồng. Không gồm công nuôi và tiền thuê trại, vì người nuôi góp phần này và được chia từ tiền lời."
          />
        </span>
      </header>
      <strong aria-live="polite">{metrics.costPerCrab > 0 ? formatVnd(metrics.costPerCrab) : '—'}</strong>
      <small>
        {metrics.costPerCrab > 0
          ? `${quantity.toLocaleString('vi-VN')} con · nuôi ${holdingDays} ngày`
          : quantity <= 0 ? 'Nhập số cua nuôi để tính'
            : holdingDays <= 0 ? 'Nhập số ngày nuôi hợp lệ để tính'
            : missing.length > 0 ? `Còn thiếu: ${missing.join(', ')}` : 'Sửa khoản chi đang báo lỗi để tính'}
      </small>
      {metrics.rawTotal > 0 && (
        <>
          {metrics.costPerCrab > 0 && (
            <div className="cps-mini-bar" role="img" aria-label="Tỷ trọng ba khoản chi trong chi phí 1 con">
              {rows.map((r) => <i key={r.label} style={{ width: `${(r.batch * 100) / metrics.rawTotal}%`, background: r.color }} />)}
            </div>
          )}
          <table>
            <thead><tr><th scope="col">Khoản chi</th><th scope="col">1 con</th><th scope="col">Cả lô</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.label}>
                  <th scope="row"><i style={{ background: r.color }} />{r.label}</th>
                  <td>{r.batch > 0 && quantity > 0 ? formatVnd(r.perCrab) : '—'}</td>
                  <td>{r.batch > 0 ? formatVnd(r.batch) : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </section>
  )
}
