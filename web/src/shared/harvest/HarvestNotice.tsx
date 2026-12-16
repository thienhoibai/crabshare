/* Báo khách đặt trước và nhà đầu tư khi lịch thu hoạch của Lô lệch đáng kể: thu hoạch sớm, được gia hạn, hoặc quá hạn.
   GET /api/batches/{code}/harvest-notice — lệch ít (trong ngưỡng) thì không hiện gì. */
import { OpNote, formatDate, useGet } from '../ui/console'

export type HarvestNotice = {
  batchCode: string
  kind: 'None' | 'EarlyHarvest' | 'Extended' | 'Overdue'
  originalDueDate: string | null
  dueDate: string | null
  days: number
  reason: string | null
}

function noticeText(n: HarvestNotice, audience: 'customer' | 'investor') {
  const after = audience === 'customer' ? ' Lịch giao các đợt có thể đổi theo; trại sẽ báo lịch mới trước khi giao.' : ''
  switch (n.kind) {
    case 'EarlyHarvest':
      return `Lô ${n.batchCode} thu hoạch sớm ${n.days} ngày so với dự kiến (${formatDate(n.originalDueDate)}), bắt đầu ngày ${formatDate(n.dueDate)}.${n.reason ? ` Lý do: ${n.reason}.` : ''}${after}`
    case 'Extended':
      return `Lô ${n.batchCode} được gia hạn nuôi thêm ${n.days} ngày: thu hoạch dự kiến dời từ ${formatDate(n.originalDueDate)} sang ${formatDate(n.dueDate)}.${n.reason ? ` Lý do: ${n.reason}.` : ''}${after}`
    case 'Overdue':
      return `Lô ${n.batchCode} đã quá hạn thu hoạch ${n.days} ngày (dự kiến ${formatDate(n.originalDueDate)}). Admin đã nhắc trại thu hoạch.${after}`
    default:
      return null
  }
}

export function HarvestNoticeNote({ batchCode, audience }: { batchCode: string; audience: 'customer' | 'investor' }) {
  const q = useGet<HarvestNotice>(`/api/batches/${encodeURIComponent(batchCode)}/harvest-notice`, undefined, { retry: false })
  const text = q.data ? noticeText(q.data, audience) : null
  if (!text) return null
  return <OpNote tone={q.data!.kind === 'Overdue' ? 'warn' : 'info'}>{text}</OpNote>
}
