/* Hai form của một chuyến giao: xuất hàng với cân lần một (BR-164) và nhận hàng với cân lần hai, lập biên bản nghiệm thu (BR-165).
   Form nhận hàng mặc định là "khách nhận đủ": chỉ cần số cân lần hai. Các ô số con, kg chấp nhận, mã cua bị từ chối và lý do
   chỉ hiện khi đánh dấu có chênh lệch. */
import { useState } from 'react'
import { ClipboardCheck, MapPin, PackageCheck } from '../../../shared/ui/icons'
import type { DispatchRequest, ExcludedCrabOutcome, ResolveExcludedCrabsRequest, ShipmentLineResponse, ShipmentResponse, TrancheLineStatus } from '../../../shared/api/api.gen'
import { DecimalInput, Field, Input, OpBtn, OpConfirm, OpMore, OpNote, OpPanel, OpPhoto, RadioCards, formatDateTime, formatVnd, useSend } from '../../../shared/ui/console'
import { shortCode } from '../../../shared/lib/shortCode'
import { dueText, enc, fmtKg } from './common'
import './sales.css'

type NameOf = (specCode: string) => string

/** Xuất hàng: số con của từng dòng bằng số con đã phân bổ, người nuôi cân và ghi kg. */
export function DispatchForm({ s, mark, ordered, allocated, nameOf, tooEarly = false }: { tooEarly?: boolean; s: ShipmentResponse; mark?: string; ordered?: TrancheLineStatus[]; allocated: Record<number, number> | null; nameOf: NameOf }) {
  // Điền sẵn kg xuất bằng tổng cân lúc phân hạng của các con đã phân bổ; người nuôi chỉ sửa khi cân lại thấy khác (lệch tối đa theo tham số).
  const [kg, setKg] = useState<Record<number, number | null>>(() => ({
    ...Object.fromEntries(s.lines.filter(l => l.dispatchWeight).map(l => [l.lineId, l.dispatchWeight!.gradedKg])),
    ...Object.fromEntries((s.reviews?.find(r => r.stage === 'Dispatch')?.dispatch?.lines ?? []).map(l => [l.lineId, l.dispatchedKg])),
  }))
  const [transport, setTransport] = useState(s.transportCondition ?? '')
  const [confirm, setConfirm] = useState(false)
  const dispatch = useSend<ShipmentResponse, DispatchRequest>('post', `/api/shipments/${enc(s.shipmentNo)}/dispatch`, {
    success: result => result.status === 'Dispatched' ? 'Đã xuất hàng.' : result.status === 'Cancelled' ? 'Đã huỷ đợt do thiếu từ 25%.' : 'Đã gửi phương án giao thiếu cho người mua.',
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
  const ready = !tooEarly && lines.length > 0 && lines.every((l) => (kg[l.lineId] ?? 0) > 0 && !outOfRange(l))
  const totalCrabs = lines.reduce((n, l) => n + count(l), 0)
  const totalKg = lines.reduce((n, l) => n + (kg[l.lineId] ?? 0), 0)
  const body: DispatchRequest = {
    lines: s.lines.map((l) => ({ lineId: l.lineId, dispatchedCrabs: count(l), dispatchedKg: count(l) > 0 ? kg[l.lineId] ?? 0 : 0 })),
    transportCondition: transport.trim() || null,
  }

  return (
    <OpPanel accent className="os-noprint" title="Cân xuất giao" titleMark={mark}>
      <p>Số kg đã điền sẵn theo lần cân phân hạng của các con đã phân bổ. Cân lại trước khi xuất, lệch thì sửa trong mức cho phép.</p>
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
          <Field name="transportCondition" label="Điều kiện vận chuyển">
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
            <OpNote tone="danger">Lượng cân chưa đủ cam kết. Khi chốt, đợt thiếu từ 25% bị huỷ và hoàn tiền. Thiếu ít hơn thì hệ thống gửi phương án cho người mua.</OpNote>}
        </OpConfirm>
      )}
    </OpPanel>
  )
}

/** Trại tự giao: xe tới nơi thì bấm, hệ thống báo khách ra nhận rồi mới mở form cân lần hai. */
export function ArrivePanel({ s }: { s: ShipmentResponse }) {
  const [photo, setPhoto] = useState<File | null>(null)
  const arrive = useSend<ShipmentResponse, { photo: File }>('post', `/api/shipments/${enc(s.shipmentNo)}/arrival-photo`, { form: true, success: 'Đã báo khách ra nhận hàng.' })
  return (
    <OpPanel accent className="os-noprint" title="Đang trên đường giao">
      <p className="rd-muted">Tới điểm hẹn, bạn chụp một ảnh rồi bấm nút bên dưới. Ảnh chứng minh bạn đã tới, nên khách không thể huỷ với lý do trại trễ. Hệ thống báo khách ra nhận hàng. Hai bên cùng đếm và cân lại, khách nhập số kg trên máy của họ, bạn chỉ cần bấm đồng ý.</p>
      <OpPhoto value={photo} onChange={setPhoto} label="Chụp ảnh tại điểm hẹn" />
      <div className="op-formfoot">
        <OpBtn disabled={!photo || arrive.isPending} onClick={() => arrive.mutate({ photo: photo! })}><MapPin size={17} /> Đã tới điểm hẹn</OpBtn>
      </div>
    </OpPanel>
  )
}

/** Đã chốt số cân, trại còn giữ cua chờ khách trả tiền. Quá hạn thì người nuôi chọn chờ thêm hoặc mang cua về. */
export function HandoverPanel({ s }: { s: ShipmentResponse }) {
  const [confirm, setConfirm] = useState(false)
  const url = `/api/shipments/${enc(s.shipmentNo)}/handover`
  const wait = useSend<ShipmentResponse, void>('post', `${url}/wait`, { success: 'Đã báo khách bạn chờ thêm.' })
  const takeBack = useSend<ShipmentResponse, void>('post', `${url}/take-back`, { success: 'Đã đóng chuyến. Về trại thì xác nhận từng con để bán lại.', quietError: true, onSuccess: () => setConfirm(false) })
  const a = s.acceptance
  const due = dueText(a?.balanceDueAt)
  return (
    <OpPanel accent className="os-noprint" title={due?.late ? 'Khách chưa trả tiền' : 'Chờ khách trả tiền, chưa giao cua'}>
      <p>Khách còn phải trả <strong>{formatVnd(a?.balanceDue ?? 0)}</strong>. Hạn trả {formatDateTime(a?.balanceDueAt)}{due ? ` (${due.text})` : ''}.</p>
      <p className="rd-muted">Khách quét mã trên máy của họ. Trang này báo đủ tiền thì bạn mới giao cua. Giao trước mà khách không trả thì bạn tự chịu.</p>
      {due?.late && (
        <div className="op-formfoot">
          <OpBtn variant="danger" disabled={wait.isPending} onClick={() => { takeBack.reset(); setConfirm(true) }}>Mang cua về</OpBtn>
          <OpBtn disabled={wait.isPending} onClick={() => wait.mutate()}>Chờ khách thêm</OpBtn>
        </div>
      )}
      {confirm && (
        <OpConfirm title="Mang cua về, không giao nữa" confirmLabel="Mang cua về" variant="danger" pending={takeBack.isPending} error={takeBack.error}
          onConfirm={() => takeBack.mutate()} onClose={() => setConfirm(false)}>
          <OpNote tone="danger">Khách mất cọc, các đợt chưa giao của đơn bị huỷ. Cua về tới trại, bạn xác nhận từng con thì mới bán lại được. Không rút lại được.</OpNote>
        </OpConfirm>
      )}
    </OpPanel>
  )
}

type Outcome = ExcludedCrabOutcome['outcome']

/** Đối soát cua người mua trả, giao thiếu hoặc cả chuyến không nhận, sau khi chốt chuyến. Quản trị viên chốt thay thì không cần ảnh. Con nào chưa đối soát thì còn treo ở trạng thái đang giao và Lô chưa quyết toán được. */
export function ExcludedCrabsForm({ s, specOf, admin = false }: { s: ShipmentResponse; specOf: (crabCode: string) => string | undefined; admin?: boolean }) {
  const codes = s.unresolvedCrabCodes ?? []
  const whole = s.status === 'Refused'
  const [photo, setPhoto] = useState<File | null>(null)
  const upload = useSend<ShipmentResponse, { photo: File }>('post', `/api/shipments/${enc(s.shipmentNo)}/return-photo`, { form: true, quietError: true })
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
  const needsPhoto = !admin && !s.hasReturnPhoto && !photo && chosen.some((c) => picked[c] === 'Lost')
  const ready = chosen.length > 0 && missingNote.length === 0 && !needsPhoto
  const returned = chosen.filter((c) => picked[c] === 'Returned').length
  const lost = chosen.length - returned
  const body: ResolveExcludedCrabsRequest = {
    crabs: chosen.map((c) => ({ crabCode: c, outcome: picked[c]!, note: notes[c]?.trim() || null })),
  }

  return (
    <OpPanel accent className="os-noprint" title={whole ? `Xác nhận ${codes.length} con đã về trại` : `Đối soát ${codes.length} con người mua trả hoặc giao thiếu`}>
      <p>{whole ? 'Khách không nhận chuyến này. Khi cua về tới trại, bạn kiểm tra và chọn kết quả cho từng con. Con chưa xác nhận thì chưa được bán lại.' : 'Các con này chưa về tồn và chưa ghi hao hụt nên Lô chưa quyết toán được. Hãy ghi kết quả từng con sau khi kiểm tra.'}
        {s.returnConfirmBy && !admin && <> Xác nhận trước {formatDateTime(s.returnConfirmBy)}. Quá hạn, Quản trị viên sẽ vào kiểm tra.</>}</p>
      {codes.length > 1 && <div className="op-inline"><OpBtn sm variant="ghost" onClick={() => setPicked(Object.fromEntries(codes.map((c) => [c, 'Returned' as Outcome])))}>Tất cả đã về, còn sống</OpBtn></div>}
      <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (ready) { resolve.reset(); setConfirm(true) } }}>
        {codes.map((code) => (
          <div key={code} className="op-subform">
            <div className="is-wide"><b>Con {shortCode(code)}</b>{specOf(code) && <span className="os-sub">{specOf(code)}</span>}</div>
            <div className="is-wide">
              <RadioCards<Outcome>
                name={`excluded-${code}`}
                value={picked[code] ?? null}
                onChange={(v) => setPicked({ ...picked, [code]: v })}
                options={[
                  { value: 'Returned', label: 'Đã về trại, còn sống', hint: 'Quay lại tồn đã phân hạng để bán tiếp' },
                  { value: 'Lost', label: 'Chết hoặc mất khi vận chuyển', hint: admin ? 'Ghi lý do' : 'Phải có ảnh và lý do' },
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
        {!admin && !s.hasReturnPhoto && lost > 0 && <OpPhoto value={photo} onChange={setPhoto} label="Chụp ảnh cua chết hoặc thùng hàng" />}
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
          pending={resolve.isPending || upload.isPending}
          error={upload.error ?? resolve.error}
          onConfirm={() => photo && lost > 0 ? upload.mutate({ photo }, { onSuccess: () => resolve.mutate(body) }) : resolve.mutate(body)}
          onClose={() => setConfirm(false)}
        >
          <p>Lưu xong không sửa được kết quả. Nhân viên kiểm phẩm vẫn đổi hạng hoặc loại được cua về tồn.</p>
        </OpConfirm>
      )}
    </OpPanel>
  )
}
