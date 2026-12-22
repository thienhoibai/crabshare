import { useState } from 'react'
import type { ShipmentResponse, ShipmentReviewDto } from '../../shared/api/api.gen'
import { Field, OpBtn, OpNote, OpTable, TextArea, formatDateTime, formatVnd, useSend } from '../../shared/ui/console'
import { errorMessage } from '../../shared/api/http'
import { useSpecName } from '../../shared/api/useSizeName'

export function ShipmentReviewPanel({ s, review, buyer }: { s: ShipmentResponse; review: ShipmentReviewDto; buyer: boolean }) {
  const { specName } = useSpecName()
  const [note, setNote] = useState('')
  const before = review.stage === 'Dispatch'
  const canReply = review.status === 'Pending' && buyer === before
  const action = useSend<ShipmentResponse, { agree: boolean; note: string; submittedAt: string }>('post',
    '/api/shipments/' + encodeURIComponent(s.shipmentNo) + (before ? '/shortage/reply' : '/buyer-receipt/reply'),
    { quietError: true, success: 'Đã lưu quyết định.' })
  const send = (agree: boolean) => action.mutate({ agree, note: note.trim(), submittedAt: review.submittedAt })
  const rows = before ? review.dispatch?.lines.map(l => ({ id: l.lineId!, qty: l.dispatchedCrabs, kg: l.dispatchedKg })) :
    review.receipt?.receipt.lines.map(l => ({ id: l.lineId!, qty: l.acceptedCrabs, kg: l.acceptedKg }))
  return <div className="op-stack" style={{ paddingTop: 14, borderTop: '1px solid var(--line)' }}>
    <h3 className="rd-h3" style={{ margin: 0 }}>{before ? 'Phương án giao thiếu' : 'Biên bản của nhà hàng'}</h3>
    <p className="rd-muted">{formatDateTime(review.submittedAt)} · {review.status === 'Pending' ? (before ? 'Chờ nhà hàng phản hồi' : 'Chờ trại phản hồi') :
      review.status === 'Agreed' ? 'Đã đồng ý' : review.status === 'Cancelled' ? 'Đợt đã huỷ' : !before && review.status === 'Disputed' ? 'Trại yêu cầu cân lại' : 'Cần đối soát'}</p>
    {rows && <OpTable rows={rows} rowKey={l => l.id} columns={[
      { key: 's', header: 'Quy cách', cell: l => specName(s.lines.find(x => x.lineId === l.id)?.specCode) || '—' },
      { key: 'n', header: 'Số con đạt', num: true, cell: l => l.qty },
      { key: 'k', header: 'Kg tịnh đạt', num: true, cell: l => l.kg?.toLocaleString('vi-VN') ?? '—' },
    ]}/>}
    {review.shortagePct != null && review.shortagePct > 0 && <p>Thiếu <strong>{review.shortagePct.toLocaleString('vi-VN', { maximumFractionDigits: 3 })}%</strong> lượng cam kết.</p>}
    {review.receipt?.refuseTranche && <OpNote>Nhà hàng yêu cầu từ chối cả đợt và hoàn cọc của đợt này.</OpNote>}
    {review.receipt?.receipt.discrepancyReason && <p>Nhà hàng ghi nhận: {review.receipt.receipt.discrepancyReason}</p>}
    {review.replyNote && <p>Phản hồi: {review.replyNote}</p>}
    {review.supportAmount > 0 && <p>Hỗ trợ do trại giao thiếu: <strong>{formatVnd(review.supportAmount)}</strong></p>}
    {review.refundDeposit > 0 && <p>Cọc đã lập lệnh hoàn: <strong>{formatVnd(review.refundDeposit)}</strong></p>}
    {canReply && <>
      {!before && <Field label="Ý kiến nếu số liệu chưa khớp"><TextArea maxLength={300} value={note} onChange={e => setNote(e.target.value)} /></Field>}
      {action.error && <OpNote tone="danger">{errorMessage(action.error)}</OpNote>}
      <div className="op-formfoot">
        <OpBtn variant="ghost" disabled={action.isPending || (!before && !note.trim())} onClick={() => send(false)}>{before ? 'Huỷ đợt và hoàn cọc' : 'Yêu cầu kiểm tra lại'}</OpBtn>
        <OpBtn disabled={action.isPending} onClick={() => send(true)}>{before ? 'Đồng ý nhận phần còn lại' : 'Đồng ý với biên bản'}</OpBtn>
      </div>
    </>}
  </div>
}
