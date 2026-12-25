/* Dữ liệu giả lập của lịch QC thăm trại giữa vụ: trang /admin/qc-schedule, tab Kiểm phẩm của Lô, việc của QC và lịch chủ hộ thấy.
   Các API này đã có giá trị rỗng mặc định trong support/app.ts; spec gọi mockQcSchedule(api) khi cần dữ liệu. */
import type {
  AdminVisitQcOption, AdminVisitResponse, AdminVisitSlotOption, FarmVisitResponse, InboxItem, InboxPage, QcInspectorResponse, QcScheduleAttention,
  QcScheduleItem, QcScheduleResponse, QcScheduleTotals, QcTaskResponse,
} from '../../src/shared/api/api.gen'
import { dateFromNow, daysFromNow, reply, type Api } from './app'
import { batchVisit, taskVisit } from './qc'

/** Thời điểm theo giờ Việt Nam của một ngày cách hôm nay `days` ngày. */
export const vnTime = (days: number, time: string) => `${dateFromNow(days)}T${time}:00+07:00`

export const inspectors: QcInspectorResponse[] = [
  { userId: 201, fullName: 'Lý Thu Ngân', email: 'ngan@test.local', partyCode: null, grantedAt: daysFromNow(-60), approvedCount: 12, acceptedClaimCount: 0 },
  { userId: 202, fullName: 'Hồ Văn Tính', email: 'tinh@test.local', partyCode: null, grantedAt: daysFromNow(-40), approvedCount: 5, acceptedClaimCount: 0 },
]

export const item = (over: Partial<QcScheduleItem> & Pick<QcScheduleItem, 'assignmentId' | 'state'>): QcScheduleItem => ({
  batchCode: 'CS-2611-P4', kind: 'SiteVisit', purpose: 'MidCycle', targetType: 'Batch', targetCode: null,
  scheduledDate: dateFromNow(0), slotCode: 'S10_12', slotLabel: '10:00–12:00', startsAt: vnTime(0, '10:00'), endsAt: vnTime(0, '12:00'),
  siteName: 'Trại HTX Rạch Gốc', siteAddress: 'Ấp Rạch Gốc, Ngọc Hiển, Cà Mau', qcUserId: 201, qcName: 'Lý Thu Ngân',
  status: 'Assigned', responseStatus: 'Accepted', responseDueAt: vnTime(-1, '09:00'), respondedAt: vnTime(-1, '08:00'), attemptNo: 1, source: 'AutoSchedule',
  assignedAt: vnTime(-1, '07:00'), completedAt: null, reason: null, roundKey: 'MC-14-1', reportNo: null,
  ...over,
})

export const visitItem = item({ assignmentId: 901, state: 'Accepted' })
export const poItem = item({
  assignmentId: 902, state: 'Pending', batchCode: 'CS-2611-T2', kind: 'IncomingInspection', purpose: 'Replacement', targetType: 'ProcurementOrder', targetCode: 'PO-2611-T2-01',
  slotCode: 'S14_16', slotLabel: '14:00–16:00', siteName: 'Trại cua Tư Bền', qcUserId: 202, qcName: 'Hồ Văn Tính', responseStatus: 'Pending', respondedAt: null,
  responseDueAt: vnTime(0, '11:30'), roundKey: null,
})
/** Buổi cân cũ chưa có khung giờ: đã điểm danh nhưng không qua bước nhận lịch. */
export const gradingItem = item({
  assignmentId: 903, state: 'InProgress', batchCode: 'CS-2611-P1', kind: 'GradingSession', purpose: null, scheduledDate: null, slotCode: null, slotLabel: null,
  startsAt: null, endsAt: null, siteName: 'Trạm Ngọc Hiển', responseStatus: 'Accepted', responseDueAt: null, attemptNo: null, source: null, roundKey: null,
})

export const totals = (over: Partial<QcScheduleTotals> = {}): QcScheduleTotals =>
  ({ total: 2, pending: 1, accepted: 1, inProgress: 0, overdue: 0, noSlot: 0, proposed: 0, completed: 0, anomaly: 0, ...over })

const attentionRow = (over: Partial<QcScheduleAttention> & Pick<QcScheduleAttention, 'kind' | 'level' | 'batchCode' | 'message'>): QcScheduleAttention => ({
  eligibleAt: null, openedAt: daysFromNow(-0.1), siteName: null, assignmentId: null, assignmentKind: 'SiteVisit', qcName: null, responseDueAt: null,
  roundKey: null, targetCode: null, allowedActions: [], ...over,
})
export const urgent = attentionRow({
  kind: 'NoConfirmedQc', level: 'Urgent', batchCode: 'CS-2611-P7', siteName: 'Trại Chà Là', eligibleAt: vnTime(0, '06:00'),
  message: 'Mốc thăm trại: 06:00 hôm nay. Không còn QC phù hợp trong các khung giờ còn lại.', roundKey: 'MC-17-1', allowedActions: ['Arrange', 'Retry'],
})
export const early = attentionRow({
  kind: 'NoConfirmedQc', level: 'Early', batchCode: 'CS-2611-P8', siteName: 'Trại Đất Mũi', eligibleAt: vnTime(1, '05:00'), assignmentId: 911, qcName: 'Hồ Văn Tính',
  responseDueAt: vnTime(0, '17:00'), message: 'Đang chờ Hồ Văn Tính trả lời; hệ thống vẫn tự tìm người thay.', roundKey: 'MC-18-1', allowedActions: ['Reschedule', 'Revoke'],
})
export const poNeedsQc = attentionRow({
  kind: 'IncomingNeedsQc', level: 'Normal', batchCode: 'CS-2611-T3', assignmentKind: 'IncomingInspection', targetCode: 'PO-2611-T3-02', message: 'Đơn PO-2611-T3-02 chưa có QC.',
})
export const noSlot = attentionRow({
  kind: 'NoSlot', level: 'Normal', batchCode: 'CS-2611-P1', assignmentKind: 'GradingSession', assignmentId: 903, qcName: 'Lý Thu Ngân', siteName: 'Trạm Ngọc Hiển',
  message: 'Đã giao QC nhưng chưa có khung giờ, nên hệ thống chưa thể tránh trùng lịch cho việc này.',
})

export const schedule = (over: Partial<QcScheduleResponse> = {}): QcScheduleResponse => ({
  from: dateFromNow(0), to: dateFromNow(0), autoAssignOn: true, totals: totals(), attention: [urgent, early, poNeedsQc, noSlot],
  items: [visitItem, poItem], page: 1, pageSize: 25, total: 2, ...over,
})

/** Thông báo lịch QC trong chuông của Admin. */
const bellItem = (over: Partial<InboxItem> & Pick<InboxItem, 'id' | 'title'>): InboxItem => ({
  category: 'Lịch QC', body: 'Hồ Văn Tính, 14:00–16:00.', link: '/admin/qc-schedule?batch=CS-2611-T2', tone: 'Brand', at: daysFromNow(-0.05), read: false, ...over,
})
export const bell = (read = false): InboxPage => ({
  items: [
    bellItem({ id: 71, title: 'Khẩn · Đã đến mốc giữa vụ, chưa có QC xác nhận · Lô CS-2611-P7', tone: 'Danger', link: '/admin/qc-schedule?batch=CS-2611-P7', read }),
    bellItem({ id: 70, title: 'Đã phân QC kiểm đầu vào · Lô CS-2611-T2', read }),
  ],
  hasMore: false,
})

/** Vòng thăm của một Lô đang chờ Admin bố trí. */
export const visitOf = (batchCode: string, over: Partial<AdminVisitResponse> = {}): AdminVisitResponse => ({
  batchCode, state: 'NeedsAdmin', reason: 'NoEligibleQc', reasonText: 'Không còn QC phù hợp trong các khung giờ còn lại.', version: 4, roundKey: 'MC-17-1', roundNo: 1,
  autoAssignOn: true, halfCycleAt: vnTime(0, '06:00'), eligibleAt: vnTime(0, '06:00'), searchUntil: vnTime(2, '06:00'), siteName: 'Trại Chà Là', siteAddress: 'Năm Căn, Cà Mau',
  requestReason: null, handledByName: null, handledAt: null, current: null, history: [], allowedActions: ['Arrange', 'Retry'],
  alerts: [{ kind: 'NoConfirmedQc', level: 'Urgent', message: urgent.message, openedAt: vnTime(-1, '06:00'), urgentAt: vnTime(0, '06:00'), closedAt: null, closeReason: null }],
  ...over,
})

export const slot = (slotCode: string, label: string, over: Partial<AdminVisitSlotOption> = {}): AdminVisitSlotOption =>
  ({ slotCode, label, available: true, reason: null, urgent: false, needsReason: false, responseDueAt: vnTime(0, '17:00'), qcs: [], ...over })
/** Người Admin mời đích danh được khi việc đã chuyển cho Admin: một người trùng lịch, một người ở tỉnh khác. */
export const namedQcs: AdminVisitQcOption[] = [
  { qcUserId: 202, name: 'Hồ Văn Tính', outsideRegion: true, available: true, reason: null },
  { qcUserId: 201, name: 'Lý Thu Ngân', outsideRegion: false, available: false, reason: 'Đã có lịch khung này' },
]
export const slots: AdminVisitSlotOption[] = [
  slot('S06_08', '06:00–08:00', { available: false, reason: 'Không còn QC trống lịch', responseDueAt: null }),
  slot('S08_10', '08:00–10:00'),
  slot('S14_16', '14:00–16:00', { needsReason: true }),
]

/** Việc thăm trại có lịch hẹn của QC đang đăng nhập; mặc định là lời mời chờ trả lời. */
export const visitTask = (over: Partial<QcTaskResponse> = {}): QcTaskResponse => ({
  ...taskVisit, scheduledDate: dateFromNow(1), scheduledSlotCode: 'S08_10', scheduledSlotLabel: '08:00–10:00', scheduleVersion: 3, schedulePurpose: 'MidCycle',
  responseStatus: 'Pending', responseDueAt: daysFromNow(0.1), attemptNo: 2, slotStartsAt: vnTime(1, '08:00'), slotEndsAt: vnTime(1, '10:00'),
  requiredBoxCodes: null, recheckBoxCodes: null, canRespond: true, canDecline: true, canWithdraw: false, canSubmit: false, lateReasonRequired: false,
  blockedReason: 'Nhận lịch trước khi lập biên bản.', ...over,
})
export const acceptedTask = (over: Partial<QcTaskResponse> = {}) => visitTask({
  responseStatus: 'Accepted', canRespond: false, canDecline: false, canWithdraw: false, blockedReason: 'Lập được biên bản từ 08:00 ngày mai.', requiredBoxCodes: ['R02-T1-01', 'R02-T1-03'], recheckBoxCodes: [], ...over,
})

export const farmVisit = (over: Partial<FarmVisitResponse> = {}): FarmVisitResponse => ({
  state: 'Scheduled', scheduledDate: dateFromNow(1), slotLabel: '08:00–10:00', startsAt: vnTime(1, '08:00'), endsAt: vnTime(1, '10:00'),
  siteName: 'Trại Chà Là', siteAddress: 'Năm Căn, Cà Mau', qcName: 'Lý Thu Ngân', ...over,
})

export function mockQcSchedule(api: Api): void {
  api.get('/api/admin/qc-schedule', schedule())
  api.get('/api/admin/qc-inspectors', inspectors)
  api.get(/^\/api\/admin\/batches\/[^/]+\/mid-cycle-visit$/, (call) => visitOf(call.path.split('/')[4]))
  api.get(/^\/api\/admin\/batches\/[^/]+\/mid-cycle-visit\/slots$/, slots)
}

export { batchVisit }
