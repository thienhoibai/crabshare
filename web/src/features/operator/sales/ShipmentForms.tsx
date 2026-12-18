/* Hai form của một chuyến giao: xuất hàng với cân lần một (BR-164) và nhận hàng với cân lần hai, lập biên bản nghiệm thu (BR-165).
   Form nhận hàng mặc định là "khách nhận đủ": chỉ cần số cân lần hai. Các ô số con, kg chấp nhận, mã cua bị từ chối và lý do
   chỉ hiện khi đánh dấu có chênh lệch. */
import { useState } from 'react'
import { ClipboardCheck, PackageCheck } from '../../../shared/ui/icons'
import type { AllocationResponse, DispatchRequest, ExcludedCrabOutcome, ReceiptRequest, ResolveExcludedCrabsRequest, ShipmentLineResponse, ShipmentResponse, TrancheLineStatus } from '../../../shared/api/api.gen'
import { Checkbox, DecimalInput, Field, Input, NumberInput, OpBtn, OpConfirm, OpMore, OpNote, OpPanel, RadioCards, TextArea, useSend } from '../../../shared/ui/console'
import { enc, fmtKg } from './common'
import './sales.css'

type NameOf = (specCode: string) => string
const pctFmt = (n: number) => n.toLocaleString('vi-VN', { maximumFractionDigits: 1 })

/** Xuất hàng: số con của từng dòng bằng số con đã phân bổ, người nuôi cân và ghi kg. */
export function DispatchForm({ s, mark, ordered, allocated, nameOf }: { s: ShipmentResponse; mark?: string; ordered?: TrancheLineStatus[]; allocated: Record<number, number> | null; nameOf: NameOf }) {
  // Điền sẵn kg xuất bằng tổng cân lúc phân hạng của các con đã phân bổ; người nuôi chỉ sửa khi cân lại thấy khác (lệch tối đa theo tham số).
  const [kg, setKg] = useState<Record<number, number | null>>(() => ({
    ...Object.fromEntries(s.lines.filter(l => l.dispatchWeight).map(l => [l.lineId, l.dispatchWeight!.gradedKg])),
    ...Object.fromEntries((s.reviews?.find(r => r.stage === 'Dispatch')?.dispatch?.lines ?? []).map(l => [l.lineId, l.dispatchedKg])),
  }))
  const [transport, setTransport] = useState(s.transportCondition ?? '')
  const [confirm, setConfirm] = useState(false)
  const dispatch = useSend<ShipmentResponse, DispatchRequest>('post', `/api/shipments/${enc(s.shipmentNo)}/dispatch`, {
    success: result => result.status === 'Dispatched' ? 'Đã xuất hàng.' : result.status === 'Cancelled' ? 'Đã huỷ đợt do thiếu từ 25%.' : 'Đã gửi phương án giao thiếu cho nhà hàng.',
    quietError: true,
    onSuccess: () => setConfirm(false),
  })
  const count = (line: ShipmentLineResponse) => allocated?.[line.lineId] ?? 0
  // Chưa đủ cua như khách đặt thì nói rõ đã gán được bao nhiêu trên số đặt.
  const countText = (line: ShipmentLineResponse) => {
    const want = line.committedKg == null ? ordered?.find((o) => o.lineId === line.lineId)?.orderedCrabs : undefined
    return want !== undefined && want > count(line) ? `mới có ${count(line)}/${want} con` : `${count(line)} con`
  }
  const lines = s.lines.filter((l) => count(l) > 0)
  const outOfRange = (l: ShipmentLineResponse) => {
    const r = l.dispatchWeight, v = kg[l.lineId]
    return !!r && v != null && (v < r.minKg || v > r.maxKg)
  }
  const ready = lines.length > 0 && lines.every((l) => (kg[l.lineId] ?? 0) > 0 && !outOfRange(l))
  const totalCrabs = lines.reduce((n, l) => n + count(l), 0)
  const totalKg = lines.reduce((n, l) => n + (kg[l.lineId] ?? 0), 0)
  const body: DispatchRequest = {
    lines: s.lines.map((l) => ({ lineId: l.lineId, dispatchedCrabs: count(l), dispatchedKg: count(l) > 0 ? kg[l.lineId] ?? 0 : 0 })),
    transportCondition: transport.trim() || null,
  }

  return (
    <OpPanel accent className="os-noprint" title="Cân xuất giao" titleMark={mark}>
      <p>Kg xuất đã điền sẵn theo cân lúc phân hạng của đúng các con đã phân bổ. Cân lại trước khi xuất; nếu số cân khác thì sửa trong khoảng cho phép.</p>
      {allocated && totalCrabs === 0 && <OpNote tone="danger">Chưa có cua nào được phân bổ cho đợt này nên chưa xuất được.</OpNote>}
      <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (ready) { dispatch.reset(); setConfirm(true) } }}>
        <div className="op-form__row">
          {lines.map((l) => (
            <Field key={l.lineId} label={`${nameOf(l.specCode)} · ${countText(l)}`} required
              hint={l.dispatchWeight ? `Cân lúc phân hạng ${fmtKg(l.dispatchWeight.gradedKg)} · cho phép ${fmtKg(l.dispatchWeight.minKg)} – ${fmtKg(l.dispatchWeight.maxKg)} (±${l.dispatchWeight.tolerancePct}%)` : undefined}
              error={outOfRange(l) ? `Lệch quá ${l.dispatchWeight!.tolerancePct}% so với cân lúc phân hạng. Hãy cân lại.` : undefined}>
              <DecimalInput value={kg[l.lineId] ?? null} onChange={(v) => setKg({ ...kg, [l.lineId]: v })} unit="kg" placeholder="Khối lượng thực xuất" />
            </Field>
          ))}
        </div>
        <OpMore label="Tuỳ chọn thêm">
          <Field label="Điều kiện vận chuyển">
            <Input value={transport} onChange={(e) => setTransport(e.target.value)} maxLength={300} />
          </Field>
        </OpMore>
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!ready}><PackageCheck size={17} /> Xuất hàng</OpBtn>
        </div>
      </form>

      {confirm && (
        <OpConfirm
          title="Xuất hàng"
          sub={`${totalCrabs} con · ${fmtKg(totalKg)}`}
          confirmLabel="Xuất hàng"
          pending={dispatch.isPending}
          error={dispatch.error}
          onConfirm={() => dispatch.mutate(body)}
          onClose={() => setConfirm(false)}
        >
          <p>Sau khi xuất không sửa được số cân lần một.</p>
          {s.lines.some(l => l.committedKg != null ? (kg[l.lineId] ?? 0) < l.committedKg : count(l) < (l.committedCrabs ?? 0)) &&
            <OpNote tone="danger">Lượng cân chưa đủ cam kết. Khi chốt, đợt thiếu từ 25% sẽ bị huỷ và lập lệnh hoàn. Nếu thiếu ít hơn, hệ thống gửi phương án cho nhà hàng và giữ chuyến tại trại.</OpNote>}
        </OpConfirm>
      )}
    </OpPanel>
  )
}

type ReceiptLine = { receivedCrabs: number | null; receivedKg: number | null; acceptedCrabs: number | null; acceptedKg: number | null }

/** Nhận hàng: cân lần hai; khi có chênh lệch thì ghi thêm số con, kg khách chấp nhận, mã cua bị từ chối và lý do. */
export function ReceiptForm({ s, mark, shipped, nameOf, buyer = false, issue = false }: { issue?: boolean; s: ShipmentResponse; mark?: string; shipped: Pick<AllocationResponse,'crabCode'|'crabSpecCode'|'lineSpecCode'>[]; nameOf: NameOf; buyer?: boolean }) {
  const [withTare, setWithTare] = useState(false)
  const [tare, setTare] = useState<Record<number, number | null>>({})
  const [refuseAll, setRefuseAll] = useState(false)
  const [missing, setMissing] = useState('')
  const [rejectedText, setRejectedText] = useState('')
  const [lines, setLines] = useState<Record<number, ReceiptLine>>(() => Object.fromEntries(s.lines.map((l) => [l.lineId, {
    receivedCrabs: l.receivedCrabs ?? l.dispatchedCrabs ?? 0,
    // Điền sẵn bằng cân lần một: cân lần hai chỉ sửa khi số cân thực tế khác (hao hụt vận chuyển). Không được vượt cân lần một.
    receivedKg: l.receivedKg ?? l.dispatchedKg,
    acceptedCrabs: l.acceptedCrabs ?? l.receivedCrabs ?? l.dispatchedCrabs ?? 0,
    acceptedKg: l.acceptedKg,
  }])))
  // Biên bản cũ đã có chênh lệch thì mở sẵn phần chi tiết.
  const [partial, setPartial] = useState(() => issue || !!s.acceptance && (s.acceptance.rejectedCrabs > 0 || !!s.acceptance.discrepancyReason
    || s.lines.some((l) => l.receivedCrabs !== l.dispatchedCrabs || l.acceptedKg !== l.receivedKg)))
  const [rejected, setRejected] = useState<string[]>([])
  const [reason, setReason] = useState(s.acceptance?.discrepancyReason ?? '')
  const [confirm, setConfirm] = useState(false)
  const receipt = useSend<ShipmentResponse, ReceiptRequest | { receipt: ReceiptRequest; refuseTranche: boolean }>('post', `/api/shipments/${enc(s.shipmentNo)}/${buyer ? 'buyer-receipt' : 'receipt'}`, {
    success: buyer ? 'Đã gửi biên bản cho trại.' : 'Đã lập biên bản. Chờ khách xác nhận.',
    quietError: true,
    onSuccess: () => setConfirm(false),
  })

  const set = (lineId: number, patch: Partial<ReceiptLine>) => setLines({ ...lines, [lineId]: { ...lines[lineId], ...patch } })
  /** Số liệu gửi đi của một dòng: nhận đủ thì số con bằng số xuất và kg chấp nhận bằng kg cân lần hai. */
  const value = (l: ShipmentLineResponse) => {
    const v = lines[l.lineId]
    const sent = l.dispatchedCrabs ?? 0
    const net = Math.round(((v.receivedKg ?? 0) - (withTare ? tare[l.lineId] ?? 0 : 0)) * 1000) / 1000
    return partial
      ? { lineId: l.lineId, receivedCrabs: v.receivedCrabs ?? 0, receivedKg: net, acceptedCrabs: v.acceptedCrabs ?? 0, acceptedKg: v.acceptedKg ?? 0 }
      : { lineId: l.lineId, receivedCrabs: sent, receivedKg: net, acceptedCrabs: sent, acceptedKg: sent > 0 ? net : 0 }
  }
  const values = s.lines.map(l => ({
    ...value(l), ...(withTare && (l.dispatchedCrabs ?? 0) > 0 ? { grossKg: lines[l.lineId].receivedKg, tareKg: tare[l.lineId] } : {}),
  }))
  const problems = s.lines.flatMap((l, i) => {
    const v = values[i]
    const name = nameOf(l.specCode)
    const out: string[] = []
    if (withTare && (l.dispatchedCrabs ?? 0) > 0 && tare[l.lineId] == null) out.push(name + ': nhập khối lượng bì.')
    if (v.receivedKg < 0 || (v.receivedCrabs > 0) !== (v.receivedKg > 0)) out.push(name + ': kiểm tra khối lượng tịnh.')
    if (v.receivedKg > (l.dispatchedKg ?? 0)) out.push(`${name}: cua thực nhận ${fmtKg(v.receivedKg)} vượt mức đã xuất ${fmtKg(l.dispatchedKg)}. Kiểm tra lại số cân.`)
    if (v.receivedCrabs > (l.dispatchedCrabs ?? 0)) out.push(`${name}: số con nhận vượt số con xuất (${l.dispatchedCrabs ?? 0}).`)
    if (v.acceptedCrabs > v.receivedCrabs) out.push(`${name}: số con chấp nhận vượt số con nhận.`)
    if (v.acceptedKg > v.receivedKg) out.push(`${name}: kg chấp nhận vượt kg nhận.`)
    if ((v.acceptedCrabs > 0) !== (v.acceptedKg > 0)) out.push(`${name}: thiếu kg ${partial ? 'chấp nhận' : 'cân lần hai'}.`)
    return out
  })
  const discrepancy = s.lines.some((l, i) => values[i].receivedCrabs !== (l.dispatchedCrabs ?? 0) || values[i].acceptedCrabs !== values[i].receivedCrabs)
  // Hao hụt vận chuyển tính trên số con thực nhận, giống máy chủ: hụt quá ngưỡng thì trại phải ghi lý do và hệ thống báo Quản trị.
  const lossLimit = s.transportLossAlertPct ?? 5
  const losses = s.lines.map((l, i) => {
    const v = values[i]
    if (!l.dispatchedKg || !l.dispatchedCrabs || v.receivedCrabs <= 0 || !(v.receivedKg > 0)) return null
    const expected = l.dispatchedKg * v.receivedCrabs / l.dispatchedCrabs
    return { name: nameOf(l.specCode), pct: Math.round((expected - v.receivedKg) / expected * 1000) / 10 }
  }).filter((x): x is { name: string; pct: number } => x !== null && x.pct > lossLimit)
  const lossOver = losses.length > 0
  const shortage = { count: 0, countMissing: 0, kg: 0, kgMissing: 0 }
  for (const [i,l] of s.lines.entries()) {
    if (l.committedKg != null) {
      shortage.kg += l.committedKg
      shortage.kgMissing += Math.max(0, l.committedKg - values[i].acceptedKg)
    } else if (l.committedCrabs != null) {
      shortage.count += l.committedCrabs
      shortage.countMissing += Math.max(0, l.committedCrabs - values[i].acceptedCrabs)
    }
  }
  const canRefuse = (shortage.count > 0 || shortage.kg > 0) &&
    (shortage.count === 0 || shortage.countMissing * 4 >= shortage.count) &&
    (shortage.kg === 0 || shortage.kgMissing * 4 >= shortage.kg)
  const ready = problems.length === 0 && (!discrepancy || reason.trim().length > 0) && (!lossOver || buyer || reason.trim().length > 0)
  const body: ReceiptRequest = {
    lines: values,
    rejectedCrabCodes: partial ? (buyer ? rejectedText.split(/[,;\s]+/).filter(Boolean) : rejected) : null,
    ...(partial && missing.trim() ? { missingCrabCodes: missing.split(/[,;\s]+/).filter(Boolean) } : {}),
    discrepancyReason: partial || lossOver ? reason.trim() || null : null,
  }
  const sumAccepted = values.reduce((n, l) => n + l.acceptedCrabs, 0)
  const sumKg = values.reduce((n, l) => n + l.acceptedKg, 0)

  return (
    <OpPanel accent className="os-noprint" title={issue ? 'Báo vấn đề khi nhận' : buyer ? 'Ghi nhận hàng thực nhận' : s.acceptance ? 'Ghi lại cân lần hai' : 'Nhận hàng'} titleMark={mark}>
      <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (ready && (!issue || reason.trim())) { receipt.reset(); setConfirm(true) } }}>
        <Checkbox checked={withTare} onChange={value => { setWithTare(value); setLines(Object.fromEntries(Object.entries(lines).map(([id,l]) => [id, { ...l, receivedKg: value ? null : s.lines.find(x => x.lineId === Number(id))?.dispatchedKg ?? null, acceptedKg: null }]))) }}>Cân cả cua và rổ</Checkbox>
        {withTare && s.lines.filter(l => (l.dispatchedCrabs ?? 0) > 0).map(l => <Field key={l.lineId} label={'Khối lượng rổ rỗng · ' + nameOf(l.specCode)} required><DecimalInput unit="kg" value={tare[l.lineId] ?? null} onChange={v => setTare({ ...tare, [l.lineId]: v })}/></Field>)}
        {!partial && (
          <div className="op-form__row">
            {s.lines.filter((l) => (l.dispatchedCrabs ?? 0) > 0).map((l) => (
              <Field key={l.lineId} label={`${withTare ? 'Tổng cân cua và rổ' : 'Khối lượng cua thực nhận'} · ${nameOf(l.specCode)} · ${l.dispatchedCrabs} con`} required hint={withTare ? `Cân lần một ${fmtKg(l.dispatchedKg)}` : `Đã điền theo cân lần một ${fmtKg(l.dispatchedKg)}. Sửa nếu cân tại điểm nhận khác.`}>
                <DecimalInput value={lines[l.lineId].receivedKg} onChange={(n) => set(l.lineId, { receivedKg: n })} unit="kg" placeholder={withTare ? "Cả cua và rổ" : "Kg tịnh"} />
              </Field>
            ))}
          </div>
        )}
        {!issue && <Checkbox checked={partial} onChange={setPartial}>Thiếu cua hoặc khách từ chối một phần</Checkbox>}

        {partial && s.lines.map((l) => {
          const v = lines[l.lineId]
          return (
            <div key={l.lineId} className="op-subform">
              <div className="is-wide"><b>{nameOf(l.specCode)}</b><span className="os-sub">Đã xuất {l.dispatchedCrabs ?? 0} con · {fmtKg(l.dispatchedKg)}</span></div>
              <Field label="Số con nhận"><NumberInput value={v.receivedCrabs} onChange={(n) => set(l.lineId, { receivedCrabs: n })} unit="con" max={l.dispatchedCrabs ?? 0} /></Field>
              <Field label={withTare ? "Cả cua và rổ" : "Cân lần hai (tịnh)"}><DecimalInput value={v.receivedKg} onChange={(n) => set(l.lineId, { receivedKg: n })} unit="kg" /></Field>
              <Field label="Số con chấp nhận"><NumberInput value={v.acceptedCrabs} onChange={(n) => set(l.lineId, { acceptedCrabs: n })} unit="con" max={l.dispatchedCrabs ?? 0} /></Field>
              <Field label="Kg chấp nhận"><DecimalInput value={v.acceptedKg} onChange={(n) => set(l.lineId, { acceptedKg: n })} unit="kg" /></Field>
            </div>
          )
        })}
        {partial && buyer && <Field label="Mã cua từ chối" hint="Ghi mã trên tem, cách nhau bằng dấu phẩy. Nếu mất tem, mô tả trong lý do để trại đối soát."><Input value={rejectedText} onChange={e => setRejectedText(e.target.value)} /></Field>}
        {partial && values.some(v => v.receivedCrabs < (s.lines.find(l => l.lineId === v.lineId)?.dispatchedCrabs ?? 0)) && <Field label="Mã cua giao thiếu" hint="Đối chiếu danh sách mã trên phiếu cân."><Input value={missing} onChange={e => setMissing(e.target.value)} /></Field>}
        {partial && shipped.length > 0 && (
          <div className="op-field">
            <span className="op-label">Mã cua khách từ chối</span>
            <div className="os-pick">
              {shipped.map((a) => (
                <Checkbox key={a.crabCode} checked={rejected.includes(a.crabCode)} onChange={(on) => setRejected(on ? [...rejected, a.crabCode] : rejected.filter((c) => c !== a.crabCode))}>
                  <span className="op-mono">{a.crabCode}</span> <small>{a.crabSpecCode ?? a.lineSpecCode ?? ''}</small>
                </Checkbox>
              ))}
            </div>
          </div>
        )}
        {lossOver && (
          <OpNote tone="warn">
            {losses.map(x => <div key={x.name}>{x.name}: cân lần hai hụt {pctFmt(x.pct)}% so với cân lần một, vượt ngưỡng {pctFmt(lossLimit)}%.</div>)}
            <div>{buyer ? 'Trại sẽ đối chiếu lại số cân này.' : 'Ghi lý do hao hụt. Hệ thống sẽ báo Quản trị kiểm tra.'}</div>
          </OpNote>
        )}
        {(partial || lossOver) && (
          <Field label={partial ? 'Lý do chênh lệch' : 'Lý do hao hụt'} required={discrepancy || (lossOver && !buyer)}>
            <TextArea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={300} />
          </Field>
        )}
        {buyer && partial && canRefuse && <Checkbox checked={refuseAll} onChange={setRefuseAll}>Từ chối cả đợt do thiếu từ 25% lượng cam kết</Checkbox>}
        {(partial || withTare || values.some((v, i) => v.receivedKg > (s.lines[i].dispatchedKg ?? 0))) && problems.length > 0 && <OpNote tone="danger">{problems.map((p) => <div key={p}>{p}</div>)}</OpNote>}
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!ready || (issue && !reason.trim())}><ClipboardCheck size={17} /> {buyer ? 'Gửi biên bản cho trại' : 'Lập biên bản nghiệm thu'}</OpBtn>
        </div>
      </form>

      {confirm && (
        <OpConfirm
          title="Lập biên bản nghiệm thu"
          sub={`Khách chấp nhận ${sumAccepted} con · ${fmtKg(sumKg)}${partial && rejected.length > 0 ? ` · từ chối ${rejected.length} con` : ''}`}
          confirmLabel="Lập biên bản"
          pending={receipt.isPending}
          error={receipt.error}
          onConfirm={() => receipt.mutate(buyer ? { receipt: body, refuseTranche: partial && canRefuse && refuseAll } : body)}
          onClose={() => setConfirm(false)}
        />
      )}
    </OpPanel>
  )
}

type Outcome = ExcludedCrabOutcome['outcome']

/** Đối soát cua nhà hàng trả hoặc giao thiếu sau khi chốt chuyến. Con nào chưa đối soát thì còn treo ở trạng thái đang giao và Lô chưa quyết toán được. */
export function ExcludedCrabsForm({ s, specOf }: { s: ShipmentResponse; specOf: (crabCode: string) => string | undefined }) {
  const codes = s.unresolvedCrabCodes ?? []
  const [picked, setPicked] = useState<Record<string, Outcome | null>>({})
  const [notes, setNotes] = useState<Record<string, string>>({})
  const [confirm, setConfirm] = useState(false)
  const resolve = useSend<ShipmentResponse, ResolveExcludedCrabsRequest>('post', `/api/shipments/${enc(s.shipmentNo)}/excluded-crabs/resolve`, {
    success: 'Đã lưu đối soát.',
    quietError: true,
    onSuccess: () => { setConfirm(false); setPicked({}); setNotes({}) },
  })
  const chosen = codes.filter((c) => picked[c])
  const missingNote = chosen.filter((c) => picked[c] === 'Lost' && !notes[c]?.trim())
  const ready = chosen.length > 0 && missingNote.length === 0
  const returned = chosen.filter((c) => picked[c] === 'Returned').length
  const lost = chosen.length - returned
  const body: ResolveExcludedCrabsRequest = {
    crabs: chosen.map((c) => ({ crabCode: c, outcome: picked[c]!, note: notes[c]?.trim() || null })),
  }

  return (
    <OpPanel accent className="os-noprint" title={`Đối soát ${codes.length} con nhà hàng trả hoặc giao thiếu`}>
      <p>Các con này chưa về tồn và chưa ghi hao hụt nên Lô chưa quyết toán được. Ghi kết quả cho từng con khi đã kiểm tra thực tế.</p>
      <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (ready) { resolve.reset(); setConfirm(true) } }}>
        {codes.map((code) => (
          <div key={code} className="op-subform">
            <div className="is-wide"><b className="op-mono">{code}</b>{specOf(code) && <span className="os-sub">{specOf(code)}</span>}</div>
            <div className="is-wide">
              <RadioCards<Outcome>
                name={`excluded-${code}`}
                value={picked[code] ?? null}
                onChange={(v) => setPicked({ ...picked, [code]: v })}
                options={[
                  { value: 'Returned', label: 'Đã về trại, còn sống', hint: 'Quay lại tồn đã phân hạng để bán tiếp' },
                  { value: 'Lost', label: 'Chết hoặc mất khi vận chuyển', hint: 'Ghi chết, tính vào hao hụt' },
                ]}
              />
            </div>
            {picked[code] && (
              <Field className="is-wide" label={picked[code] === 'Lost' ? 'Chuyện gì đã xảy ra' : 'Ghi chú'} required={picked[code] === 'Lost'}>
                <Input value={notes[code] ?? ''} onChange={(e) => setNotes({ ...notes, [code]: e.target.value })} maxLength={250}
                  placeholder={picked[code] === 'Lost' ? 'Ví dụ: chết trong thùng, rơi khi bốc dỡ' : 'Không bắt buộc'} />
              </Field>
            )}
          </div>
        ))}
        {missingNote.length > 0 && <OpNote tone="warn">Ghi lý do cho {missingNote.length === 1 ? `con ${missingNote[0]}` : `${missingNote.length} con chết hoặc mất`}.</OpNote>}
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!ready}><ClipboardCheck size={17} /> Lưu đối soát{chosen.length > 0 && chosen.length < codes.length ? ` ${chosen.length} con` : ''}</OpBtn>
        </div>
      </form>

      {confirm && (
        <OpConfirm
          title="Lưu đối soát"
          sub={[returned > 0 && `${returned} con về tồn`, lost > 0 && `${lost} con ghi hao hụt`].filter(Boolean).join(', ')}
          confirmLabel="Lưu đối soát"
          pending={resolve.isPending}
          error={resolve.error}
          onConfirm={() => resolve.mutate(body)}
          onClose={() => setConfirm(false)}
        >
          <p>Sau khi lưu không đổi được kết quả. Cua về tồn vẫn có thể được Nhân viên kiểm phẩm đổi hạng hoặc loại.</p>
        </OpConfirm>
      )}
    </OpPanel>
  )
}
