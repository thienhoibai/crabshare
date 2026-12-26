/* Bước 3 của luồng góp vốn (UC10, BR-057): hai ô cạnh nhau, số tiền "hoặc" tỷ lệ % vốn mục tiêu; gõ ô này thì ô kia tự tính, rồi giữ chỗ.
   POST /api/batches/{code}/contributions { amount } hoặc { pct }. Giữ chỗ có hạn; quá hạn mà chưa chuyển khoản thì chỗ được trả lại.
   Lô cũ: góp xong thì Lô phải vừa đủ vốn hoặc còn ít nhất bằng mức góp tối thiểu. Lô mới (signFirst): mỗi người một khoảng góp do máy chủ tính, người cuối lấy được phần lẻ.
   Giữ chỗ nhiều lần mà không chuyển khoản thì phải chờ mới giữ lại được.
   Hợp đồng mẫu của Lô xem được ngay ở bước này, trước khi giữ chỗ. */
import { useState } from 'react'
import type { ContributionResponse, FundingBatchResponse, PartySiteResponse, ReserveContributionRequest } from '../../../shared/api/api.gen'
import {
  DecimalInput, Field, MoneyInput, OpBtn, OpConfirm, OpDl, OpFacts, OpFundingMeter, OpNote, OpPanel, formatDateTime, formatVnd, moneyToWords, openFile, useGet, useSend,
} from '../../../shared/ui/console'
import { enc } from '../investorShared'
import { amountBlockMessage, ownLimitMessage, retryTime, waitsForPlace } from './amountBlock'
import '../investorPages.css'
import { LotName } from '../../../shared/lots/lots'

export function AmountStep({ f, hasConfirmed, mine, onReserved, onContract }: {
  f: FundingBatchResponse
  hasConfirmed: boolean
  /** Phần đã góp và đang giữ của tôi ở Lô; null khi chưa tải được. */
  mine: number | null
  onReserved: () => void
  onContract: () => void
}) {
  const [typedAmount, setAmount] = useState<number | null>(null)
  const [typedPct, setPct] = useState<number | null>(null)
  /** Người dùng nhập tỷ lệ sau cùng thì gửi tỷ lệ, để máy chủ tự quy đổi. */
  const [typedByPct, setByPct] = useState(false)
  const [confirming, setConfirming] = useState(false)
  const reserve = useSend<ContributionResponse, ReserveContributionRequest>('post', `/api/batches/${enc(f.batchCode)}/contributions`, {
    success: (c) => `Đã giữ chỗ ${formatVnd(c.amount)} tới ${formatDateTime(c.expiresAt)}.`,
    quietError: true,
    onSuccess: () => { setConfirming(false); onReserved() },
  })

  /** Hợp đồng in địa chỉ liên hệ của Bên B lấy từ sổ địa chỉ; chưa có thì nhắc trước khi giữ chỗ, vì file đã lập không sửa được. */
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })

  const room = f.remainingCapacity
  // Lô mới có khoảng góp riêng cho từng người (máy chủ tính); Lô cũ từ mức góp tối thiểu tới phần còn nhận.
  const min = f.signFirst ? f.myMin : f.minContribution
  const max = f.signFirst ? f.myMax : room
  const pctOf = (value: number) => f.targetCapital <= 0 ? null : Math.round((value / f.targetCapital) * 10_000) / 100
  /** Chỉ góp được đúng một số tiền thì điền sẵn và khoá ô. */
  const fixed = f.signFirst && !f.amountBlock && min === max ? min : null
  const byPct = fixed === null && typedByPct
  const pct = fixed === null ? typedPct : pctOf(fixed)
  // Quy đổi tỷ lệ làm tròn tới đồng nên có thể lệch 1 đồng so với mức cho phép; máy chủ chỉnh về đúng mức.
  const amount = fixed ?? (f.signFirst && byPct && typedAmount !== null
    ? Math.abs(typedAmount - min) === 1 ? min : Math.abs(typedAmount - max) === 1 ? max : typedAmount
    : typedAmount)
  const pctOk = pct === null || Math.round(pct * 100) / 100 === pct
  const pctProblem = byPct && !pctOk ? 'Tỷ lệ nhận tối đa hai chữ số thập phân.' : null
  /** Lô cũ: số lớn nhất góp được mà chưa góp hết phần còn lại, vì phải chừa lại ít nhất một mức góp tối thiểu cho người sau. */
  const maxPartial = room - f.minContribution
  const leavesTooLittle = (value: number) => !f.signFirst && room - value > 0 && room - value < f.minContribution
  const amountProblem = amount === null || amount <= 0 || pctProblem ? null
    : amount < min ? `${f.signFirst ? 'Số tiền góp tối thiểu là' : 'Góp tối thiểu'} ${formatVnd(min)}.`
      : amount > max
        ? !f.signFirst ? `Lô chỉ còn nhận ${formatVnd(room)}.`
          : mine === null ? `Bạn góp tối đa ${formatVnd(max)}.`
          : f.maxPerInvestor !== null && max === f.maxPerInvestor - mine ? `${ownLimitMessage(f.maxPerInvestor, mine)}.`
            : `Lô chỉ còn nhận tối đa ${formatVnd(max)}.`
        : leavesTooLittle(amount)
          ? maxPartial >= f.minContribution ? `Góp tối đa ${formatVnd(maxPartial)}, hoặc góp đủ ${formatVnd(room)}.` : `Hãy góp đủ ${formatVnd(room)}.`
          : null
  const problem = pctProblem ?? amountProblem
  // Nút góp hết phần còn lại chỉ có ở Lô cũ: ở Lô mới số đó có thể vượt trần của tôi.
  const quick = fixed !== null ? [] : [min, 5_000_000, 10_000_000, 20_000_000, 50_000_000, ...(f.signFirst ? [] : [room])]
    .filter((v, i, all) => v >= min && v <= max && !leavesTooLittle(v) && all.indexOf(v) === i)
  const blockedNote = f.reserveBlockedUntil && (
    <OpNote tone="warn">Bạn đã giữ chỗ nhiều lần ở Lô này mà chưa chuyển khoản. Bạn giữ chỗ lại được sau {retryTime(f.reserveBlockedUntil)}.</OpNote>
  )
  const openContract = () => void openFile(`/api/batches/${enc(f.batchCode)}/contract-preview`)
  /** Gõ số tiền thì ô tỷ lệ tự hiện tỷ lệ tương ứng (làm tròn hai chữ số), vẫn gửi số tiền. */
  const typeAmount = (value: number | null) => {
    setAmount(value)
    setByPct(false)
    setPct(value === null ? null : pctOf(value))
  }
  const typePct = (value: number | null) => {
    setPct(value)
    setByPct(value !== null)
    setAmount(value === null ? null : Math.round((value / 100) * f.targetCapital))
  }

  const closed = !f.isOpen ? 'Lô đã hết hạn hoặc đã chốt vốn.'
    : f.signFirst ? (f.amountBlock ? amountBlockMessage(f, mine) : null)
      : room < f.minContribution ? 'Phần còn lại không đủ cho mức góp tối thiểu.' : null
  if (closed) {
    return (
      <OpPanel title="Số tiền góp">
        <OpNote tone="info">{closed}</OpNote>
        {/* Hết giờ giữ chỗ của người khác mà tôi vẫn đang phải chờ thì nói luôn cả hai giờ. */}
        {f.isOpen && waitsForPlace(f) && blockedNote}
        <div className="op-formfoot">
          {hasConfirmed
            ? <OpBtn onClick={onContract}>Hợp đồng của khoản đã góp</OpBtn>
            : <a className="rd-btn rd-btn--primary" href="/investor/batches">Xem Lô khác</a>}
        </div>
      </OpPanel>
    )
  }

  return (
    <OpPanel title="Số tiền góp" subtitle={`Giữ chỗ ${f.reservationMinutes} phút để ${f.signFirst ? 'ký hợp đồng và chuyển khoản' : 'chuyển khoản'}. Quá hạn mà tiền chưa về thì chỗ được trả lại.`}>
      {/* Lô còn nhận bao nhiêu: đã góp so với mục tiêu, phần đang có người giữ chỗ, phần còn góp được. */}
      <OpFundingMeter label="Đã góp" confirmed={f.confirmedCapital} reserved={f.reservedCapital} target={f.targetCapital} />
      <OpFacts items={[
        { label: 'Lô còn nhận', value: formatVnd(room) },
        { label: 'Góp tối thiểu', value: formatVnd(min) },
        ...(f.signFirst ? [{ label: 'Bạn góp tối đa', value: formatVnd(max) }] : []),
      ]} />
      <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (amount && !problem) { reserve.reset(); setConfirming(true) } }}>
        <div className="inv-amount-or">
          <Field name="amount" label="Số tiền" required error={amountProblem}
            hint={f.signFirst || maxPartial >= f.minContribution ? `Từ ${formatVnd(min)} đến ${formatVnd(max)}` : `Góp đủ ${formatVnd(room)}`}>
            <MoneyInput value={fixed ?? typedAmount} onChange={typeAmount} max={f.maxCapital} disabled={fixed !== null} autoComplete="off" />
          </Field>
          <span className="inv-amount-or__word">hoặc</span>
          <Field label="Tỷ lệ vốn mục tiêu" error={pctProblem} hint={`Phần trăm của ${formatVnd(f.targetCapital)}`}>
            <DecimalInput value={pct} onChange={typePct} unit="%" disabled={fixed !== null} autoComplete="off" />
          </Field>
        </div>
        {quick.length > 0 && (
          <div className="op-inline">
            {quick.map((q) => <OpBtn key={q} type="button" variant={amount === q ? 'selected' : 'ghost'} sm onClick={() => typeAmount(q)}>{formatVnd(q)}</OpBtn>)}
          </div>
        )}
        {sites.data?.length === 0 && (
          <OpNote tone="warn">Hợp đồng cần địa chỉ của bạn nhưng bạn chưa khai. <a className="op-link" href="/investor/sites">Thêm địa chỉ</a> trước khi giữ chỗ.</OpNote>
        )}
        {blockedNote}
        <div className="op-formfoot">
          {hasConfirmed && <OpBtn type="button" variant="ghost" onClick={onContract}>Hợp đồng đã có</OpBtn>}
          <OpBtn type="button" variant="ghost" onClick={openContract}>Xem hợp đồng mẫu</OpBtn>
          <OpBtn type="submit" disabled={!amount || !!problem || !!blockedNote}>Giữ chỗ {f.reservationMinutes} phút</OpBtn>
        </div>
      </form>

      {confirming && amount && (
        <OpConfirm
          title={`Giữ chỗ ${formatVnd(amount)}`}
          sub={<LotName code={f.batchCode} />}
          confirmLabel="Giữ chỗ"
          pending={reserve.isPending}
          error={reserve.error}
          onConfirm={() => reserve.mutate(byPct ? { pct } : { amount })}
          onClose={() => setConfirming(false)}
        >
          <OpDl items={[
            { label: 'Số tiền góp', value: formatVnd(amount) },
            { label: 'Bằng chữ', value: moneyToWords(amount) },
            { label: 'Giữ chỗ trong', value: `${f.reservationMinutes} phút` },
          ]} />
        </OpConfirm>
      )}
    </OpPanel>
  )
}
