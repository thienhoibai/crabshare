/* /investor/settlements/:id — Sao kê quyết toán của một Lô (GET /api/settlements/{id}): bốn số của tôi ở đầu, rồi bảng của Lô, rồi góp ý của tôi.
   Góp ý trong hạn qua POST /api/settlements/{id}/feedback { content } (10 đến 1.000 ký tự, kèm căn cứ); gửi xong bảng chuyển sang chờ trả lời. */
import { useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, MessageSquarePlus } from '../../shared/ui/icons'
import type { SettlementFeedbackRequest, SettlementResponse } from '../../shared/api/api.gen'
import { SettlementFeedbackList } from '../../shared/settlement/SettlementFeedbackList'
import { SettlementStatement } from '../../shared/settlement/SettlementStatement'
import {
  Field, OpBack, OpBadge, OpBtn, OpConfirm, OpFacts, OpHeading, OpNote, OpPanel, QueryView, StatusBadge, TextArea, formatDateTime, formatVnd, label,
  useGet, useSend,
} from '../../shared/ui/console'
import { LotName } from '../../shared/lots/lots'

export default function SettlementDetailPage() {
  const { id = '' } = useParams()
  const settlement = useGet<SettlementResponse>(/^\d+$/.test(id) ? `/api/settlements/${id}` : null, undefined, { retry: false })
  const [writing, setWriting] = useState(false)
  const [content, setContent] = useState('')
  const send = useSend<SettlementResponse, SettlementFeedbackRequest>('post', `/api/settlements/${id}/feedback`, {
    success: 'Đã gửi góp ý.',
    quietError: true,
    onSuccess: () => { setWriting(false); setContent('') },
  })

  if (!/^\d+$/.test(id)) return <OpNote tone="danger">Đường dẫn bảng quyết toán không hợp lệ.</OpNote>

  return (
    <QueryView query={settlement}>
      {(s) => {
        const mine = s.lines.find((l) => l.isMine)
        const paid = mine?.payoutStatus === 'Succeeded'
        const approved = s.status === 'Approved' || s.status === 'PaidOut' || s.status === 'Closed'
        const inWindow = (s.status === 'Proposed' || s.status === 'Disputed') && !!s.feedbackDeadline && Date.parse(s.feedbackDeadline) > Date.now()
        return (
          <>
            <OpHeading
              crumb={<OpBack href="/investor/settlements"><ArrowLeft size={16} /> Quyết toán</OpBack>}
              title={s.batchTitle}
              description={`Lần tính ${s.revisionNo}`}
              action={
                <>
                  {inWindow && <OpBadge tone="gold">Góp ý tới {formatDateTime(s.feedbackDeadline)}</OpBadge>}
                  <StatusBadge kind="settlement" value={s.status} />
                </>
              }
            />

            {mine && (
              <OpFacts items={[
                { label: 'Vốn hoàn', value: formatVnd(mine.capitalReturn) },
                { label: 'Phần chia', value: formatVnd(mine.profitShare), tone: mine.profitShare < 0 ? 'danger' : undefined },
                ...(mine.debtOffset ? [{ label: 'Trừ tiền cua bạn còn nợ', value: formatVnd(-mine.debtOffset), tone: 'danger' as const }] : []),
                ...(mine.inKindKg ? [{ label: 'Cua bạn được chia', value: `${mine.inKindKg.toLocaleString('vi-VN')} kg` }] : []),
                ...(mine.distributionOffset ? [{
                  label: mine.distributionOffset > 0 ? 'Bù vì nhận ít cua hơn phần vốn' : 'Trừ vì nhận nhiều cua hơn phần vốn',
                  value: formatVnd(mine.distributionOffset), tone: mine.distributionOffset < 0 ? 'danger' as const : undefined,
                }] : []),
                { label: paid ? 'Tôi thực nhận' : approved ? 'Số được nhận đã duyệt' : 'Phần của tôi theo bảng', value: formatVnd(mine.netPayout), tone: paid ? 'ok' : undefined },
                { label: 'Chi trả', value: mine.payoutStatus ? label('instruction', mine.payoutStatus) : 'Chưa chi' },
              ]} />
            )}

            <OpPanel title="Bảng quyết toán của Lô">
              <SettlementStatement s={s} />
            </OpPanel>

            {(inWindow || s.feedback.length > 0) && (
              <OpPanel
                title="Góp ý của tôi"
                action={inWindow ? <OpBtn sm onClick={() => { send.reset(); setWriting(true) }}><MessageSquarePlus size={15} /> Gửi góp ý</OpBtn> : undefined}
              >
                <SettlementFeedbackList s={s} />
              </OpPanel>
            )}

            {writing && (
              <OpConfirm
                title="Gửi góp ý"
                sub={<><LotName code={s.batchCode} />, lần tính {s.revisionNo}</>}
                confirmLabel="Gửi góp ý"
                pending={send.isPending}
                error={send.error}
                disabled={content.trim().length < 10}
                onConfirm={() => send.mutate({ content: content.trim() })}
                onClose={() => setWriting(false)}
                wide
              >
                <Field name="content" label="Nội dung" required hint="Từ 10 ký tự, nêu rõ căn cứ.">
                  <TextArea rows={5} maxLength={1000} value={content} onChange={(e) => setContent(e.target.value)} />
                </Field>
                <p className="rd-muted">Bảng chưa được duyệt và chưa chi trả cho tới khi góp ý được trả lời.</p>
              </OpConfirm>
            )}
          </>
        )
      }}
    </QueryView>
  )
}
