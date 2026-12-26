import type { QcScheduleAttention, QcScheduleResponse } from '../api/api.gen'

/** Việc chưa có khung giờ chỉ để biết; các việc còn lại Admin phải làm. */
export const needsAction = (row: QcScheduleAttention) => row.kind !== 'NoSlot'

/** Số việc lịch QC Admin phải xử lý, khác với số thông báo chưa đọc. */
export const countQcAttention = (schedule: QcScheduleResponse | undefined) => (schedule?.attention ?? []).filter(needsAction).length
