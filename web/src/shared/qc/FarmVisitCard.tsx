/* Lịch QC thăm trại giữa vụ mà chủ hộ thấy (GET /api/batches/{code}/mid-cycle-visit). Máy chủ chỉ trả lịch đã có QC nhận,
   nên thẻ này không có nút duyệt. Chưa có lịch, hoặc không đọc được, thì không hiện gì. */
import type { FarmVisitResponse } from '../api/api.gen'
import { OpKv, OpNote, OpPanel, formatDate, useGet } from '../ui/console'

const ACTIVE = ['InProduction', 'Harvesting']

export default function FarmVisitCard({ batch }: { batch: { batchCode: string; batchMode: string; status: string } }) {
  const active = batch.batchMode === 'P' && ACTIVE.includes(batch.status)
  const visit = useGet<FarmVisitResponse>(active ? `/api/batches/${encodeURIComponent(batch.batchCode)}/mid-cycle-visit` : null, undefined, { retry: false, refetchInterval: 60_000 })
  const v = visit.data
  if (!active || !v || (v.state !== 'Scheduled' && v.state !== 'Cancelled')) return null
  const slot = `${formatDate(v.scheduledDate)} · ${v.slotLabel ?? ''}`
  if (v.state === 'Cancelled')
    return (
      <OpPanel region="QC thăm trại giữa vụ" title="QC thăm trại giữa vụ">
        <OpNote tone="warn">Lịch {slot} đã huỷ. Bạn sẽ được báo khi có lịch mới.</OpNote>
      </OpPanel>
    )
  return (
    <OpPanel region="QC thăm trại giữa vụ" title="QC thăm trại giữa vụ" accent>
      <OpKv items={[
        { label: 'Ngày và khung giờ', value: <b>{slot}</b> },
        { label: 'Địa điểm', value: [v.siteName, v.siteAddress].filter(Boolean).join(' · ') },
        { label: 'Nhân viên QC', value: v.qcName },
      ]} />
      <OpNote tone="info">Trong khung giờ này cần có người ở trại để mở hộp cho QC xem. Chuẩn bị sẵn nhật ký chăm sóc, dọn lối đi giữa các dàn, và giữ cua đúng hộp như trong sổ.</OpNote>
    </OpPanel>
  )
}
