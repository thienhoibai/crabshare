/* Các cuộc biểu quyết tập thể của một hoặc nhiều Lô (BR-182, BR-210, BR-211) và nút biểu quyết của nhà đầu tư.
   POST /api/decisions/{decisionNo}/votes { choice: Yes | No }. Mỗi phiếu có trọng số bằng vốn đã chốt.
   Hậu quả của việc thông qua chỉ hiện trong hộp xác nhận khi bấm biểu quyết. */
import { useState } from 'react'
import { ThumbsDown, ThumbsUp } from '../../shared/ui/icons'
import type { CastVoteRequest, DecisionResponse } from '../../shared/api/api.gen'
import { CLOSE_NOTE, NO_DATA, aliveText, choiceLabels, percent } from '../../shared/batch/survival'
import { OpBadge, OpBtn, OpConfirm, OpFacts, OpMeter, OpNote, OpPanel, StatusBadge, formatDateTime, formatVnd, label, useSend } from '../../shared/ui/console'
import { enc, portfolioHref } from './investorShared'

const EFFECT: Record<string, string> = {
  EarlyLiquidation: 'Nếu thông qua: Lô thanh lý sớm, các mốc chưa giải ngân dừng lại, cua còn lại được bán rồi quyết toán.',
  SurplusSale: 'Nếu thông qua: người nuôi được bán cua còn dư của Lô, kể cả thấp hơn giá sàn.',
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
        const liquidation = d.kind === 'EarlyLiquidation'
        const choice = choiceLabels(d.kind)
        return (
          <OpPanel
            key={d.decisionNo}
            accent={d.canVote}
            title={`${label('decisionKind', d.kind)}${showBatch ? `, Lô ${d.batchCode}` : ''}`}
            action={<StatusBadge kind="decision" value={d.status} />}
          >
            <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{d.proposal}</p>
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
            {d.closeReason && CLOSE_NOTE[d.closeReason] && <OpNote tone="info">{CLOSE_NOTE[d.closeReason]}</OpNote>}
            <div className="op-stack">
              <OpMeter label={choice.Yes} value={d.yesCapital} max={d.eligibleCapital} display={`${formatVnd(d.yesCapital)}, ${d.yesPct}%`} tone={liquidation ? 'var(--danger)' : 'var(--ok)'} />
              <OpMeter label={choice.No} value={d.noCapital} max={d.eligibleCapital} display={`${formatVnd(d.noCapital)}, ${d.noPct}%`} tone={liquidation ? 'var(--ok)' : 'var(--danger)'} />
            </div>
            {d.canVote && liquidation && <p className="rd-muted">{RULES}</p>}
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
          sub={`${label('decisionKind', pending.decision.kind)}, Lô ${pending.decision.batchCode}, ${pending.decision.decisionNo}`}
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
