import { useState } from 'react'
import type { ShipmentResponse, ShipmentReviewDto } from '../../shared/api/api.gen'
import { Field, OpBtn, OpNote, OpTable, TextArea, formatDateTime, formatVnd, useSend } from '../../shared/ui/console'
import { errorMessage } from '../../shared/api/http'
import { useSpecName } from '../../shared/api/useSizeName'

export function ShipmentReviewPanel({ s, review, buyer }: { s: ShipmentResponse; review: ShipmentReviewDto; buyer: boolean }) {
  const { specName } = useSpecName()
  const [note, setNote] = useState('')
  const [disagree, setDisagree] = useState(false)
  const before = review.stage === 'Dispatch'
  const canReply = review.status === 'Pending' && buyer === before
  const action = useSend<ShipmentResponse, { agree: boolean; cancel?: boolean; note: string; submittedAt: string }>('post',
    '/api/shipments/' + encodeURIComponent(s.shipmentNo) + (before ? '/shortage/reply' : '/buyer-receipt/reply'),
    { quietError: true, success: 'Đã lưu quyết định.' })
  const send = (agree: boolean, cancel = false) => action.mutate({ agree, ...(cancel ? { cancel } : {}), note: note.trim(), submittedAt: review.submittedAt })
  const refuse = !!review.receipt?.refuseTranche
  // Tiền hàng theo số khách nhập, để trại thấy ngay số tiền trước khi đồng ý.
  const goods = before || refuse ? 0 : (review.receipt?.receipt.lines ?? []).reduce((n, l) => n + Math.round((l.acceptedKg ?? 0) * (s.lines.find(x => x.lineId === l.lineId)?.pricePerKg ?? 0)), 0)
  const rows = before ? review.dispatch?.lines.map(l => ({ id: l.lineId!, qty: l.dispatchedCrabs, kg: l.dispatchedKg })) :
    refuse ? undefined : review.receipt?.receipt.lines.map(l => ({ id: l.lineId!, qty: l.acceptedCrabs, kg: l.acceptedKg }))
  return <div className="op-stack" style={{ paddingTop: 14, borderTop: '1px solid var(--line)' }}>
    <h3 className="rd-h3" style={{ margin: 0 }}>{before ? 'Phương án giao thiếu' : refuse ? 'Khách trả cả chuyến' : 'Số cân khách nhập'}</h3>
    <p className="rd-muted">{formatDateTime(review.submittedAt)} · {review.status === 'Pending' ? (before ? (buyer ? 'Chờ bạn trả lời' : 'Chờ người mua trả lời') : 'Chờ trại đồng ý') :
      review.status === 'Agreed' ? (review.autoReplied ? 'Tự chốt vì trại quá hạn trả lời' : 'Đã đồng ý') : review.status === 'Cancelled' ? 'Đợt đã huỷ' : review.status === 'Escalated' ? 'Chờ quản trị viên quyết định' : review.status === 'ReturnDenied' ? 'Quản trị viên không chấp nhận trả hàng' : !before && review.status === 'Disputed' ? 'Trại yêu cầu cân lại' : 'Cần đối soát'}</p>
    {rows && <OpTable rows={rows} rowKey={l => l.id} columns={[
      { key: 's', header: 'Quy cách', cell: l => specName(s.lines.find(x => x.lineId === l.id)?.specCode) || '—' },
      ...(before ? [] : [{ key: 'o', header: 'Trại xuất', num: true, cell: (l: { id: number }) => { const x = s.lines.find(v => v.lineId === l.id); return `${x?.dispatchedCrabs ?? 0} con · ${(x?.dispatchedKg ?? 0).toLocaleString('vi-VN')} kg` } }]),
      { key: 'n', header: before ? 'Giao được' : 'Khách nhận', num: true, cell: l => `${l.qty} con · ${l.kg?.toLocaleString('vi-VN') ?? '—'} kg` },
    ]}/>}
    {!refuse && review.shortagePct != null && review.shortagePct > 0 && <p>Thiếu <strong>{review.shortagePct.toLocaleString('vi-VN', { maximumFractionDigits: 3 })}%</strong> lượng cam kết.</p>}
    {goods > 0 && <p>Tiền hàng theo số cân này: <strong>{formatVnd(goods)}</strong></p>}
    {refuse && review.status === 'Pending' && <OpNote tone="warn">{buyer ? 'Bạn muốn trả cả chuyến. Trại đồng ý thì bạn được hoàn tiền cọc của đợt này.' : 'Khách không nhận chuyến này. Bạn đồng ý thì tiền cọc của đợt được hoàn cho khách và bạn mang cua về.'}</OpNote>}
    {review.receipt?.receipt.discrepancyReason && <p>Lý do của khách: {review.receipt.receipt.discrepancyReason}</p>}
    {review.replyNote && <p>Trả lời của {review.repliedByAdmin ? 'quản trị viên' : before ? 'khách' : 'trại'}: {review.replyNote}</p>}
    {review.supportAmount > 0 && <p>Hỗ trợ do trại giao thiếu: <strong>{formatVnd(review.supportAmount)}</strong></p>}
    {review.refundDeposit > 0 && <p>Cọc đã lập lệnh hoàn: <strong>{formatVnd(review.refundDeposit)}</strong></p>}
    {review.replyDueAt && <OpNote tone={buyer ? 'info' : 'warn'}>{buyer
      ? `Trại trả lời trước ${formatDateTime(review.replyDueAt)}. Quá hạn thì ${refuse ? 'quản trị viên quyết định.' : 'tính là trại đồng ý và bạn trả phần còn lại theo số cân này.'}`
      : `Trả lời trước ${formatDateTime(review.replyDueAt)}. Quá hạn thì ${refuse ? 'quản trị viên quyết định thay bạn.' : 'tính là bạn đồng ý với số cân này.'}`}</OpNote>}
    {review.status === 'Escalated' && <OpNote tone="info">{buyer ? 'Trại không trả lời đúng hạn. ' : 'Bạn đã quá hạn trả lời. '}Quản trị viên sẽ xem xét và quyết định có hoàn cọc hay không.</OpNote>}
    {review.status === 'ReturnDenied' && <OpNote tone="warn">{buyer ? 'Nhập số cân để nhận hàng. Nếu không nhận thì bạn mất cọc.' : 'Chờ khách nhập số cân để nhận hàng.'}</OpNote>}
    {canReply && <>
      {action.error && <OpNote tone="danger">{errorMessage(action.error)}</OpNote>}
      {before ? (
        <div className="op-formfoot">
          <OpBtn variant="ghost" disabled={action.isPending} onClick={() => send(false)}>Huỷ đợt này, nhận lại cọc</OpBtn>
          <OpBtn disabled={action.isPending} onClick={() => send(true)}>Đồng ý nhận phần còn lại</OpBtn>
        </div>
      ) : disagree ? <>
        <Field label="Vì sao bạn không đồng ý" required><TextArea maxLength={300} value={note} onChange={e => setNote(e.target.value)} placeholder="Ví dụ: cân lại ra 3,18 kg, khách nhập 2,18 kg" /></Field>
        <p className="rd-muted">Yêu cầu cân lại thì khách nhập lại số khác.{refuse ? '' : ' Huỷ chuyến thì khách được hoàn cọc của đợt và bạn mang cua về.'}</p>
        <div className="op-formfoot">
          <OpBtn variant="ghost" disabled={action.isPending} onClick={() => setDisagree(false)}>Quay lại</OpBtn>
          {!refuse && <OpBtn variant="danger" disabled={action.isPending || !note.trim()} onClick={() => send(false, true)}>Huỷ chuyến, hoàn cọc</OpBtn>}
          <OpBtn disabled={action.isPending || !note.trim()} onClick={() => send(false)}>{refuse ? 'Yêu cầu kiểm lại' : 'Yêu cầu cân lại'}</OpBtn>
        </div>
      </> : (
        <div className="op-formfoot">
          <OpBtn variant="ghost" disabled={action.isPending} onClick={() => setDisagree(true)}>Không đồng ý</OpBtn>
          <OpBtn disabled={action.isPending} onClick={() => send(true)}>{refuse ? 'Đồng ý, nhận cua về' : 'Đồng ý'}</OpBtn>
        </div>
      )}
    </>}
  </div>
}
