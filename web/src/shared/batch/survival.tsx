/* WF3: tỷ lệ sống và biểu quyết thanh lý sớm, dùng chung cho nhà đầu tư và người nuôi.
   GET /api/batches/{code}/survival-status trả số hiện tại kể cả khi chưa có phiếu nào. */
import type { SurvivalStatusResponse } from '../api/api.gen'
import { OpFacts, OpNote, OpPanel } from '../ui/console'

export const NO_DATA = 'Chưa đủ dữ liệu'

/** Phiếu thanh lý sớm hỏi "bán ngay hay nuôi tiếp", nên hai lựa chọn phải nói rõ điều đó chứ không chỉ Đồng ý / Không đồng ý. */
export const choiceLabels = (kind: string): Record<string, string> => kind === 'EarlyLiquidation'
  ? { Yes: 'Đồng ý thanh lý sớm', No: 'Tiếp tục nuôi' }
  : kind === 'SurplusSale'
    ? { Yes: 'Giảm giá, bán thêm trên web', No: 'Dừng bán, chia cua' }
    : { Yes: 'Đồng ý', No: 'Không đồng ý' }

export const percent = (value: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(value)

/** Làm tròn xuống hai chữ số như máy chủ, để 28/40 đúng là 70% và 27/40 là 67,5%. */
export const survivalRate = (alive: number, baseCount: number) => Math.floor((alive * 10_000) / baseCount) / 100

export const aliveText = (baseCount: number | null, dead: number | null) =>
  baseCount === null || dead === null || baseCount <= 0
    ? NO_DATA
    : `${baseCount - dead}/${baseCount} con còn sống (${percent(survivalRate(baseCount - dead, baseCount))}%)`

/** Câu giải thích cho phiếu đã kết thúc mà kết quả dễ bị hiểu sai. */
export const CLOSE_NOTE: Record<string, string> = {
  NoVotes: 'Không có phiếu hợp lệ nên đề nghị thanh lý không được thông qua. Đây không phải là nhà đầu tư đã đồng ý nuôi tiếp.',
  NoLiveStock: 'Phiếu bị huỷ vì Lô không còn cua sống.',
}

/** Phiếu cua còn lại: không ai bỏ phiếu hay hoà thì giảm giá, nên câu giải thích khác phiếu thanh lý sớm. */
const SURPLUS_CLOSE_NOTE: Record<string, string> = {
  NoVotes: 'Không ai bỏ phiếu nên áp dụng mặc định: giảm giá và bán thêm trên web.',
  NoResult: 'Lô qua hạn bán mà còn cua và chưa có kết quả biểu quyết nên áp dụng mặc định: giảm giá và bán thêm trên web.',
  SoldOut: 'Phiếu được huỷ vì cua đã bán hết trước khi chốt.',
  TooFew: 'Phiếu được huỷ vì cua còn lại ít hơn một đơn tối thiểu: hết hạn bán thì chia cho nhà đầu tư.',
  Superseded: 'Phiếu cũ hỏi có cho bán ngoài web không. Hệ thống không còn bán ngoài web nên phiếu này được huỷ.',
}

export const closeNote = (kind: string, reason: string | null | undefined) =>
  !reason ? undefined : kind === 'SurplusSale' ? SURPLUS_CLOSE_NOTE[reason] : CLOSE_NOTE[reason]

export const NO_NEW_RISK = 'Chưa có cua chết thêm hay sự cố mới sau lần biểu quyết trước nên chưa đề nghị lại được.'

export function SurvivalSummary({ status: s, audience }: { status: SurvivalStatusResponse; audience: 'operator' | 'investor' }) {
  if (!s.applies) return null
  const noNewRisk = s.canPropose && s.needsNewIncident && s.incidents.length === 0
  const blocked = noNewRisk ? NO_NEW_RISK : s.proposeBlockedReason
  return (
    <OpPanel title="Tỷ lệ sống và biểu quyết">
      {s.baseCount === null || s.alive === null || s.survivalPct === null ? (
        <OpNote tone="info">Đang nhận cua. Tỷ lệ sống được tính sau khi chốt số cua đã nhận.</OpNote>
      ) : (
        <OpFacts items={[
          { label: 'Cua còn sống', value: `${s.alive}/${s.baseCount} con` },
          { label: 'Tỷ lệ sống', value: `${percent(s.survivalPct)}%` },
          { label: 'Đã chết', value: `${s.dead} con`, tone: s.dead ? 'danger' : undefined },
          { label: 'Đã qua mốc', value: s.passedThresholds.length ? s.passedThresholds.map((t) => `${t}%`).join(', ') : 'Chưa mốc nào' },
          { label: 'Mốc tự mở phiếu kế tiếp', value: s.nextThreshold === null ? 'Đã dùng hết mốc tự động' : `${s.nextThreshold}%` },
          ...(audience === 'operator' ? [{ label: 'Đề nghị thanh lý sớm', value: blocked ? 'Chưa được đề nghị' : 'Được đề nghị' }] : []),
        ]} />
      )}
      {s.depleted && <OpNote tone="danger">Lô không còn cua sống. Trại đã dừng nuôi, không mở phiếu bán cua; Lô chờ đối soát tổn thất.</OpNote>}
      {s.openDecisionNo && <OpNote tone="info">Đang có phiếu biểu quyết mở ({s.openDecisionNo}).</OpNote>}
      {s.disbursementHold && <OpNote tone="warn">Tạm giữ giải ngân: {s.disbursementHold}</OpNote>}
      {audience === 'operator' && blocked && !s.openDecisionNo && !s.depleted && <small className="rd-muted">{blocked}</small>}
    </OpPanel>
  )
}
