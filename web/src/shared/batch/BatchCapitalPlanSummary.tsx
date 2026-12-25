import { useState } from 'react'
import { ChevronDown, Lock } from '../ui/icons'
import { OpNote, formatVnd } from '../ui/console'
import { MIN_FEED_PRICE_PEERS, type CapitalPlanSummaryResponse } from './capitalPlanTypes'
import './batchCapitalPlan.css'

const SEG_COLORS = {
  seed: '#d95324',
  feed: '#1f7a53',
  utilities: '#2f65b3',
  contingency: '#8c6d1f',
} as const

function shortEvidence(text: string): string {
  return text.replace(/\s*\(BR-\d+\)/g, '').trim()
}

export interface BatchCapitalPlanSummaryProps {
  summary: CapitalPlanSummaryResponse
  audience?: 'operator' | 'admin' | 'investor' | 'public'
  defaultScenario?: 'target' | 'min'
  compact?: boolean
  hideTitle?: boolean
}

export function BatchCapitalPlanSummary({
  summary,
  defaultScenario = 'target',
  compact = false,
  hideTitle = false,
}: BatchCapitalPlanSummaryProps) {
  const [scenario, setScenario] = useState<'target' | 'min'>(defaultScenario)
  const [openCode, setOpenCode] = useState<string | null>(null)
  const active = scenario === 'min' ? summary.minViableScenario : summary.targetScenario
  const targetCap = Math.max(1, summary.targetScenario.totalCapital)
  const minPct = Math.round((summary.minViableScenario.totalCapital * 1000) / targetCap) / 10
  const minPctLabel = `${minPct.toLocaleString('vi-VN')}%`
  const feed = summary.feedPlan
  const feedKg = feed ? Math.round((feed.quantityKg * active.crabs * 10) / Math.max(1, summary.targetScenario.crabs)) / 10 : 0
  const seed = summary.seedPlan
  const seedKg = seed ? (seed.quantityKg * active.crabs) / Math.max(1, summary.targetScenario.crabs) : 0
  const kgText = (kg: number) => kg.toLocaleString('vi-VN', { maximumFractionDigits: 2 })
  const total = Math.max(1, active.seedAmount + active.feedAmount + active.utilitiesAmount + active.contingencyAmount)

  const segments = [
    { key: 'seed', label: 'Cua đầu vào', amount: active.seedAmount, color: SEG_COLORS.seed },
    { key: 'feed', label: 'Thức ăn', amount: active.feedAmount, color: SEG_COLORS.feed },
    { key: 'utilities', label: 'Điện, nước RAS', amount: active.utilitiesAmount, color: SEG_COLORS.utilities },
    ...(active.contingencyAmount > 0
      ? [{ key: 'contingency', label: 'Dự phòng', amount: active.contingencyAmount, color: SEG_COLORS.contingency }]
      : []),
  ].filter((s) => s.amount > 0)

  const urgentWarnings = summary.warnings.filter((w) => w.level === 'Warning' || w.level === 'Danger')
  const infoNotes = summary.warnings.filter((w) => w.level !== 'Warning' && w.level !== 'Danger')

  return (
    <div className="cps-wrap">
      <div className="cps-head">
        {!hideTitle && <h3 className="cps-title">Phân bổ vốn &amp; lịch giải ngân</h3>}
        <div className="cps-toggle" role="group" aria-label="Chọn kịch bản quy mô vốn">
          <button
            type="button"
            className={scenario === 'min' ? 'is-on' : ''}
            aria-pressed={scenario === 'min'}
            onClick={() => setScenario('min')}
          >
            Tối thiểu {minPctLabel} ({summary.minViableScenario.crabs.toLocaleString('vi-VN')} con)
          </button>
          <button
            type="button"
            className={scenario === 'target' ? 'is-on' : ''}
            aria-pressed={scenario === 'target'}
            onClick={() => setScenario('target')}
          >
            Tối đa 100% ({summary.targetScenario.crabs.toLocaleString('vi-VN')} con)
          </button>
        </div>
      </div>

      <div className="cps-bar-card">
        <div className="cps-bar-meta">
          <strong>{formatVnd(active.totalCapital)}</strong>
          <span>
            {scenario === 'min' ? `Vốn tối thiểu ${minPctLabel}` : 'Vốn tối đa 100%'} · {active.crabs.toLocaleString('vi-VN')} con · {formatVnd(active.costPerCrab)}/con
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
              <span>{seg.label}</span>
              <b>{formatVnd(seg.amount)}</b>
              <span>({Math.round((seg.amount * 1000) / total) / 10}%)</span>
            </li>
          ))}
        </ul>
        {seed && (
          <p className="cps-seed">
            <b>Cua đầu vào:</b> ước tính {kgText(seedKg)} kg (±{kgText(seed.tolerancePct)}%) × {formatVnd(seed.unitPriceVnd)}/kg.
            Cân thật có thể từ {kgText((seedKg * (100 - seed.tolerancePct)) / 100)} đến {kgText((seedKg * (100 + seed.tolerancePct)) / 100)} kg.
            Sai số này do người nuôi khai và ghi trong hợp đồng; cua nặng hơn thì người nuôi trả phần thêm.
          </p>
        )}
        {feed && (
          <p className="cps-feed">
            <b>Thức ăn:</b> ước tính {feedKg.toLocaleString('vi-VN')} kg (±{feed.estimateTolerancePct.toLocaleString('vi-VN')}%) ×{' '}
            {formatVnd(feed.unitPriceVnd)}/kg.
            Mỗi ngày {feed.dailyPct.toLocaleString('vi-VN')}% khối lượng cua, khoảng {formatVnd(feed.perCrabPerDayVnd)}/con, trong{' '}
            {feed.fundedDays - feed.investorSaleDays} ngày nuôi
            {feed.investorSaleDays > 0 && <>, {feed.investorSaleDays} ngày bán đầu ăn một nửa</>}.
            {feed.peerMedianPriceVnd != null && feed.peerBatchCount >= MIN_FEED_PRICE_PEERS && (
              <> Giá thường gặp ở các lô khác: {formatVnd(feed.peerMedianPriceVnd)}/kg.</>
            )}
          </p>
        )}
      </div>

      <div className="cps-timeline" aria-label="Các mốc giải ngân">
        {summary.disbursementRules.map((rule, idx) => {
          const amount = scenario === 'min' ? rule.minViableAmount : rule.targetAmount
          const isReserve = rule.code === 'CONTINGENCY'
          const expanded = !compact && openCode === rule.code
          return (
            <div key={rule.code} className={`cps-step${isReserve ? ' is-reserve' : ''}${expanded ? ' is-open' : ''}`}>
              <button
                type="button"
                className="cps-step__row"
                disabled={compact}
                aria-expanded={compact ? undefined : expanded}
                onClick={compact ? undefined : () => setOpenCode(expanded ? null : rule.code)}
              >
                <span className={`cps-step__badge${isReserve ? ' is-reserve' : ''}`} aria-hidden="true">
                  {isReserve ? <Lock size={13} /> : idx + 1}
                </span>
                <span className="cps-step__meta">
                  <b>{rule.title}</b>
                  <small>{rule.drawdownModeLabel}</small>
                </span>
                <span className="cps-step__right">
                  <strong>{formatVnd(amount)}</strong>
                  {!compact && <ChevronDown size={15} className="cps-step__chev" />}
                </span>
              </button>
              {expanded && (
                <div className="cps-step__detail">
                  {rule.evidenceRequirements.length > 0 && (
                    <ul className="cps-rule__list">
                      {rule.evidenceRequirements.map((ev) => (
                        <li key={ev}>{shortEvidence(ev)}</li>
                      ))}
                    </ul>
                  )}
                  <p className="cps-step__foot">
                    <b>Nhận tiền:</b> {rule.beneficiaryLabel}. {rule.unusedFundsRule}
                  </p>
                </div>
              )}
            </div>
          )
        })}
      </div>

      {urgentWarnings.map((w) => (
        <OpNote key={w.code} tone={w.level === 'Danger' ? 'danger' : 'warn'}>
          {w.message}
        </OpNote>
      ))}

      <div className="cps-trust">
        <div className="cps-trust__pills">
          <span>0 đ chi trước khi có cua thật</span>
          <span>Tiền cọc B2B tách riêng</span>
          <span>Công nuôi chỉ chia từ tiền lời</span>
        </div>
        {!compact && (
          <details className="cps-more">
            <summary>Xem nguyên tắc bảo vệ vốn</summary>
            <div className="cps-more__body">
              <p>{summary.offtakeDepositRule}</p>
              <p>{summary.operatorSkinInGameNote}</p>
              {infoNotes.map((w) => (
                <p key={w.code}>{w.message}</p>
              ))}
            </div>
          </details>
        )}
      </div>
    </div>
  )
}
