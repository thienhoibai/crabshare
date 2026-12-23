/* Các cuộc biểu quyết tập thể của một hoặc nhiều Lô (BR-182, BR-210, BR-211) và nút biểu quyết của nhà đầu tư.
   POST /api/decisions/{decisionNo}/votes { choice: Yes | No }. Mỗi phiếu có trọng số bằng vốn đã chốt.
   Hậu quả của việc thông qua chỉ hiện trong hộp xác nhận khi bấm biểu quyết. */
import { useState } from 'react'
import { ThumbsDown, ThumbsUp } from '../../shared/ui/icons'
import type { CastVoteRequest, DecisionBatchFacts, DecisionResponse } from '../../shared/api/api.gen'
import { OpBadge, OpBtn, OpConfirm, OpFacts, OpMeter, OpPanel, StatusBadge, formatDateTime, formatVnd, label, useSend } from '../../shared/ui/console'
import { useSizeName } from '../../shared/api/useSizeName'
import { fmtKg as formatKg } from '../operator/sales/common'
import { enc } from './investorShared'

const EFFECT: Record<string, string> = {
  EarlyLiquidation: 'Nếu thông qua: Lô thanh lý sớm, các mốc chưa giải ngân dừng lại, cua còn lại được bán rồi quyết toán.',
  SurplusSale: 'Nếu thông qua: người nuôi được bán số cua chưa có người mua cho khách ngoài web và tự đặt giá, có thể thấp hơn giá niêm yết.',
}

const CHOICE: Record<string, string> = { Yes: 'Đồng ý', No: 'Không đồng ý' }

const unsoldCount = (f: DecisionBatchFacts) => f.unsold.reduce((n, g) => n + g.crabs, 0)

const titleOf = (d: DecisionResponse) =>
  d.kind === 'SurplusSale' && d.facts && unsoldCount(d.facts) > 0 ? `Bán ${unsoldCount(d.facts)} con cua chưa có người mua` : label('decisionKind', d.kind)

/** Tình hình Lô và hệ quả của từng lựa chọn, để nhà đầu tư biết mình đang quyết định về cái gì. */
function DecisionContext({ kind, facts }: { kind: string; facts: DecisionBatchFacts }) {
  const sizeName = useSizeName(facts.crabType)
  const left = unsoldCount(facts)
  const kg = facts.unsold.reduce((n, g) => n + g.kg, 0)
  const priced = facts.unsold.filter((g) => g.listPricePerKg != null)
  const listValue = priced.reduce((n, g) => n + g.kg * g.listPricePerKg!, 0)
  const surplus = kind === 'SurplusSale'
  const alive = facts.totalCrabs - facts.soldCrabs - facts.deadCrabs
  return (
    <>
      <div className="inv-decision-facts"><OpFacts
        items={[
          { label: 'Tình trạng Lô', value: surplus ? 'Đã hết hạn bán trên web' : label('batch', facts.status) },
          { label: surplus ? 'Cua chưa có người mua' : 'Cua còn sống ở trại', value: surplus ? `${left}/${facts.totalCrabs} con, ${formatKg(kg)}` : `${alive}/${facts.totalCrabs} con` },
          { label: 'Đã bán', value: `${facts.soldCrabs} con` },
          { label: 'Cua chết', value: `${facts.deadCrabs} con` },
          { label: 'Vốn của Lô', value: `${formatVnd(facts.totalCapital)}, ${facts.investorCount} nhà đầu tư` },
          ...(facts.myCapital != null ? [{ label: 'Vốn của bạn', value: `${formatVnd(facts.myCapital)}, ${Math.round((facts.myCapital * 1000) / facts.totalCapital) / 10}%` }] : []),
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
            {facts.salesCloseAt && `Hạn bán trên web đã hết lúc ${formatDateTime(facts.salesCloseAt)}, khách không đặt mua được nữa. `}
            {listValue > 0 && `Nếu bán đúng giá niêm yết, số cua này được khoảng ${formatVnd(Math.round(listValue))}.`}
          </p>
        </div>
      )}
      <div className="op-votes">
        <div>
          <h3>Nếu đồng ý</h3>
          <p>{surplus
            ? 'Người nuôi được bán số cua này cho khách ngoài web và tự đặt giá, có thể thấp hơn giá niêm yết. Mỗi lần bán đều lập hoá đơn, tiền tính vào doanh thu của Lô.'
            : 'Lô dừng nuôi. Các đợt giải ngân còn lại dừng, cua còn sống được bán rồi quyết toán.'}</p>
        </div>
        <div>
          <h3>Nếu không đồng ý</h3>
          <p>{surplus
            ? `Người nuôi chưa được bán ra ngoài, cua vẫn ở trại. Quản trị viên xem xét trong ${facts.adminReviewHours} giờ và ghi hướng xử lý.`
            : 'Lô tiếp tục nuôi như kế hoạch.'}</p>
        </div>
      </div>
    </>
  )
}

type Pending = { decision: DecisionResponse; choice: 'Yes' | 'No' }

export function DecisionList({ decisions, showBatch = false }: { decisions: DecisionResponse[]; showBatch?: boolean }) {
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
        return (
          <OpPanel
            key={d.decisionNo}
            accent={d.canVote}
            title={`${titleOf(d)}${showBatch ? `, Lô ${d.batchCode}` : ''}`}
            action={<StatusBadge kind="decision" value={d.status} />}
          >
            <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{d.proposal}</p>
            {d.facts && <DecisionContext kind={d.kind} facts={d.facts} />}
            <div className="op-inline">
              <OpBadge tone={open ? 'warn' : 'mute'}>{open ? 'Hạn' : 'Kết thúc'} {formatDateTime(open ? d.closesAt : d.decidedAt ?? d.closesAt)}</OpBadge>
              {d.extendedAt && <OpBadge tone="info">Đã gia hạn một lần vì ít vốn bỏ phiếu</OpBadge>}
              {d.myChoice && <OpBadge tone="ok">Bạn đã chọn: {CHOICE[d.myChoice] ?? d.myChoice}</OpBadge>}
              {open && !d.myChoice && !d.canVote && <OpBadge>Bạn không có quyền biểu quyết</OpBadge>}
            </div>
            <div className="op-stack">
              <OpMeter label="Đồng ý" value={d.yesCapital} max={d.eligibleCapital} display={`${formatVnd(d.yesCapital)}, ${d.yesPct}%${d.yesVoters ? `, ${d.yesVoters} người` : ''}`} tone="var(--ok)" />
              <OpMeter label="Không đồng ý" value={d.noCapital} max={d.eligibleCapital} display={`${formatVnd(d.noCapital)}, ${d.noPct}%${d.noVoters ? `, ${d.noVoters} người` : ''}`} tone="var(--danger)" />
            </div>
            {d.canVote && <p className="rd-muted">Bên nhiều vốn hơn thắng. Không bỏ phiếu là chấp nhận kết quả của người đã bỏ phiếu.{d.kind === 'SurplusSale' && ' Không ai bỏ phiếu thì tính là không đồng ý.'}</p>}
            {d.canVote && (
              <div className="op-formfoot">
                <OpBtn variant="ghost" onClick={() => ask(d, 'No')}><ThumbsDown size={16} /> Không đồng ý</OpBtn>
                <OpBtn onClick={() => ask(d, 'Yes')}><ThumbsUp size={16} /> Đồng ý</OpBtn>
              </div>
            )}
          </OpPanel>
        )
      })}

      {pending && (
        <OpConfirm
          title={`Biểu quyết: ${CHOICE[pending.choice]}`}
          sub={`${titleOf(pending.decision)}, Lô ${pending.decision.batchCode}, ${pending.decision.decisionNo}`}
          confirmLabel={`Gửi phiếu ${CHOICE[pending.choice].toLowerCase()}`}
          variant={pending.choice === 'Yes' ? 'primary' : 'danger'}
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
