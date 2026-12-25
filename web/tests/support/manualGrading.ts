/* Máy chủ giả có trạng thái cho luồng cân tay và duyệt từng con (/qc/grading/:batchCode → Cân cua → Cân tay): giữ lượt đo, số đo, các phiên
   bản quyết định và số tổng hợp như backend để kiểm được cả chuỗi mở lượt → ghi số → duyệt. Quy tắc ở đây chỉ đủ cho kiểm thử giao diện,
   không thay cho test backend (GradingTests) và không chứng minh dữ liệu đã ghi đúng database. */
import type {
  BatchGradingSummary, CrabUnitResponse, GradeDecisionResponse, GradeRuleSetResponse, MeasurementValuesRequest, MeasurementValueResponse,
  SessionMeasurementsResponse, SessionResponse,
} from '../../src/shared/api/api.gen'
import { reply, type Api, type Call } from './app'
import { crabOf, decisionOf, deviceOf, sessionOf } from './operator'
import { ME, OTHER_QC, batchGrading, ruleSet, ruleSetRoe, standards, summary, taskGrading } from './qc'

export const CODE = batchGrading.batchCode
export const PAGE = `/qc/grading/${CODE}`
export const SESSIONS = '/api/measurement-sessions'
export const LIST = `/api/batches/${CODE}/measurement-sessions`
export const CONFLICT = 'Số đo của con cua này đã thay đổi ở cửa sổ khác. Hãy xem bản mới trước khi đo lại.'
const refuse = (status: number, code: string, detail: string) => reply(status, { status, code, detail })

/** Khoá phiên bản gửi kèm số đo, lấy từ đề xuất người gửi đang xem. */
export const versionOf = (d: GradeDecisionResponse) => ({ expectedDecisionNo: d.decisionNo, expectedVersionNo: d.versionNo })

const size = (label: string, lowerBound: number, upperBound: number | null, boundary = 'LowerInclusive') =>
  ({ id: lowerBound, ruleKind: 'Size', metric: 'WeightG', lowerBound, upperBound, unit: 'g', resultLabel: label, boundary, sortOrder: lowerBound, note: null })

/** Bộ quy tắc phiên bản 4 của cua thịt: 200, 250, 300, 400 g; mốc C 0,62. */
export const ruleSetV4: GradeRuleSetResponse = {
  ...ruleSet, id: 4, versionNo: 4,
  rules: [size('M', 200, 250), size('L', 250, 300), size('XL', 300, 400), size('XXL', 400, null), ...ruleSet.rules.filter((r) => r.ruleKind !== 'Size')],
}

export const crabs = (count: number, over: Partial<CrabUnitResponse> = {}) => Array.from({ length: count }, (_, i) =>
  crabOf(`CUB${String(i + 1).padStart(3, '0')}`, String(41 + i).padStart(4, '0'), { batchCode: CODE, ...over }))

export class GradingServer {
  crabs: CrabUnitResponse[]
  sessions = new Map<string, SessionResponse>()
  values = new Map<string, MeasurementValueResponse[]>()
  /** Mọi phiên bản, bản mới ở cuối. */
  decisions: GradeDecisionResponse[] = []
  rules: GradeRuleSetResponse
  crabType: string
  batchStatus = 'Harvesting'
  hasHolding = true
  hasSecondQc = true
  /** Việc cân còn phân cho tôi. */
  assigned = true
  private seq = 0

  constructor(private readonly api: Api, options: { crabs?: CrabUnitResponse[]; rules?: GradeRuleSetResponse; crabType?: string; stations?: boolean } = {}) {
    this.crabs = options.crabs ?? crabs(3)
    this.rules = options.rules ?? ruleSetV4
    this.crabType = options.crabType ?? 'FatteningMudCrab'
    const batch = `/api/batches/${CODE}`
    api.get('/api/qc/tasks', () => (this.assigned ? [{ ...taskGrading }] : []))
    api.get('/api/grading/standards', () => [{ ...standards[0], ruleSets: [this.rules, ruleSetRoe] }])
    api.get(`${batch}/grading`, () => this.summary())
    api.get(`${batch}/grade-decisions`, () => this.current())
    api.get(`${batch}/crab-units`, ({ query }) => this.crabs.filter((c) => !query.status || c.inventoryStatus === query.status))
    api.get(LIST, (call) => this.page(call))
    api.get(`/api/qc/batches/${CODE}/devices`, options.stations ? [deviceOf({ source: 'Real', borrowed: true, keyPrefix: '' })] : [])
    api.get(`/api/qc/batches/${CODE}/devices/ST-01/work`, { id: null, mode: null, reference: null })
    api.get(/^\/api\/crab-units\/[^/]+$/, ({ path }) => this.crabs.find((c) => c.crabCode === path.split('/').at(-1)) ?? reply(404))
    api.get(/^\/api\/crab-units\/[^/]+\/grade-decisions$/, ({ path }) => this.decisions.filter((d) => d.crabCode === path.split('/')[3]))
    api.get(/^\/api\/measurement-sessions\/[^/]+\/measurements$/, ({ path }) => this.measurements(path.split('/')[3]))
    api.get(/^\/api\/grade-decisions\/[^/]+$/, ({ path }) => this.decision(path.split('/')[3]))
    api.post(SESSIONS, ({ body }) => this.open((body as { crabCode: string }).crabCode))
    api.post(/^\/api\/measurement-sessions\/[^/]+\/cancel$/, ({ path }) => this.cancel(path.split('/')[3]))
    api.post(/^\/api\/measurement-sessions\/[^/]+\/values$/, ({ path, body }) => this.record(path.split('/')[3], body as MeasurementValuesRequest))
    api.post(/^\/api\/grade-decisions\/[^/]+\/approve$/, ({ path, body }) => this.approve(path.split('/')[3], body as { finalGrade: string }))
    api.post(/^\/api\/grade-decisions\/[^/]+\/hold$/, ({ path, body }) => this.hold(path.split('/')[3], (body as { reason: string }).reason))
    api.post(/^\/api\/grade-decisions\/[^/]+\/reject$/, ({ path, body }) => this.reject(path.split('/')[3], body as { Reason: string }))
  }

  current = () => this.decisions.filter((d) => d.isCurrent)
  decision = (no: string) => this.decisions.find((d) => d.decisionNo === no)!
  count = (status: string) => this.current().filter((d) => d.status === status).length

  summary(): BatchGradingSummary {
    const graded = new Set(this.current().map((d) => d.crabCode))
    return {
      ...summary, batchCode: CODE, crabType: this.crabType, batchStatus: this.batchStatus, hasHolding: this.hasHolding, ruleSetVersion: this.rules.versionNo, received: this.crabs.length, bySpec: [],
      notMeasured: this.crabs.filter((c) => ['Holding', 'Received'].includes(c.inventoryStatus) && !graded.has(c.crabCode)).length,
      draft: this.count('Draft'), hold: this.count('Hold'), approved: this.count('Approved'), rejected: this.count('Rejected'),
      substandard: this.current().filter((d) => d.isSubstandard).length,
    }
  }

  page({ query }: Call) {
    const size = Number(query.pageSize ?? 20)
    const at = Number(query.page ?? 1)
    const rows = [...this.sessions.values()].reverse().filter((s) => !query.status || s.status === query.status)
    return { items: rows.slice((at - 1) * size, at * size), page: at, pageSize: size, total: rows.length }
  }

  measurements(no: string): SessionMeasurementsResponse {
    return {
      session: this.sessions.get(no)!, values: this.values.get(no) ?? [], inferences: [],
      decision: this.decisions.filter((d) => d.sessionNo === no).at(-1) ?? null,
    }
  }

  open(crabCode: string, over: Partial<SessionResponse> = {}) {
    if ([...this.sessions.values()].some((s) => s.crabCode === crabCode && s.status === 'Open'))
      return reply(409, { status: 409, code: 'grading.crab_session_open', detail: 'Con cua này đang có một lượt đo chưa xong.' })
    const session = sessionOf({ sessionNo: `MS-${++this.seq}`, batchCode: CODE, crabCode, procedure: 'Manual', stationCode: null, ...over })
    this.sessions.set(session.sessionNo, session)
    return reply(201, session)
  }

  cancel(no: string) {
    const session = this.sessions.get(no)!
    if (session.status !== 'Open') return reply(409, { status: 409, detail: 'Lượt đo đã nhận bản tin của trạm nên không huỷ được (BR-224).' })
    const next = { ...session, status: 'Cancelled' }
    this.sessions.set(no, next)
    return next
  }

  /** Như backend: đã có đề xuất thì phải nêu đúng phiên bản đang xem; đã chuyển người thứ hai thì chỉ bổ sung chiều dài mai còn thiếu. */
  private refusal(no: string, body: MeasurementValuesRequest) {
    const old = this.current().find((d) => d.crabCode === this.sessions.get(no)!.crabCode)
    if (old && ['Approved', 'Rejected'].includes(old.status)) return refuse(409, 'grading.already_decided', 'Con cua đã có quyết định phân hạng; đổi hạng thì sửa quyết định (BR-157).')
    const matches = old
      ? old.decisionNo === body.expectedDecisionNo && old.versionNo === body.expectedVersionNo && old.sessionNo === no
      : body.expectedDecisionNo == null && body.expectedVersionNo == null
    if (!matches) return refuse(409, 'grading.measurement_conflict', CONFLICT)
    if (!old?.holdReasons.includes('QcHold')) return null
    if (!old.holdReasons.includes('CaliperRequired')) return refuse(409, 'grading.measurement_conflict', CONFLICT)
    return body.carapaceLengthCm != null && body.weightG == null && body.carapaceWidthCm == null && body.edgeBandMm == null ? null
      : refuse(422, 'grading.caliper_only', 'Con cua đang chờ người kiểm thứ hai: chỉ bổ sung chiều dài mai còn thiếu.')
  }

  /** Cửa sổ khác (đang xem đúng bản mới nhất) ghi thêm số đo. */
  otherWindow(no: string, values: MeasurementValuesRequest) {
    const old = this.current().find((d) => d.crabCode === this.sessions.get(no)!.crabCode)
    return this.record(no, { ...values, ...(old ? versionOf(old) : {}) })
  }

  record(no: string, body: MeasurementValuesRequest) {
    const refused = this.refusal(no, body)
    if (refused) return refused
    this.store(no, body)
    return this.measurements(no)
  }

  /** Lưu số đo vào lượt rồi đề xuất lại từ số mới nhất. */
  private store(no: string, body: MeasurementValuesRequest) {
    const session = this.sessions.get(no)!
    const at = new Date().toISOString()
    const add = (metric: string, value: number | null | undefined, unit: string) => (value == null ? []
      : [{ metric, value, unit, method: 'Manual', confidence: null, verificationStatus: 'Verified', recordedAt: at } as MeasurementValueResponse])
    this.values.set(no, [...(this.values.get(no) ?? []), ...add('WeightG', body.weightG, 'g'), ...add('CarapaceLengthCm', body.carapaceLengthCm, 'cm'),
      ...add('CarapaceWidthCm', body.carapaceWidthCm, 'cm'), ...add('EdgeBandMm', body.edgeBandMm, 'mm')])
    const last = (metric: string) => this.values.get(no)!.filter((v) => v.metric === metric).at(-1)?.value ?? null
    this.sessions.set(no, { ...session, status: 'Measured', weightG: last('WeightG'), capturedAt: at, receivedAt: at })
    this.propose(this.sessions.get(no)!, last('WeightG')!, last('CarapaceLengthCm'), last('EdgeBandMm'))
  }

  /** Đề xuất mới thay bản đang chờ của con đó. */
  propose(session: SessionResponse, weightG: number, length: number | null, band: number | null, over: Partial<GradeDecisionResponse> = {}) {
    const roe = this.crabType === 'RoeCrab'
    const c = length === null ? null : Math.round((weightG / length ** 3) * 1e4) / 1e4
    const grade = roe ? (band === null ? null : band <= 4 ? 'G1' : 'BELOW') : c === null ? null : c >= 0.62 ? 'G1' : 'BELOW'
    const holds = roe ? (band === null ? ['SensoryPending'] : []) : c === null ? ['CaliperRequired'] : c < 0.4 || c > 2 || weightG > 1000 ? ['WeightSuspect'] : []
    const old = this.current().find((d) => d.crabCode === session.crabCode)
    if (old) this.change(old.decisionNo, { status: 'Superseded', isCurrent: false })
    // Giữ lại theo sang bản mới; xác nhận của người thứ hai thì không.
    const held = old?.holdReasons.includes('QcHold') ? old : null
    if (held) holds.push('QcHold')
    const rule = this.rules.rules.find((r) => r.ruleKind === 'Size' && weightG >= r.lowerBound! && (r.upperBound === null || weightG < r.upperBound))
    this.decisions.push(decisionOf({
      crabUnitId: Number(session.crabCode.replace(/\D/g, '')), decisionNo: `GD-${this.decisions.length + 1}`, batchCode: CODE, crabCode: session.crabCode,
      sessionNo: session.sessionNo, ruleSetVersion: this.rules.versionNo, versionNo: (old?.versionNo ?? 0) + 1, status: holds.length ? 'Hold' : 'Draft', holdReasons: holds,
      weightG, carapaceLengthCm: length, cIndex: roe ? null : c, edgeBandMm: band, proposedSize: rule?.resultLabel ?? 'OUT',
      proposedCLevel: roe ? null : grade, proposedSensory: roe ? grade : null, proposedGrade: grade, cPassMark: roe ? null : 0.62, createdAt: new Date().toISOString(),
      ...(held ? { heldBy: held.heldBy, secondQcId: null, secondConfirmedAt: null, reason: held.reason } : {}), ...over,
    }))
  }

  change(no: string, over: Partial<GradeDecisionResponse>) {
    this.decisions = this.decisions.map((d) => (d.decisionNo === no ? { ...d, ...over } : d))
    return this.decision(no)
  }

  private stale(no: string) {
    const d = this.decision(no)
    return d.isCurrent && ['Draft', 'Hold'].includes(d.status) ? null
      : reply(409, { status: 409, code: 'grading.decision_not_current', detail: 'Quyết định này không còn là bản hiện hành.' })
  }

  private settle(no: string, over: Partial<GradeDecisionResponse>, stock: string) {
    const d = this.change(no, { decidedBy: ME, decidedAt: new Date().toISOString(), ...over })
    this.crabs = this.crabs.map((c) => (c.crabCode === d.crabCode ? { ...c, inventoryStatus: stock } : c))
    // Chốt hết cua thì máy chủ đóng việc cân.
    const s = this.summary()
    if (s.notMeasured + s.draft + s.hold === 0) this.assigned = false
    return d
  }

  approve(no: string, body: { finalGrade: string; reason?: string | null }) {
    return this.stale(no) ?? this.settle(no, {
      status: 'Approved', finalSize: this.decision(no).proposedSize, finalGrade: body.finalGrade, reason: body.reason ?? null, isSubstandard: body.finalGrade === 'BELOW',
    }, 'Graded')
  }

  hold(no: string, reason: string) {
    if (!this.hasSecondQc) return reply(409, { status: 409, detail: 'Chưa có nhân viên kiểm phẩm thứ hai để phân việc.' })
    if (this.decision(no).holdReasons.includes('CaliperRequired')) return refuse(422, 'grading.caliper_required', 'Đo chiều dài mai trước khi chuyển cho QC thứ hai.')
    return this.stale(no) ?? this.change(no, { status: 'Hold', holdReasons: [...this.decision(no).holdReasons, 'QcHold'], heldBy: ME, secondQcId: OTHER_QC, reason })
  }

  reject(no: string, body: { Reason: string }) {
    const old = this.decision(no)
    if (old.isCurrent && old.status === 'Approved') {
      // Như backend: loại con đã duyệt tạo phiên bản mới có mã mới; bản cũ vẫn ghi Approved, chỉ bỏ cờ hiện hành.
      this.change(no, { isCurrent: false })
      this.decisions.push({ ...old, decisionNo: `GD-${this.decisions.length + 1}`, versionNo: old.versionNo + 1, isCurrent: true })
      return this.settle(this.decisions.at(-1)!.decisionNo, { status: 'Rejected', finalSize: null, finalGrade: null, reason: body.Reason }, 'Destroyed')
    }
    return this.stale(no) ?? this.settle(no, { status: 'Rejected', reason: body.Reason }, 'Rejected')
  }

  /** Lượt trạm đang mở cho một con. */
  atStation(crabCode: string) {
    this.open(crabCode, { procedure: 'Station', stationCode: 'ST-01' })
    return `MS-${this.seq}`
  }
  /** Trạm gửi số cân, còn chờ ảnh nên chưa có đề xuất: lượt sang Received, không huỷ được nữa. */
  arrive(no: string, weightG = 380) {
    this.sessions.set(no, { ...this.sessions.get(no)!, status: 'Received', weightG, receivedAt: new Date().toISOString() })
  }
  /** Hồ sơ cũ bị kẹt: đã giữ lại khi còn thiếu chiều dài mai. */
  stuck(crabCode: string, over: Partial<GradeDecisionResponse> = {}) {
    this.open(crabCode)
    const no = `MS-${this.seq}`
    this.record(no, { weightG: 420 })
    const d = this.decisions.at(-1)!
    return this.change(d.decisionNo, { status: 'Hold', holdReasons: [...d.holdReasons, 'QcHold'], heldBy: ME, secondQcId: null, reason: 'Nghi càng yếu', ...over })
  }

  /** Đề xuất xuất hiện từ nơi khác (cửa sổ hoặc trạm khác), chưa ai chốt. Con đã có đề xuất thì bản này thuộc lượt mới. */
  waiting(crabCode: string, weightG = 380) {
    this.open(crabCode)
    this.store(`MS-${this.seq}`, { weightG, carapaceLengthCm: 8 })
    return this.decisions.at(-1)!
  }
}
