import { useState } from 'react'
import { OpNote, formatVnd } from '../ui/console'
import {
  COST_BEHAVIOR_LABEL,
  MIN_FEED_PRICE_PEERS,
  PAYOUT_MODE_LABEL,
  type CapitalPlanSummaryResponse,
} from './capitalPlanTypes'
import './batchCapitalPlan.css'

const SEG_COLORS = {
  seed: '#d95324',
  feed: '#1f7a53',
  utilities: '#2f65b3',
  contingency: '#8c6d1f',
} as const

export interface BatchCapitalPlanSummaryProps {
  summary: CapitalPlanSummaryResponse
  audience?: 'operator' | 'admin' | 'investor' | 'public'
  defaultScenario?: 'target' | 'min'
  compact?: boolean
}

export function BatchCapitalPlanSummary({
  summary,
  audience = 'operator',
  defaultScenario = 'target',
  compact = false,
}: BatchCapitalPlanSummaryProps) {
  const [scenario, setScenario] = useState<'target' | 'min'>(defaultScenario)
  const active = scenario === 'min' ? summary.minViableScenario : summary.targetScenario
  const feed = summary.feedPlan
  const feedKg = feed ? Math.round((feed.quantityKg * active.crabs * 10) / Math.max(1, summary.targetScenario.crabs)) / 10 : 0
  const hideContact = audience === 'investor' || audience === 'public'
  const total = Math.max(1, active.seedAmount + active.feedAmount + active.utilitiesAmount + active.contingencyAmount)

  const segments = [
    { key: 'seed', label: 'Mua cua đầu vào', amount: active.seedAmount, color: SEG_COLORS.seed },
    { key: 'feed', label: 'Thức ăn', amount: active.feedAmount, color: SEG_COLORS.feed },
    { key: 'utilities', label: 'Điện, nước RAS', amount: active.utilitiesAmount, color: SEG_COLORS.utilities },
    ...(active.contingencyAmount > 0
      ? [{ key: 'contingency', label: 'Dự phòng sự cố (khoá Escrow)', amount: active.contingencyAmount, color: SEG_COLORS.contingency }]
      : []),
  ].filter((s) => s.amount > 0)

  return (
    <div className="cps-wrap">
      <div className="cps-head">
        <h3 className="cps-title">Kế hoạch sử dụng vốn &amp; quy tắc giải ngân</h3>
        <div className="cps-toggle" role="group" aria-label="Chọn kịch bản quy mô vốn">
          <button
            type="button"
            className={scenario === 'min' ? 'is-on' : ''}
            aria-pressed={scenario === 'min'}
            onClick={() => setScenario('min')}
          >
            Tối thiểu ({summary.minViableScenario.crabs.toLocaleString('vi-VN')} con)
          </button>
          <button
            type="button"
            className={scenario === 'target' ? 'is-on' : ''}
            aria-pressed={scenario === 'target'}
            onClick={() => setScenario('target')}
          >
            Mục tiêu ({summary.targetScenario.crabs.toLocaleString('vi-VN')} con)
          </button>
        </div>
      </div>

      <div className="cps-bar-card">
        <div className="cps-bar-meta">
          <strong>{formatVnd(active.totalCapital)}</strong>
          <span>
            {active.crabs.toLocaleString('vi-VN')} con · {formatVnd(active.costPerCrab)}/con ·{' '}
            {PAYOUT_MODE_LABEL[summary.seedPayoutMode] ?? summary.seedPayoutMode}
          </span>
        </div>
        <div className="cps-bar" role="img" aria-label="Cơ cấu phân bổ vốn của Lô">
          {segments.map((seg) => (
            <i
              key={seg.key}
              style={{ width: `${(seg.amount * 100) / total}%`, background: seg.color }}
              title={`${seg.label}: ${formatVnd(seg.amount)}`}
            />
          ))}
        </div>
        <ul className="cps-legend">
          {segments.map((seg) => (
            <li key={seg.key}>
              <i style={{ background: seg.color }} />
              <span>{seg.label}:</span>
              <b>{formatVnd(seg.amount)}</b>
              <span>({Math.round((seg.amount * 1000) / total) / 10}%)</span>
            </li>
          ))}
        </ul>
        {feed && (
          <p className="cps-feed">
            <b>Thức ăn tươi:</b> {feedKg.toLocaleString('vi-VN')} kg × {formatVnd(feed.unitPriceVnd)}/kg, khoảng{' '}
            {formatVnd(feed.perCrabPerDayVnd)}/con/ngày. Máy tính theo {feed.dailyPct.toLocaleString('vi-VN')}% khối lượng cua mỗi ngày trong{' '}
            {feed.fundedDays} ngày{feed.investorSaleDays > 0 && `, gồm ${feed.investorSaleDays} ngày bán đầu`}.
            {feed.peerMedianPriceVnd != null && feed.peerBatchCount >= MIN_FEED_PRICE_PEERS && (
              <> Mốc so sánh: giá giữa của {feed.peerBatchCount} lô đã duyệt là {formatVnd(feed.peerMedianPriceVnd)}/kg.</>
            )}
          </p>
        )}
      </div>

      <div className="cps-rules" aria-label="Quy tắc giải ngân theo rổ chi phí">
        {summary.disbursementRules.map((rule) => {
          const amount = scenario === 'min' ? rule.minViableAmount : rule.targetAmount
          const isReserve = rule.code === 'CONTINGENCY'
          const isDirect = rule.code === 'SEED' && summary.seedPayoutMode === 'DirectToSupplier'
          return (
            <article key={rule.code} className={`cps-rule${isReserve ? ' is-reserve' : ''}`}>
              <div className="cps-rule__top">
                <div className="cps-rule__title">
                  <b>{rule.title}</b>
                  <small>{rule.drawdownModeLabel}</small>
                </div>
                <span className="cps-rule__amount">{formatVnd(amount)}</span>
              </div>
              <div className="cps-rule__badges">
                <span className={`cps-pill${isReserve ? ' is-reserve' : ''}`}>
                  {COST_BEHAVIOR_LABEL[rule.costBehavior] ?? rule.costBehavior}
                </span>
                <span className={`cps-pill${isDirect ? ' is-direct' : ''}`}>
                  Nhận tiền: {rule.beneficiaryLabel}
                </span>
              </div>
              {!compact && rule.evidenceRequirements.length > 0 && (
                <ul className="cps-rule__list">
                  {rule.evidenceRequirements.map((ev) => (
                    <li key={ev}>{ev}</li>
                  ))}
                </ul>
              )}
              <div className="cps-rule__foot">
                {rule.protectionNote} <span>{rule.unusedFundsRule}</span>
              </div>
            </article>
          )
        })}
      </div>

      {!compact && summary.sourcingPlans.length > 0 && (
        <div style={{ overflowX: 'auto' }}>
          <table className="cps-sourcing" aria-label="Kế hoạch thu mua cua đầu vào dự kiến">
            <thead>
              <tr>
                <th>Đợt</th>
                <th>Nguồn cung</th>
                {!hideContact && <th>Liên hệ</th>}
                <th>Cỡ đầu vào</th>
                <th className="is-num">Số cua</th>
                <th className="is-num">Đơn giá</th>
                <th className="is-num">Dự toán</th>
              </tr>
            </thead>
            <tbody>
              {summary.sourcingPlans.map((sp) => (
                <tr key={sp.sequenceNo}>
                  <td>Đợt {sp.sequenceNo}</td>
                  <td>{sp.supplierName}</td>
                  {!hideContact && <td>{sp.supplierPhone}</td>}
                  <td>{sp.inputWeightBracketId} g</td>
                  <td className="is-num">{sp.plannedQuantity.toLocaleString('vi-VN')}</td>
                  <td className="is-num">{formatVnd(sp.unitPricePerKg)}/kg</td>
                  <td className="is-num"><b>{formatVnd(sp.plannedAmountVnd)}</b></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div className="cps-notes">
        {summary.warnings.map((w) => (
          <OpNote
            key={w.code}
            tone={w.level === 'Danger' ? 'danger' : w.level === 'Warning' ? 'warn' : 'info'}
          >
            {w.message}
          </OpNote>
        ))}
        <OpNote tone="info">{summary.offtakeDepositRule}</OpNote>
        <OpNote tone="ok">{summary.operatorSkinInGameNote}</OpNote>
      </div>
    </div>
  )
}
