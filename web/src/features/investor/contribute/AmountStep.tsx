/* Bước 3 của luồng góp vốn (UC10, BR-057): hai ô cạnh nhau, số tiền "hoặc" tỷ lệ % vốn mục tiêu; gõ ô này thì ô kia tự tính, rồi giữ chỗ.
   POST /api/batches/{code}/contributions { amount } hoặc { pct }. Giữ chỗ có hạn; quá hạn mà chưa chuyển khoản thì chỗ được trả lại.
   Góp xong thì Lô phải vừa đủ vốn hoặc còn ít nhất bằng mức góp tối thiểu. Giữ chỗ nhiều lần mà không chuyển khoản thì phải chờ mới giữ lại được.
   Hợp đồng mẫu của Lô xem được ngay ở bước này, trước khi giữ chỗ. */
import { useState } from 'react'
import type { ContributionResponse, FundingBatchResponse, PartySiteResponse, ReserveContributionRequest } from '../../../shared/api/api.gen'
import {
  DecimalInput, Field, MoneyInput, OpBtn, OpConfirm, OpDl, OpFacts, OpFundingMeter, OpNote, OpPanel, formatDateTime, formatVnd, moneyToWords, openFile, useGet, useSend,
} from '../../../shared/ui/console'
import { enc } from '../investorShared'
import '../investorPages.css'
import { LotName } from '../../../shared/lots/lots'

export function AmountStep({ f, hasConfirmed, onReserved, onContract }: {
  f: FundingBatchResponse
  hasConfirmed: boolean
  onReserved: () => void
  onContract: () => void
}) {
  const [amount, setAmount] = useState<number | null>(null)
  const [pct, setPct] = useState<number | null>(null)
  /** Người dùng nhập tỷ lệ sau cùng thì gửi tỷ lệ, để máy chủ tự quy đổi. */
  const [byPct, setByPct] = useState(false)
  const [confirming, setConfirming] = useState(false)
  const reserve = useSend<ContributionResponse, ReserveContributionRequest>('post', `/api/batches/${enc(f.batchCode)}/contributions`, {
    success: (c) => `Đã giữ chỗ ${formatVnd(c.amount)} tới ${formatDateTime(c.expiresAt)}.`,
    quietError: true,
    onSuccess: () => { setConfirming(false); onReserved() },
  })

  /** Hợp đồng in địa chỉ liên hệ của Bên B lấy từ sổ địa chỉ; chưa có thì nhắc trước khi giữ chỗ, vì file đã lập không sửa được. */
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })

  const room = f.remainingCapacity
  const pctOk = pct === null || Math.round(pct * 100) / 100 === pct
  const pctProblem = byPct && !pctOk ? 'Tỷ lệ nhận tối đa hai chữ số thập phân.' : null
  /** Số lớn nhất góp được mà chưa góp hết phần còn lại: phải chừa lại ít nhất một mức góp tối thiểu cho người sau. */
  const maxPartial = room - f.minContribution
  const leavesTooLittle = (value: number) => room - value > 0 && room - value < f.minContribution
  const amountProblem = amount === null || amount <= 0 || pctProblem ? null
    : amount < f.minContribution ? `Góp tối thiểu ${formatVnd(f.minContribution)}.`
      : amount > room ? `Lô chỉ còn nhận ${formatVnd(room)}.`
        : leavesTooLittle(amount)
          ? maxPartial >= f.minContribution ? `Góp tối đa ${formatVnd(maxPartial)}, hoặc góp đủ ${formatVnd(room)}.` : `Hãy góp đủ ${formatVnd(room)}.`
          : null
  const problem = pctProblem ?? amountProblem
  const quick = [f.minContribution, 5_000_000, 10_000_000, 20_000_000, 50_000_000, room]
    .filter((v, i, all) => v >= f.minContribution && v <= room && !leavesTooLittle(v) && all.indexOf(v) === i)
  const blockedUntil = f.reserveBlockedUntil
  const openContract = () => void openFile(`/api/batches/${enc(f.batchCode)}/contract-preview`)
  /** Gõ số tiền thì ô tỷ lệ tự hiện tỷ lệ tương ứng (làm tròn hai chữ số), vẫn gửi số tiền. */
  const typeAmount = (value: number | null) => {
    setAmount(value)
    setByPct(false)
    setPct(value === null || f.targetCapital <= 0 ? null : Math.round((value / f.targetCapital) * 10_000) / 100)
  }
  const typePct = (value: number | null) => {
    setPct(value)
    setByPct(value !== null)
    setAmount(value === null ? null : Math.round((value / 100) * f.targetCapital))
  }

  if (!f.isOpen || room < f.minContribution) {
    return (
      <OpPanel title="Số tiền góp">
        <OpNote tone="info">{!f.isOpen ? 'Lô đã hết hạn hoặc đã chốt vốn.' : 'Phần còn lại không đủ cho mức góp tối thiểu.'}</OpNote>
        <div className="op-formfoot">
          {hasConfirmed
            ? <OpBtn onClick={onContract}>Hợp đồng của khoản đã góp</OpBtn>
            : <a className="rd-btn rd-btn--primary" href="/investor/batches">Xem Lô khác</a>}
        </div>
      </OpPanel>
    )
  }

  return (
    <OpPanel title="Số tiền góp" subtitle={`Giữ chỗ ${f.reservationMinutes} phút để chuyển khoản. Quá hạn mà tiền chưa về thì chỗ được trả lại.`}>
      {/* Lô còn nhận bao nhiêu: đã góp so với mục tiêu, phần đang có người giữ chỗ, phần còn góp được. */}
      <OpFundingMeter label="Đã góp" confirmed={f.confirmedCapital} reserved={f.reservedCapital} target={f.targetCapital} />
      <OpFacts items={[
        { label: 'Lô còn nhận', value: formatVnd(room) },
        { label: 'Góp tối thiểu', value: formatVnd(f.minContribution) },
      ]} />
      <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (amount && !problem) { reserve.reset(); setConfirming(true) } }}>
        <div className="inv-amount-or">
          <Field name="amount" label="Số tiền" required error={amountProblem}
            hint={maxPartial >= f.minContribution ? `Từ ${formatVnd(f.minContribution)} đến ${formatVnd(room)}` : `Góp đủ ${formatVnd(room)}`}>
            <MoneyInput value={amount} onChange={typeAmount} max={f.maxCapital} autoComplete="off" />
          </Field>
          <span className="inv-amount-or__word">hoặc</span>
          <Field label="Tỷ lệ vốn mục tiêu" error={pctProblem} hint={`Phần trăm của ${formatVnd(f.targetCapital)}`}>
            <DecimalInput value={pct} onChange={typePct} unit="%" autoComplete="off" />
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
        {blockedUntil && (
          <OpNote tone="warn">Bạn đã giữ chỗ nhiều lần ở Lô này mà chưa chuyển khoản. Bạn giữ chỗ lại được sau {formatDateTime(blockedUntil)}.</OpNote>
        )}
        <div className="op-formfoot">
          {hasConfirmed && <OpBtn type="button" variant="ghost" onClick={onContract}>Hợp đồng đã có</OpBtn>}
          <OpBtn type="button" variant="ghost" onClick={openContract}>Xem hợp đồng mẫu</OpBtn>
          <OpBtn type="submit" disabled={!amount || !!problem || !!blockedUntil}>Giữ chỗ {f.reservationMinutes} phút</OpBtn>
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
