/* Các cuộc biểu quyết tập thể của một hoặc nhiều Lô (BR-182, BR-210, BR-211) và nút biểu quyết của nhà đầu tư.
   POST /api/decisions/{decisionNo}/votes { choice: Yes | No }. Mỗi phiếu có trọng số bằng vốn đã chốt.
   Hậu quả của việc thông qua chỉ hiện trong hộp xác nhận khi bấm biểu quyết. */
import { useState } from 'react'
import { ThumbsDown, ThumbsUp } from '../../shared/ui/icons'
import type { CastVoteRequest, DecisionBatchFacts, DecisionResponse } from '../../shared/api/api.gen'
import { NO_DATA, aliveText, choiceLabels, closeNote, percent } from '../../shared/batch/survival'
import { OpBadge, OpBtn, OpConfirm, OpFacts, OpMeter, OpNote, OpPanel, StatusBadge, formatDateTime, formatVnd, label, useSend } from '../../shared/ui/console'
import { useSizeName } from '../../shared/api/useSizeName'
import { fmtKg as formatKg } from '../operator/sales/common'
import { enc, portfolioHref } from './investorShared'
import { LotName, useLotNames } from '../../shared/lots/lots'

const EFFECT: Record<string, string> = {
  EarlyLiquidation: 'Nếu thông qua: Lô thanh lý sớm, các mốc chưa giải ngân dừng lại, cua còn lại được bán rồi quyết toán.',
  SurplusSale: 'Nếu chọn giảm giá: cua còn lại được bán thêm một đợt trên trang mua sỉ với giá thấp hơn. Nếu chọn dừng bán: cua được chia cho nhà đầu tư theo tỷ lệ vốn.',
}

/** Cách chốt phiếu thanh lý sớm, giống điều khoản trong hợp đồng. */
const RULES = 'Một bên quá 50% vốn có quyền biểu quyết thì chốt ngay. Hết hạn mà vốn đã bỏ phiếu còn thấp thì gia hạn một lần. '
  + 'Sau đó bên nhiều vốn hơn thắng; hoà vốn thì xét số người, vẫn hoà thì tiếp tục nuôi. Không bỏ phiếu là chấp nhận kết quả của người đã bỏ phiếu.'

/** Số liệu để nhà đầu tư quyết định: tỷ lệ sống lúc mở và bây giờ, tiền của Lô và quyền của mình. Chỗ chưa có căn cứ thì nói rõ. */
function SurvivalVoteFacts({ d }: { d: DecisionResponse }) {
  const v = d.survival
  if (!v) return null
  const open = d.status === 'Open'
  return (
    <OpFacts items={[
      { label: 'Lúc mở phiếu', value: aliveText(v.baseCount, v.deadAtOpen) },
      { label: open ? 'Hiện tại' : 'Lúc chốt', value: aliveText(v.baseCount, v.deadLatest) },
      ...(open ? [
        { label: 'Ngày nuôi còn lại', value: v.remainingDays === null ? NO_DATA : `${v.remainingDays} ngày` },
        { label: 'Vốn đã giải ngân', value: formatVnd(v.disbursedCapital) },
        { label: 'Vốn chưa giải ngân', value: formatVnd(v.undisbursedCapital) },
        // Chưa có căn cứ để dự báo chi phí; không suy ra từ phần vốn chưa giải ngân.
        { label: 'Chi phí dự kiến còn lại', value: NO_DATA },
        ...(v.myCapital === null || v.myWeightPct === null ? [] : [
          { label: 'Vốn của bạn', value: formatVnd(v.myCapital) },
          { label: 'Quyền biểu quyết của bạn', value: `${percent(v.myWeightPct)}%` },
        ]),
      ] : []),
    ]} />
  )
}

const unsoldCount = (f: DecisionBatchFacts) => f.unsold.reduce((n, g) => n + g.crabs, 0)

const titleOf = (d: DecisionResponse) =>
  d.kind === 'SurplusSale' && d.facts && unsoldCount(d.facts) > 0 ? `${unsoldCount(d.facts)} con cua chưa có người mua` : label('decisionKind', d.kind)

/** Tình hình Lô và hệ quả của từng lựa chọn, để nhà đầu tư biết mình đang quyết định về cái gì. */
function DecisionContext({ kind, facts, stockBelow, mineBelow }: { kind: string; facts: DecisionBatchFacts; stockBelow: boolean; mineBelow: boolean }) {
  const sizeName = useSizeName(facts.crabType)
  const left = unsoldCount(facts)
  const kg = facts.unsold.reduce((n, g) => n + g.kg, 0)
  const priced = facts.unsold.filter((g) => g.listPricePerKg != null)
  const listValue = priced.reduce((n, g) => n + g.kg * g.listPricePerKg!, 0)
  const surplus = kind === 'SurplusSale'
  const lost = facts.lostCrabs ?? 0
  const alive = facts.totalCrabs - facts.soldCrabs - facts.deadCrabs - lost
  const choice = choiceLabels(kind)
  return (
    <>
      <div className="inv-decision-facts"><OpFacts
        items={[
          { label: 'Tình trạng Lô', value: surplus ? 'Sắp hết hạn bán trên web' : label('batch', facts.status) },
          // Cua còn sống, cua chết và vốn của bạn đã hiện ở khối tỷ lệ sống bên dưới thì không nhắc lại bằng một cách tính khác.
          ...(stockBelow ? [] : [{ label: surplus ? 'Cua chưa có người mua' : 'Cua còn sống ở trại', value: surplus ? `${left}/${facts.totalCrabs} con, ${formatKg(kg)}` : `${alive}/${facts.totalCrabs} con` }]),
          { label: 'Đã bán', value: `${facts.soldCrabs} con` },
          ...(stockBelow ? [] : [{ label: 'Cua chết', value: `${facts.deadCrabs} con` }]),
          ...(lost ? [{ label: 'Cua thất thoát', value: `${lost} con` }] : []),
          { label: 'Vốn của Lô', value: `${formatVnd(facts.totalCapital)}, ${facts.investorCount} nhà đầu tư` },
          ...(facts.myCapital != null && !mineBelow ? [{ label: 'Vốn của bạn', value: `${formatVnd(facts.myCapital)}, ${Math.round((facts.myCapital * 1000) / facts.totalCapital) / 10}%` }] : []),
        ]}
      /></div>
      {surplus && left > 0 && (
        <div className="op-stack">
          <ul className="op-votelist">
            {facts.unsold.map((g) => (
              <li key={`${g.sizeCode}-${g.below}`}>
                {g.crabs} con {sizeName(g.sizeCode)}{g.below ? ', loại 2' : ''}, {formatKg(g.kg)}
                {g.listPricePerKg != null && `, giá niêm yết ${formatVnd(g.listPricePerKg)}/kg`}
              </li>
            ))}
          </ul>
          <p className="rd-muted">
            {facts.salesCloseAt && `Hạn bán trên web: ${formatDateTime(facts.salesCloseAt)}. Tới lúc đó cua vẫn bán giá gốc và phiếu chốt đúng giờ này. `}
            {listValue > 0 && `Nếu bán đúng giá niêm yết, số cua này được khoảng ${formatVnd(Math.round(listValue))}.`}
          </p>
        </div>
      )}
      <div className="op-votes">
        <div>
          <h3>Nếu {choice.Yes.toLowerCase()}</h3>
          <p>{surplus
            ? `Cua còn lại được giảm ${percent(facts.discountPct ?? 20)}% và bán thêm ${facts.discountDays ?? 7} ngày trên trang mua sỉ. Khách trả trước toàn bộ, nhà đầu tư của Lô không mua được. Hết đợt mà còn cua thì chia cho nhà đầu tư.`
            : 'Lô dừng nuôi. Các đợt giải ngân còn lại dừng, cua còn sống được bán rồi quyết toán.'}</p>
        </div>
        <div>
          <h3>Nếu {choice.No.toLowerCase()}</h3>
          <p>{surplus
            ? 'Dừng bán khi hết hạn. Cua còn lại chia cho nhà đầu tư theo tỷ lệ vốn, tính theo giá đã giảm; không cắt cua nên phần lệch được bù bằng tiền khi quyết toán. Trại hẹn giờ giao, bạn đổi giờ được một lần.'
            : 'Lô tiếp tục nuôi như kế hoạch.'}</p>
        </div>
      </div>
    </>
  )
}

type Pending = { decision: DecisionResponse; choice: 'Yes' | 'No' }

export function DecisionList({ decisions, showBatch = false }: { decisions: DecisionResponse[]; showBatch?: boolean }) {
  const lots = useLotNames()
  const [pending, setPending] = useState<Pending | null>(null)
  const vote = useSend<DecisionResponse, CastVoteRequest & { decisionNo: string }>(
    'post',
    (body) => `/api/decisions/${enc(body.decisionNo)}/votes`,
    { success: 'Đã ghi nhận phiếu của bạn.', quietError: true, onSuccess: () => setPending(null) },
  )
  const ask = (decision: DecisionResponse, choice: 'Yes' | 'No') => {
    vote.reset()
    setPending({ decision, choice })
  }

  return (
    <>
      {decisions.map((d) => {
        const open = d.status === 'Open'
        const liquidation = d.kind === 'EarlyLiquidation'
        const choice = choiceLabels(d.kind)
        const survival = liquidation ? d.survival : null
        return (
          <OpPanel
            key={d.decisionNo}
            accent={d.canVote}
            title={`${titleOf(d)}${showBatch ? `, ${lots.lot(d.batchCode)}` : ''}`}
            action={<StatusBadge kind="decision" value={d.status} />}
          >
            <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{d.proposal}</p>
            {d.facts && (
              <DecisionContext
                kind={d.kind}
                facts={d.facts}
                stockBelow={survival?.baseCount != null && survival.deadLatest != null}
                mineBelow={open && survival?.myCapital != null && survival.myWeightPct != null}
              />
            )}
            <div className="op-inline">
              {d.source === 'AutoSurvival' && <OpBadge tone="info">Hệ thống mở khi tỷ lệ sống xuống mốc {d.triggerThresholdPct}%</OpBadge>}
              {d.source === 'Operator' && liquidation && <OpBadge>Người nuôi đề nghị</OpBadge>}
              <OpBadge tone={open ? 'warn' : 'mute'}>{open ? 'Hạn' : 'Kết thúc'} {formatDateTime(open ? d.closesAt : d.decidedAt ?? d.closesAt)}</OpBadge>
              {d.extendedAt && <OpBadge tone="info">Đã gia hạn một lần vì ít vốn bỏ phiếu</OpBadge>}
              {d.myChoice && <OpBadge tone="ok">Bạn đã chọn: {choice[d.myChoice] ?? d.myChoice}</OpBadge>}
              {open && !d.myChoice && !d.canVote && <OpBadge>Bạn không có quyền biểu quyết</OpBadge>}
            </div>
            {liquidation && <SurvivalVoteFacts d={d} />}
            {liquidation && <p><a className="op-link" href={portfolioHref(d.batchCode, 'timeline')}>Xem ảnh cua chết trong nhật trình</a></p>}
            {closeNote(d.kind, d.closeReason) && <OpNote tone="info">{closeNote(d.kind, d.closeReason)}</OpNote>}
            <div className="op-stack">
              <OpMeter label={choice.Yes} value={d.yesCapital} max={d.eligibleCapital} display={`${formatVnd(d.yesCapital)}, ${d.yesPct}%${d.yesVoters ? `, ${d.yesVoters} người` : ''}`} tone={liquidation ? 'var(--danger)' : 'var(--ok)'} />
              <OpMeter label={choice.No} value={d.noCapital} max={d.eligibleCapital} display={`${formatVnd(d.noCapital)}, ${d.noPct}%${d.noVoters ? `, ${d.noVoters} người` : ''}`} tone={liquidation ? 'var(--ok)' : 'var(--danger)'} />
            </div>
            {d.canVote && (
              <p className="rd-muted">
                {liquidation ? RULES : `Bên nhiều vốn hơn thắng. Không bỏ phiếu là chấp nhận kết quả của người đã bỏ phiếu.${d.kind === 'SurplusSale' ? ' Hoà hoặc không ai bỏ phiếu thì giảm giá.' : ''}`}
              </p>
            )}
            {d.canVote && (
              <div className="op-formfoot">
                <OpBtn variant="ghost" onClick={() => ask(d, 'No')}>{!liquidation && <ThumbsDown size={16} />} {choice.No}</OpBtn>
                <OpBtn onClick={() => ask(d, 'Yes')}>{!liquidation && <ThumbsUp size={16} />} {choice.Yes}</OpBtn>
              </div>
            )}
          </OpPanel>
        )
      })}

      {pending && (
        <OpConfirm
          title={`Biểu quyết: ${choiceLabels(pending.decision.kind)[pending.choice]}`}
          sub={<>{titleOf(pending.decision)}, <LotName code={pending.decision.batchCode} /></>}
          confirmLabel={`Gửi phiếu ${choiceLabels(pending.decision.kind)[pending.choice].toLowerCase()}`}
          // Nút đỏ cho lựa chọn làm Lô dừng: phiếu thanh lý là "Đồng ý", phiếu khác là "Không đồng ý".
          variant={(pending.choice === 'Yes') === (pending.decision.kind === 'EarlyLiquidation') ? 'danger' : 'primary'}
          pending={vote.isPending}
          error={vote.error}
          onConfirm={() => vote.mutate({ decisionNo: pending.decision.decisionNo, choice: pending.choice })}
          onClose={() => setPending(null)}
        >
          {EFFECT[pending.decision.kind] && <p>{EFFECT[pending.decision.kind]}</p>}
          <p className="rd-muted">Phiếu tính theo vốn đã chốt của bạn và không đổi lại được.</p>
        </OpConfirm>
      )}
    </>
  )
}
