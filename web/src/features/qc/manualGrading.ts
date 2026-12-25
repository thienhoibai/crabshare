/* Logic thuần của luồng cân tay và duyệt từng con (tab Cân cua → Cân tay): khoá lượt đang thao tác, thứ tự gợi ý con tiếp theo,
   đối chiếu phản hồi với đúng con, đúng lượt, đúng phiên bản. Không gọi API và không phụ thuộc React để kiểm thử độc lập. */
import type {
  BatchGradingSummary, CrabUnitResponse, GradeDecisionResponse, MeasurementValuesRequest, SessionMeasurementsResponse, SessionResponse,
} from '../../shared/api/api.gen'

/* ---------- cua còn chờ cân ---------- */

export type WaitingStock = 'Holding' | 'Received'

/** Cua còn chờ cân nằm ở đâu: Holding (lô lưu nuôi) hoặc Received (không lưu nuôi); null là lô không còn mở lượt cân mới.
    Lô lưu nuôi thanh lý sớm không xếp hộp được nữa nên cân thẳng cả cua chưa xếp (Received).
    Lô thanh lý sớm giữ nguyên loại của nó nên không suy được loại lô từ trạng thái. */
export function stockToWeigh(batchStatus: string, hasHolding: boolean): WaitingStock[] | null {
  if (hasHolding) {
    if (batchStatus === 'Liquidating') return ['Holding', 'Received']
    return batchStatus === 'Harvesting' ? ['Holding'] : null
  }
  return batchStatus === 'Liquidating' || batchStatus === 'Sourcing' || batchStatus === 'Selling' ? ['Received'] : null
}

/** Loại cua dùng để đọc danh sách. Lô không còn mở lượt mới (lượt dở, lô thử trạm) thì đọc theo loại của lô. */
export const waitingStock = (batchStatus: string, hasHolding: boolean): WaitingStock[] =>
  stockToWeigh(batchStatus, hasHolding) ?? [hasHolding ? 'Holding' : 'Received']

/** API chỉ lọc được một trạng thái; cần cả hai loại thì đọc mọi cua của lô rồi lọc ở giao diện. */
export const stockQuery = (stock: WaitingStock[]) => (stock.length === 1 ? { status: stock[0] } : undefined)

/* ---------- khoá lượt đang thao tác ---------- */

/** Con đang cân tay. Mọi thao tác ghi đối chiếu với khoá này, không dựa vào vị trí trong danh sách hay bản mới nhất. */
export interface ManualLock {
  batchCode: string
  crabCode: string
  sessionNo: string
  /** Vị trí hộp lúc mở lượt, chỉ để hiển thị. */
  slotCode: string | null
}

const lockKey = (userId: number | null, batchCode: string) => `crabshare-manual-grading:${userId ?? 0}:${batchCode}`

/** Chỉ nhớ mã tham chiếu để quay lại đúng lượt sau khi tải lại trang; trạng thái thật luôn đọc lại từ máy chủ. */
export function readLock(userId: number | null, batchCode: string): ManualLock | null {
  try {
    const saved = JSON.parse(sessionStorage.getItem(lockKey(userId, batchCode)) ?? 'null') as Partial<ManualLock> | null
    if (!saved || saved.batchCode !== batchCode || !saved.crabCode || !saved.sessionNo) return null
    return { batchCode, crabCode: saved.crabCode, sessionNo: saved.sessionNo, slotCode: saved.slotCode ?? null }
  } catch {
    return null
  }
}

export function writeLock(userId: number | null, batchCode: string, lock: ManualLock | null) {
  try {
    if (lock) sessionStorage.setItem(lockKey(userId, batchCode), JSON.stringify(lock))
    else sessionStorage.removeItem(lockKey(userId, batchCode))
  } catch {
    // Trình duyệt chặn bộ nhớ tạm: vẫn cân được, chỉ không tự quay lại lượt sau khi tải lại trang.
  }
}

/* ---------- tiến độ ---------- */

/** Ba con số của dòng tiến độ, tính từ cùng một BatchGradingSummary. Con Chưa đạt (substandard) đã nằm trong approved nên không cộng lại. */
export const progressOf = (s: BatchGradingSummary) => ({
  decided: s.approved + s.rejected,
  waiting: s.draft + s.hold,
  notMeasured: s.notMeasured,
  verifying: s.verifying ?? 0,
  lost: s.lost ?? 0,
  total: s.notMeasured + s.draft + s.hold + s.approved + s.rejected + (s.verifying ?? 0) + (s.lost ?? 0),
})

/* ---------- con tiếp theo ---------- */

const natural = new Intl.Collator('vi', { numeric: true, sensitivity: 'base' })

/** Thứ tự tự nhiên của mã dàn, mã hộp (2 trước 10); con thiếu vị trí hộp xếp sau, theo mã cua. */
export function byBox(a: Pick<CrabUnitResponse, 'crabCode' | 'currentSlotCode'>, b: Pick<CrabUnitResponse, 'crabCode' | 'currentSlotCode'>) {
  if (!a.currentSlotCode !== !b.currentSlotCode) return a.currentSlotCode ? -1 : 1
  return natural.compare(a.currentSlotCode ?? '', b.currentSlotCode ?? '') || natural.compare(a.crabCode, b.crabCode)
}

export interface Candidate {
  crabCode: string
  slotCode: string | null
  /** Lượt đang mở của con này, nếu có. */
  open: SessionResponse | null
}

export interface Candidates {
  /** Lượt cân tay còn dở, tiếp tục được. */
  resumable: Candidate[]
  /** Chưa có quyết định hiện hành và chưa có lượt mở. */
  fresh: Candidate[]
  /** Đang có lượt mở ở trạm: không tự gợi ý, chọn thì phải huỷ lượt trạm trước. */
  atStation: Candidate[]
  /** Trạm đã gửi số, máy chủ đang xử lý: không huỷ được và không mở lượt tay chồng lên. */
  processing: Candidate[]
}

export function candidatesOf({ crabs, stock, decisions, done, open, excluded }: {
  crabs: CrabUnitResponse[]
  /** Trạng thái tồn của con còn chờ cân (stockToWeigh). */
  stock: WaitingStock[]
  /** Quyết định hiện hành của Lô. */
  decisions: GradeDecisionResponse[]
  /** Con vừa xử lý trong lần làm việc này, để danh sách cũ chưa kịp tải lại không gợi ý lại. */
  done: ReadonlySet<string>
  /** Mọi lượt chưa xong của Lô: Open và Received. */
  open: SessionResponse[]
  /** Con đang chờ kết luận hộp trống hoặc cua chết: không gợi ý cân. */
  excluded?: ReadonlySet<string>
}): Candidates {
  const received = new Set(open.filter((s) => s.status === 'Received').map((s) => s.crabCode))
  const openOf = new Map(open.filter((s) => s.status === 'Open').map((s) => [s.crabCode, s]))
  const current = new Set(decisions.map((d) => d.crabCode))
  const slotOf = new Map(crabs.map((c) => [c.crabCode, c.currentSlotCode]))
  const order = (a: Candidate, b: Candidate) =>
    byBox({ crabCode: a.crabCode, currentSlotCode: a.slotCode }, { crabCode: b.crabCode, currentSlotCode: b.slotCode })

  const waiting = crabs
    .filter((c) => stock.includes(c.inventoryStatus as WaitingStock) && !done.has(c.crabCode) && !current.has(c.crabCode) && !excluded?.has(c.crabCode))
    .map((c): Candidate => ({ crabCode: c.crabCode, slotCode: c.currentSlotCode, open: openOf.get(c.crabCode) ?? null }))
  return {
    // Lấy từ danh sách lượt mở chứ không từ danh sách cua, để lượt dở nào cũng quay lại được. Con đã có đề xuất (kể cả ở lượt khác)
    // thuộc tab Chờ duyệt, mời tiếp tục lượt cũ sẽ chồng số đo lên bản đang chờ.
    resumable: [...openOf.values()].filter((s) => s.procedure === 'Manual' && !done.has(s.crabCode) && !current.has(s.crabCode) && !excluded?.has(s.crabCode))
      .map((s): Candidate => ({ crabCode: s.crabCode, slotCode: slotOf.get(s.crabCode) ?? null, open: s })).sort(order),
    fresh: waiting.filter((c) => !c.open && !received.has(c.crabCode)).sort(order),
    processing: waiting.filter((c) => !c.open && received.has(c.crabCode)).sort(order),
    atStation: waiting.filter((c) => c.open?.procedure === 'Station').sort(order),
  }
}

/* ---------- số đo ---------- */

export const VALUE_KEYS = ['weightG', 'carapaceLengthCm', 'carapaceWidthCm', 'edgeBandMm'] as const
export type ValueKey = (typeof VALUE_KEYS)[number]
export type Values = Record<ValueKey, number | null>

const METRIC: Record<ValueKey, string> = {
  weightG: 'WeightG', carapaceLengthCm: 'CarapaceLengthCm', carapaceWidthCm: 'CarapaceWidthCm', edgeBandMm: 'EdgeBandMm',
}

/** Số đo mới nhất của từng chỉ tiêu, đúng cách máy chủ lấy khi đề xuất (API trả cũ trước, mới sau). */
export function latestValues(res: Pick<SessionMeasurementsResponse, 'session' | 'values'> | undefined): Values {
  const last = (key: ValueKey) => res?.values.filter((v) => v.metric === METRIC[key]).at(-1)?.value ?? null
  return {
    weightG: last('weightG') ?? res?.session.weightG ?? null,
    carapaceLengthCm: last('carapaceLengthCm'), carapaceWidthCm: last('carapaceWidthCm'), edgeBandMm: last('edgeBandMm'),
  }
}

/* ---------- phiên bản đang xem ---------- */

export const MEASUREMENT_CONFLICT = 'Số đo của con cua này đã thay đổi ở cửa sổ khác. Hãy xem bản mới trước khi đo lại.'

/** Khoá gửi kèm số đo khi con đã có đề xuất, để máy chủ không ghi chồng lên bản người gửi chưa xem. Lần ghi đầu không gửi gì. */
export const versionKeys = (d: GradeDecisionResponse | null | undefined): Pick<MeasurementValuesRequest, 'expectedDecisionNo' | 'expectedVersionNo'> =>
  d ? { expectedDecisionNo: d.decisionNo, expectedVersionNo: d.versionNo } : {}

/* ---------- đối chiếu phản hồi ---------- */

/** Lượt đo trong phản hồi có đúng là lượt đang thao tác không. */
export const isLocked = (s: SessionResponse, lock: ManualLock) =>
  s.sessionNo === lock.sessionNo && s.crabCode === lock.crabCode && s.batchCode === lock.batchCode && s.procedure === 'Manual'

/** Quyết định của đúng lô, con, lượt đang thao tác; khác khoá thì trả null để không hiện nút duyệt. */
export const lockedDecision = (res: SessionMeasurementsResponse, lock: ManualLock): GradeDecisionResponse | null => {
  const d = res.decision
  return d && isLocked(res.session, lock) && d.batchCode === lock.batchCode && d.crabCode === lock.crabCode && d.sessionNo === lock.sessionNo ? d : null
}

export const isPending = (d: GradeDecisionResponse) => d.isCurrent && (d.status === 'Draft' || d.status === 'Hold')
export const isDecided = (d: GradeDecisionResponse) => d.status === 'Approved' || d.status === 'Rejected'

const stage = (d: GradeDecisionResponse) => (isDecided(d) ? 2 : d.holdReasons.includes('QcHold') ? 1 : 0)

/** Bản mới hơn của cùng một con: phiên bản cao hơn, hoặc cùng quyết định nhưng đã đi xa hơn (bị giữ, đã chốt). Danh sách tải chậm không kéo lùi bản đang xem. */
export const newerOf = (shown: GradeDecisionResponse, listed: GradeDecisionResponse | undefined) =>
  listed && listed.crabCode === shown.crabCode &&
  (listed.versionNo > shown.versionNo || (listed.decisionNo === shown.decisionNo && stage(listed) > stage(shown))) ? listed : null

/** Sau khi mất phản hồi: máy chủ đã ghi đúng những số vừa gửi chưa? Phải có đúng một đề xuất mới so với bản đã gửi kèm và mọi số khớp. */
export function valuesRecorded(res: SessionMeasurementsResponse, lock: ManualLock, sent: MeasurementValuesRequest, before: string | null) {
  const d = lockedDecision(res, lock)
  if (!d || d.decisionNo === before) return false
  // Đi quá một phiên bản nghĩa là có người khác ghi xen vào, kể cả khi số mới nhất tình cờ trùng.
  if (sent.expectedVersionNo != null && d.versionNo !== sent.expectedVersionNo + 1) return false
  const now = latestValues(res)
  return VALUE_KEYS.every((key) => sent[key] == null || sent[key] === now[key])
}
