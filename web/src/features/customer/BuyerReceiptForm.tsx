/* Nhận hàng: khách (hoặc nhà đầu tư bao tiêu) nhập số kg vừa cân cùng trại. Trại chỉ bấm Đồng ý trên máy của mình.
   POST /api/shipments/{no}/buyer-receipt. Con thiếu hoặc trả lại thì đánh dấu từng con, số con tự tính theo đó. */
import { useState } from 'react'
import { ClipboardCheck } from '../../shared/ui/icons'
import type { ReceiptRequest, ShipmentLineResponse, ShipmentResponse } from '../../shared/api/api.gen'
import { ErrorNote, FormErrors, Checkbox, DecimalInput, Field, OpBtn, OpConfirm, OpDl, OpError, OpLoading, OpNote, RadioCards, TextArea, formatVnd, useGet, useSend } from '../../shared/ui/console'
import './customer-shopping.css'
import { fmtKg } from './customerData'
import { shortCode } from '../../shared/lib/shortCode'

type BuyerReceipt = { receipt: ReceiptRequest; refuseTranche: boolean }
type Crab = { crabCode: string; lineId: number; weightG: number | null }
type Problem = 'rejected' | 'missing'
const round = (n: number, digits: number) => Math.round(n * 10 ** digits) / 10 ** digits

const useSubmit = (s: ShipmentResponse, onSuccess?: () => void) => useSend<ShipmentResponse, BuyerReceipt>('post', `/api/shipments/${encodeURIComponent(s.shipmentNo)}/buyer-receipt`,
  { success: 'Đã gửi cho trại. Chờ trại bấm đồng ý.', quietError: true, onSuccess })

export function BuyerReceiptForm({ s, credit, prepaid, specName }: { s: ShipmentResponse; credit: number; prepaid: boolean; specName: (code: string) => string }) {
  const lines = s.lines.filter((l) => (l.dispatchedCrabs ?? 0) > 0)
  // Không điền sẵn số trại xuất: tiền tính theo số này nên người nhận phải tự nhập số vừa cân.
  const [kg, setKg] = useState<Record<number, number | null>>({})
  const [withTare, setWithTare] = useState(false)
  const [tare, setTare] = useState<Record<number, number | null>>({})
  const [partial, setPartial] = useState(false)
  const [marks, setMarks] = useState<Record<string, Problem>>({})
  const [keptKg, setKeptKg] = useState<Record<number, number | null>>({})
  const [reason, setReason] = useState('')
  const crabs = useGet<{ crabs: Crab[] }>(partial ? `/api/shipments/${encodeURIComponent(s.shipmentNo)}/weight-report` : null)
  const send = useSubmit(s)

  const codesOf = (problem: Problem, lineId?: number) => !partial ? [] :
    (crabs.data?.crabs ?? []).filter((c) => marks[c.crabCode] === problem && (lineId === undefined || c.lineId === lineId)).map((c) => c.crabCode)
  const value = (l: ShipmentLineResponse) => {
    const received = (l.dispatchedCrabs ?? 0) - codesOf('missing', l.lineId).length
    const rejected = codesOf('rejected', l.lineId).length
    const net = received === 0 ? 0 : round((kg[l.lineId] ?? 0) - (withTare ? tare[l.lineId] ?? 0 : 0), 3)
    const accepted = received - rejected
    return { received, rejected, accepted, net, acceptedKg: accepted === 0 ? 0 : rejected === 0 ? net : keptKg[l.lineId] ?? 0 }
  }
  const values = lines.map((l) => ({ l, ...value(l) }))
  const problems = values.flatMap(({ l, received, rejected, accepted, net, acceptedKg }) => {
    const name = specName(l.specCode)
    if (received === 0) return []
    if (withTare && tare[l.lineId] == null) return [`${name}: nhập khối lượng rổ rỗng.`]
    if (net <= 0) return [`${name}: nhập số kg vừa cân.`]
    if (net > (l.dispatchedKg ?? 0)) return [`${name}: ${fmtKg(net)} nhiều hơn số trại đã xuất ${fmtKg(l.dispatchedKg)}. Kiểm tra lại số cân.`]
    if (rejected > 0 && accepted > 0 && acceptedKg <= 0) return [`${name}: nhập số kg của ${accepted} con bạn nhận.`]
    if (acceptedKg > net) return [`${name}: số kg nhận không được lớn hơn số vừa cân.`]
    return []
  })
  const discrepancy = values.some((v) => v.accepted !== (v.l.dispatchedCrabs ?? 0))
  const lossLimit = s.transportLossAlertPct ?? 5
  const loss = values.map(({ l, received, net }) => {
    const expected = (l.dispatchedKg ?? 0) * received / (l.dispatchedCrabs || 1)
    return expected > 0 && net > 0 ? round((expected - net) / expected * 100, 1) : 0
  }).reduce((a, b) => Math.max(a, b), 0)

  const goods = values.reduce((n, v) => n + Math.round(v.acceptedKg * v.l.pricePerKg), 0)
  const shipped = lines.reduce((n, l) => n + Math.round((l.dispatchedKg ?? 0) * l.pricePerKg), 0)
  const started = lines.some((l) => kg[l.lineId] != null)
  const ready = problems.length === 0 && (!discrepancy || reason.trim().length > 0) && (!partial || crabs.isSuccess)
  const submit = () => send.mutate({
    refuseTranche: false,
    receipt: {
      lines: s.lines.map((l) => {
        const v = values.find((x) => x.l.lineId === l.lineId)
        return {
          lineId: l.lineId, receivedCrabs: v?.received ?? 0, receivedKg: v?.net ?? 0, acceptedCrabs: v?.accepted ?? 0, acceptedKg: v?.acceptedKg ?? 0,
          ...(withTare && v && v.received > 0 ? { grossKg: kg[l.lineId], tareKg: tare[l.lineId] } : {}),
        }
      }),
      rejectedCrabCodes: codesOf('rejected'),
      missingCrabCodes: codesOf('missing'),
      discrepancyReason: discrepancy ? reason.trim() : null,
    },
  })
  const mark = (code: string, problem: Problem, on: boolean) => setMarks((m) => {
    const next = { ...m }
    if (on) next[code] = problem
    else delete next[code]
    return next
  })

  return (
    <form className="op-form receipt-form" aria-label="Nhập số cân nhận hàng" onSubmit={(e) => { e.preventDefault(); if (ready) submit() }}><FormErrors error={send.error}>
      <div className="op-form__row">
        {lines.map((l) => value(l).received > 0 && (
          <Field name={`receipt.lines[${s.lines.indexOf(l)}].${withTare ? 'grossKg' : 'receivedKg'}`} key={l.lineId} label={`${withTare ? 'Cân cả cua và rổ' : 'Số kg vừa cân'} · ${specName(l.specCode)} · ${value(l).received} con`} required hint={`Trại xuất ${fmtKg(l.dispatchedKg)}`}>
            <DecimalInput value={kg[l.lineId] ?? null} onChange={(n) => setKg({ ...kg, [l.lineId]: n })} unit="kg" />
          </Field>
        ))}
        {withTare && lines.map((l) => value(l).received > 0 && (
          <Field name={`receipt.lines[${s.lines.indexOf(l)}].tareKg`} key={`tare-${l.lineId}`} label={`Rổ rỗng · ${specName(l.specCode)}`} required>
            <DecimalInput value={tare[l.lineId] ?? null} onChange={(n) => setTare({ ...tare, [l.lineId]: n })} unit="kg" />
          </Field>
        ))}
      </div>
      <Checkbox checked={withTare} onChange={(on) => { setWithTare(on); setKg({}) }}>Cân cả cua và rổ</Checkbox>
      <Checkbox checked={partial} onChange={setPartial}>Có con thiếu, chết hoặc muốn trả lại</Checkbox>

      {partial && (crabs.isError ? <OpError error={crabs.error} onRetry={() => void crabs.refetch()} /> : !crabs.data ? <OpLoading label="Đang tải danh sách cua…" /> : (
        <>
          <div className="receipt-crabs" role="group" aria-label="Đánh dấu từng con">
            {crabs.data.crabs.map((c) => (
              <div key={c.crabCode}>
                <span>Con <b className="op-mono">{shortCode(c.crabCode)}</b>{c.weightG != null && <small>{c.weightG.toLocaleString('vi-VN')} g</small>}</span>
                <Checkbox checked={marks[c.crabCode] === 'rejected'} onChange={(on) => mark(c.crabCode, 'rejected', on)}><span className="sr-only">Con {shortCode(c.crabCode)} </span>Trả lại</Checkbox>
                <Checkbox checked={marks[c.crabCode] === 'missing'} onChange={(on) => mark(c.crabCode, 'missing', on)}><span className="sr-only">Con {shortCode(c.crabCode)} </span>Thiếu</Checkbox>
              </div>
            ))}
          </div>
          {values.filter((v) => v.rejected > 0 && v.accepted > 0).map((v) => (
            <Field name={`receipt.lines[${s.lines.indexOf(v.l)}].acceptedKg`} key={v.l.lineId} label={`Số kg của ${v.accepted} con bạn nhận · ${specName(v.l.specCode)}`} required hint={`Cân lại sau khi bỏ ${v.rejected} con trả lại`}>
              <DecimalInput value={keptKg[v.l.lineId] ?? null} onChange={(n) => setKeptKg({ ...keptKg, [v.l.lineId]: n })} unit="kg" />
            </Field>
          ))}
          {discrepancy && <Field name="discrepancyReason" label="Lý do" required><TextArea value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} placeholder="Ví dụ: 2 con chết khi mở thùng" /></Field>}
        </>
      ))}

      {loss > lossLimit && problems.length === 0 && <OpNote tone="warn">Hụt {loss.toLocaleString('vi-VN')}% so với lúc xuất, hơn mức thường gặp {lossLimit.toLocaleString('vi-VN')}%. Cân lại một lần cùng trại trước khi gửi.</OpNote>}
      {started && problems.length > 0 && <OpNote tone="danger">{problems.map((p) => <div key={p}>{p}</div>)}</OpNote>}
      {problems.length === 0 && <OpDl items={[
        { label: 'Tiền hàng theo số vừa cân', value: formatVnd(goods) },
        ...(shipped > goods ? [{ label: 'Giảm so với lúc xuất', value: formatVnd(shipped - goods) }] : []),
        { label: prepaid ? 'Trừ vào tiền đã trả' : 'Trừ tiền cọc', value: formatVnd(Math.min(credit, goods)) },
        { label: 'Còn phải trả', value: formatVnd(prepaid ? 0 : Math.max(0, goods - credit)), total: true },
      ]} />}
      <ErrorNote error={send.error} />
      <div className="op-formfoot"><OpBtn type="submit" disabled={!ready || send.isPending}><ClipboardCheck size={17} /> {send.isPending ? 'Đang gửi…' : 'Gửi số cân cho trại'}</OpBtn></div>
    </FormErrors></form>
  )
}

const FAULTS = [
  { value: 'Cua chết', label: 'Cua chết', hint: 'Mở thùng thấy nhiều con đã chết' },
  { value: 'Giao thiếu', label: 'Giao thiếu', hint: 'Số con hoặc số kg ít hơn đơn' },
  { value: 'Sai loại', label: 'Sai loại', hint: 'Không đúng khoảng cân hoặc hạng đã đặt' },
  { value: 'Lỗi khác', label: 'Lỗi khác của trại', hint: 'Ghi rõ ở ô bên dưới' },
]

/** Trả cả chuyến vì lỗi của trại: trại đồng ý thì hoàn cọc của đợt. */
export function FarmFaultDialog({ s, onClose }: { s: ShipmentResponse; onClose: () => void }) {
  const [fault, setFault] = useState<string | null>(null)
  const [detail, setDetail] = useState('')
  const send = useSubmit(s, onClose)
  return (
    <OpConfirm title="Trả cả chuyến vì lỗi của trại" confirmLabel="Gửi yêu cầu trả hàng" variant="danger" pending={send.isPending} error={send.error}
      disabled={!fault || detail.trim().length < 3} onClose={onClose}
      onConfirm={() => send.mutate({
        refuseTranche: true,
        receipt: {
          lines: s.lines.map((l) => ({ lineId: l.lineId, receivedCrabs: l.dispatchedCrabs ?? 0, receivedKg: l.dispatchedKg ?? 0, acceptedCrabs: 0, acceptedKg: 0 })),
          rejectedCrabCodes: null, discrepancyReason: `${fault}: ${detail.trim()}`,
        },
      })}>
      <OpNote tone="info">Trại bấm đồng ý thì chuyến này huỷ, bạn được hoàn tiền cọc và trại mang cua về. Trại không đồng ý thì hai bên kiểm lại rồi gửi lại.</OpNote>
      <RadioCards name="farm-fault" value={fault} onChange={setFault} options={FAULTS} />
      <Field name="discrepancyReason" label="Mô tả" required hint="Trại đọc nội dung này để đối chiếu"><TextArea value={detail} maxLength={280} onChange={(e) => setDetail(e.target.value)} placeholder="Ví dụ: 7 trong 10 con đã chết khi mở thùng" /></Field>
    </OpConfirm>
  )
}
