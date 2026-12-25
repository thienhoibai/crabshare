/* Cân tay và duyệt từng con khi thu hoạch (tab Cân cua → Cân tay). Mỗi lúc chỉ có một thẻ: chọn con → nhập số đo → xem đề xuất và duyệt,
   thay nội dung tại chỗ, mã cua và hộp luôn ở đầu thẻ. Máy chủ xác nhận xong mới đưa lên con gợi ý kế tiếp; QC đối chiếu hộp
   rồi tự bấm mới mở lượt, không mở ngầm.
   GET /api/batches/{lô}/crab-units, …/measurement-sessions?status=Open; POST /api/measurement-sessions, …/{no}/cancel;
   GET …/{no}/measurements. Số đo ở ManualMeasureForm, phán quyết ở ManualReviewCard. */
import { useCallback, useEffect, useRef, useState, type ReactNode, type RefObject } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import type {
  BatchGradingSummary, CrabUnitResponse, GradeDecisionResponse, GradingStandardResponse, OpenSessionRequest, PagedResultOfSessionResponse,
  SessionMeasurementsResponse, SessionResponse,
} from '../../shared/api/api.gen'
import {
  Field, OpBadge, OpBtn, OpConfirm, OpEmpty, OpError, OpLoading, OpNote, OpPanel, Select, errorMessage, http, label, toast, useGet,
} from '../../shared/ui/console'
import { RefreshCw, Scale } from '../../shared/ui/icons'
import { ManualMeasureForm, measurementsPath } from './ManualMeasureForm'
import { ManualReviewCard } from './ManualReviewCard'
import { MissingCrabDialog } from './MissingCrabDialog'
import { isUncertain } from './decisionSend'
import {
  candidatesOf, isDecided, isLocked, isPending, latestValues, lockedDecision, newerOf, stockQuery, type Candidate, type ManualLock,
  type ValueKey, type WaitingStock,
} from './manualGrading'
import { BatchOutcome, useArmed } from './parts'
import { ruleSetOf } from './qc'
import { shortCode } from '../../shared/lib/shortCode'

export type ManualRole = 'session' | 'second' | 'holder' | 'none'

export interface ManualContext {
  summary: BatchGradingSummary
  /** Quyết định hiện hành của Lô. */
  decisions: GradeDecisionResponse[]
  standards: { data?: GradingStandardResponse[]; refetch: () => unknown }
  roleOf: (d: GradeDecisionResponse) => ManualRole
  lock: ManualLock | null
  onLock: (lock: ManualLock | null) => void
  /** Con đã xử lý trong lần làm việc này. */
  done: ReadonlySet<string>
  onDone: (d: GradeDecisionResponse) => void
  /** Danh sách đã tải lại sau thao tác ghi gần nhất. */
  synced: boolean
  onDirty: (dirty: boolean) => void
  /** Đang gửi một thao tác ghi: trang không cho đổi tab để khỏi gửi thêm từ chỗ khác. */
  onSending: (sending: boolean) => void
  /** Mở tab Chờ duyệt, bám theo quyết định nếu có. */
  onQueue: (decisionNo?: string) => void
  /** Con đang chờ kết luận hộp trống hoặc cua chết. */
  underCheck?: ReadonlySet<string>
  /** Được báo không tìm thấy cua (người kiểm đang phân, đã điểm danh, lô lưu nuôi). */
  canReportMissing?: boolean
}

const enc = encodeURIComponent
const sessionsPath = (batchCode: string) => `/api/batches/${enc(batchCode)}/measurement-sessions`

/** Đọc đủ mọi trang của một trạng thái; 100 lượt đầu không phải là toàn bộ. */
async function readSessions(batchCode: string, status: 'Open' | 'Received', signal?: AbortSignal): Promise<SessionResponse[]> {
  const found = new Map<string, SessionResponse>()
  for (let page = 1; ; page++) {
    const res = (await http.get<PagedResultOfSessionResponse>(sessionsPath(batchCode), { params: { status, page, pageSize: 100 }, signal })).data
    res.items.forEach((s) => found.set(s.sessionNo, s))
    if (res.items.length === 0 || page * res.pageSize >= res.total) return [...found.values()]
  }
}

/** Lượt chưa xong: đang mở, hoặc trạm đã gửi số mà chưa có đề xuất (máy chủ không chặn mở lượt tay chồng lên lượt Received). */
const readUnfinished = async (batchCode: string, signal?: AbortSignal) =>
  (await Promise.all([readSessions(batchCode, 'Open', signal), readSessions(batchCode, 'Received', signal)])).flat()

const unfinishedKey = (batchCode: string) => [sessionsPath(batchCode), 'unfinished']
const useUnfinished = (batchCode: string) => useQuery({
  queryKey: unfinishedKey(batchCode),
  queryFn: ({ signal }) => readUnfinished(batchCode, signal),
  refetchInterval: 15_000,
})

const crabTitle = (crabCode: string, slotCode: string | null) => (slotCode ? `Hộp ${slotCode} · ${shortCode(crabCode)}` : shortCode(crabCode))

/** Đưa tiêu điểm tới mã cua ở đầu thẻ (Enter hay máy quét không rơi vào nút nào) và cuộn vừa đủ để thấy cả thẻ lẫn nút chính. */
function showCard(title: HTMLHeadingElement | null) {
  title?.focus({ preventScroll: true })
  title?.closest('.op-panel')?.scrollIntoView({ block: 'nearest' })
}

/** Đầu thẻ cố định của con đang thao tác. */
function CrabHead({ crabCode, slotCode, badge = true, titleRef }: {
  crabCode: string
  slotCode: string | null
  badge?: boolean
  titleRef?: RefObject<HTMLHeadingElement | null>
}) {
  return (
    <div className="qc-head">
      <div>
        <h2 className="qc-code" ref={titleRef} tabIndex={-1}>{crabTitle(crabCode, slotCode)}</h2>
        {!slotCode && <small className="rd-muted">Chưa có vị trí hộp, đối chiếu theo mã cua.</small>}
      </div>
      {badge && <OpBadge>Cân tay</OpBadge>}
    </div>
  )
}

export function ManualGradingFlow({ batchCode, stock, switcher, ...ctx }: ManualContext & {
  batchCode: string
  /** Trạng thái tồn của con còn chờ cân (stockToWeigh). */
  stock: WaitingStock[]
  /** Bộ chọn cách cân, chỉ hiện khi chưa mở lượt nào. */
  switcher?: ReactNode
}) {
  const crabs = useGet<CrabUnitResponse[]>(`/api/batches/${enc(batchCode)}/crab-units`, stockQuery(stock))
  const open = useUnfinished(batchCode)
  const { lock } = ctx
  const candidates = crabs.data && open.data
    ? candidatesOf({ crabs: crabs.data, stock, decisions: ctx.decisions, done: ctx.done, open: open.data, excluded: ctx.underCheck })
    : null
  const reload = () => { void crabs.refetch(); void open.refetch() }

  if (lock) {
    const others = candidates ? [...candidates.resumable, ...candidates.fresh].filter((c) => c.crabCode !== lock.crabCode) : []
    const slotCode = lock.slotCode ?? crabs.data?.find((c) => c.crabCode === lock.crabCode)?.currentSlotCode ?? null
    // Chưa đọc được danh sách thì theo số chưa cân của lô, để không báo nhầm đây là con cuối.
    const hasNext = candidates ? others.length > 0 : ctx.summary.notMeasured > 0
    return <SessionCard key={lock.sessionNo} {...ctx} lock={lock} slotCode={slotCode} hasNext={hasNext} />
  }
  if (!candidates) {
    const failed = crabs.isError ? crabs.error : open.isError ? open.error : null
    return <OpPanel accent>{switcher}{failed ? <OpError error={failed} onRetry={reload} /> : <OpLoading />}</OpPanel>
  }
  return <PickCard {...ctx} batchCode={batchCode} candidates={candidates} switcher={switcher} reload={reload} />
}

/* ---------- chọn con và mở lượt ---------- */

function PickCard({ batchCode, candidates, switcher, reload, summary, decisions, done, synced, onLock, onQueue, canReportMissing }: ManualContext & {
  batchCode: string
  candidates: NonNullable<ReturnType<typeof candidatesOf>>
  switcher?: ReactNode
  reload: () => void
}) {
  const queryClient = useQueryClient()
  const { resumable, fresh, atStation, processing } = candidates
  const all = [...resumable, ...fresh, ...atStation]
  /** Con QC đã tự chọn hoặc đã bấm cân. Con đó rời danh sách thì báo tại chỗ, không tự thay bằng con khác. */
  const [chosen, setChosen] = useState<Candidate | null>(null)
  const [suggested, setSuggested] = useState<string | null>(null)
  const [changing, setChanging] = useState(resumable.length > 1)
  const [missing, setMissing] = useState(false)
  const [phase, setPhase] = useState<'idle' | 'sending' | 'checking' | 'unknown'>('idle')
  const [error, setError] = useState<string | null>(null)
  const gate = useRef(false)
  const wanted = useRef<Candidate | null>(null)
  const titleRef = useRef<HTMLHeadingElement>(null)

  // Giữ nguyên con đang gợi ý qua các lần tự tải lại; chỉ đổi khi con đó không còn cân được, để không đổi mã ngay dưới tay QC.
  const auto = [...resumable, ...fresh].find((c) => c.crabCode === suggested) ?? resumable[0] ?? fresh[0] ?? null
  if ((auto?.crabCode ?? null) !== suggested) setSuggested(auto?.crabCode ?? null)
  const crab = chosen ? all.find((c) => c.crabCode === chosen.crabCode) ?? chosen : auto
  const gone = !!chosen && !all.some((c) => c.crabCode === chosen.crabCode)
  const station = crab?.open?.procedure === 'Station' ? crab.open : null
  const busy = phase !== 'idle'
  // Cú nhấn đúp vào "Duyệt và cân con tiếp" không được mở luôn lượt của con sau.
  const armed = useArmed()

  // Rời thẻ này rồi (đổi tab, sang con khác) thì phản hồi về muộn không được chiếm thẻ đang làm; lượt đã mở vẫn quay lại được từ danh sách.
  const alive = useRef(true)
  useEffect(() => { alive.current = true; return () => { alive.current = false } }, [])

  // Vừa xử lý xong một con thì đưa tiêu điểm tới con kế tiếp để đọc ngay mã hộp.
  useEffect(() => { if (done.size > 0) showCard(titleRef.current) }, [done.size])

  const enter = (s: SessionResponse, c: Candidate) => {
    if (!alive.current) return
    onLock({ batchCode, crabCode: s.crabCode, sessionNo: s.sessionNo, slotCode: c.slotCode })
  }
  const release = (message: string | null) => { gate.current = false; setPhase('idle'); setError(message) }

  /** Mất phản hồi khi huỷ lượt trạm hoặc mở lượt: đọc lại lượt đang mở của đúng con trước khi cho bấm tiếp. */
  const recheck = async () => {
    const c = wanted.current
    if (!c) return release(null)
    setPhase('checking')
    setError(null)
    try {
      const now = await readUnfinished(batchCode)
      const mine = now.find((s) => s.crabCode === c.crabCode)
      queryClient.setQueryData(unfinishedKey(batchCode), now)
      if (mine?.procedure === 'Manual' && mine.status === 'Open') return enter(mine, c)
      release(mine ? 'Mất kết nối, con này vẫn đang có lượt ở trạm. Kiểm tra rồi bấm lại.' : 'Mất kết nối và máy chủ chưa mở lượt nào cho con này. Bấm lại để mở.')
    } catch {
      setPhase('unknown')
      setError('Mất kết nối, chưa rõ lượt đã mở hay chưa. Bấm Kiểm tra lại trước khi làm tiếp.')
    }
  }

  const start = async () => {
    if (!crab || gone || gate.current) return
    if (crab.open?.procedure === 'Manual') return enter(crab.open, crab)
    gate.current = true
    wanted.current = crab
    setChosen(crab)
    setPhase('sending')
    setError(null)
    try {
      // Đổi cách đo: huỷ xong lượt đang chờ ở trạm của đúng con này rồi mới mở lượt tay.
      if (crab.open) await http.post<SessionResponse>(`/api/measurement-sessions/${enc(crab.open.sessionNo)}/cancel`)
    } catch (failure) {
      if (isUncertain(failure)) return void recheck()
      reload()
      void queryClient.invalidateQueries()
      return release(`Không huỷ được lượt ở trạm: ${errorMessage(failure)}`)
    }
    try {
      const body: OpenSessionRequest = { crabCode: crab.crabCode, procedure: 'Manual', stationCode: null }
      const s = (await http.post<SessionResponse>('/api/measurement-sessions', body)).data
      if (s.crabCode !== crab.crabCode || s.procedure !== 'Manual' || s.status !== 'Open') return void recheck()
      void queryClient.invalidateQueries()
      // Lượt vừa mở chưa có số đo: dùng luôn phản hồi của máy chủ làm dữ liệu đầu của thẻ. Lượt dở thì thẻ tự đọc lại.
      queryClient.setQueryData<SessionMeasurementsResponse>([measurementsPath(s.sessionNo), undefined], { session: s, values: [], inferences: [], decision: null })
      enter(s, crab)
    } catch (failure) {
      if (isUncertain(failure)) return void recheck()
      reload()
      release(errorMessage(failure))
    }
  }

  if (!crab) return (
    <NoneLeft summary={summary} synced={synced} switcher={switcher} reload={reload} onQueue={onQueue} atStation={atStation.length} processing={processing.length}
      onStation={() => { setChosen(atStation[0]); setChanging(true) }} />
  )

  if (gone) {
    const pending = decisions.find((d) => d.crabCode === crab.crabCode && isPending(d))
    return (
      <OpPanel accent>
        <CrabHead crabCode={crab.crabCode} slotCode={crab.slotCode} titleRef={titleRef} />
        {error && <div role="alert"><OpNote tone="danger">{error}</OpNote></div>}
        <OpNote tone="warn">
          {pending ? 'Con này vừa có đề xuất ở nơi khác. Mở Chờ duyệt để xem đúng bản đó.'
            : processing.some((c) => c.crabCode === crab.crabCode) ? 'Trạm đã nhận số của con này và đang xử lý. Chờ đề xuất rồi duyệt ở tab Chờ duyệt.'
              : 'Con này không còn trong danh sách chờ cân: đã được xử lý hoặc đổi trạng thái ở nơi khác.'}
        </OpNote>
        <div className="qc-acts">
          <OpBtn type="button" disabled={busy} onClick={() => { setChosen(null); setError(null) }}>Chọn con khác</OpBtn>
          {pending && <OpBtn type="button" variant="ghost" onClick={() => onQueue(pending.decisionNo)}>Mở Chờ duyệt</OpBtn>}
        </div>
      </OpPanel>
    )
  }

  const option = (c: Candidate) => <option key={c.crabCode} value={c.crabCode}>{crabTitle(c.crabCode, c.slotCode)}</option>
  return (
    <OpPanel accent>
      {switcher}
      <CrabHead crabCode={crab.crabCode} slotCode={crab.slotCode} titleRef={titleRef} badge={!switcher} />
      {resumable.length > 1 && <OpNote tone="info">Còn {resumable.length} lượt cân tay chưa xong. Chọn đúng con đang cầm để tiếp tục.</OpNote>}
      {changing && (
        <Field label="Chọn con cua">
          <Select value={crab.crabCode} disabled={busy} onChange={(e) => { setChosen(all.find((c) => c.crabCode === e.target.value) ?? null); setError(null) }}>
            {resumable.length > 0 && <optgroup label="Lượt cân tay còn dở">{resumable.map(option)}</optgroup>}
            {fresh.length > 0 && <optgroup label="Chưa cân">{fresh.map(option)}</optgroup>}
            {atStation.length > 0 && <optgroup label="Đang có lượt ở trạm">{atStation.map(option)}</optgroup>}
          </Select>
        </Field>
      )}
      {station && (
        <OpNote tone="warn">
          Con {shortCode(crab.crabCode)} đang có lượt đo ở trạm {station.stationCode ?? ''}. Bấm nút dưới để huỷ lượt đó và cân tay.
        </OpNote>
      )}
      {phase === 'checking' && <OpNote tone="info">Mất phản hồi, đang đọc lại từ máy chủ…</OpNote>}
      {error && <div role="alert"><OpNote tone="danger">{error}</OpNote></div>}
      <div className="qc-acts">
        {phase === 'unknown'
          ? <OpBtn key="recheck" type="button" onClick={() => void recheck()}><RefreshCw size={17} /> Kiểm tra lại</OpBtn>
          : (
            <OpBtn key="start" type="button" disabled={busy || !armed} onClick={() => void start()}>
              <Scale size={18} /> {busy ? 'Đang mở…' : station ? 'Chuyển sang cân tay' : crab.open ? 'Tiếp tục cân con này' : 'Cân con này'}
            </OpBtn>
          )}
        {!changing && all.length > 1 && <OpBtn key="change" type="button" variant="ghost" disabled={busy} onClick={() => setChanging(true)}>Đổi con</OpBtn>}
        {canReportMissing && crab.slotCode && !crab.open && (
          <OpBtn key="missing" type="button" variant="ghost" disabled={busy} onClick={() => setMissing(true)}>Báo không tìm thấy cua</OpBtn>
        )}
      </div>
      {missing && (
        <MissingCrabDialog batchCode={batchCode} crabCode={crab.crabCode} slotCode={crab.slotCode} onClose={() => setMissing(false)}
          onReported={() => { setChosen(null); setError(null); reload() }} />
      )}
    </OpPanel>
  )
}

/** Không còn con nào để gợi ý: chỉ báo xong khi số liệu mới nhất của máy chủ cũng nói vậy. */
export function NoneLeft({ summary: s, atStation = 0, processing = 0, onStation, synced, switcher, reload, onQueue }: {
  summary: BatchGradingSummary
  /** Số con chưa cân đang có lượt mở ở trạm. */
  atStation?: number
  /** Số con trạm đã gửi số, đang chờ xử lý. */
  processing?: number
  onStation?: () => void
  synced: boolean
  switcher?: ReactNode
  reload: () => void
  onQueue: () => void
}) {
  const waiting = s.draft + s.hold
  if (!synced) return <OpPanel accent>{switcher}<OpLoading label="Đã ghi nhận, đang tải lại danh sách…" /></OpPanel>
  if (s.notMeasured > 0) return (
    <OpPanel accent>
      {switcher}
      <OpNote tone="warn">
        {atStation + processing > 0
          ? `Còn ${s.notMeasured} con chưa có đề xuất, trong đó ${atStation + processing} con đang có lượt ở trạm.`
          : `Còn ${s.notMeasured} con chưa cân nhưng chưa thấy trong danh sách. Tải lại để đồng bộ.`}
      </OpNote>
      <div className="qc-acts">
        {atStation > 0 && <OpBtn type="button" onClick={onStation}>Chọn con ở trạm để cân tay</OpBtn>}
        <OpBtn type="button" variant="ghost" onClick={reload}><RefreshCw size={16} /> Tải lại danh sách</OpBtn>
      </div>
    </OpPanel>
  )
  if (waiting > 0) return (
    <OpPanel accent>
      {switcher}
      <OpEmpty title={`Đã cân hết · Còn ${waiting} con chờ duyệt`} icon={<Scale size={26} />} />
      <div className="qc-acts"><OpBtn type="button" onClick={onQueue}>Mở Chờ duyệt</OpBtn></div>
    </OpPanel>
  )
  return <OpPanel accent>{switcher}<BatchOutcome summary={s} /></OpPanel>
}

/* ---------- con đang thao tác ---------- */

function SessionCard({ lock, slotCode, hasNext, summary, decisions, standards, roleOf, underCheck, onLock, onDone, onDirty, onSending, onQueue }: ManualContext & {
  lock: ManualLock
  slotCode: string | null
  hasNext: boolean
}) {
  const queryClient = useQueryClient()
  const data = useGet<SessionMeasurementsResponse>(measurementsPath(lock.sessionNo))
  const titleRef = useRef<HTMLHeadingElement>(null)
  /** Biểu mẫu số đo đang mở và đề xuất lúc mở (null: nhập lần đầu). Giữ tới khi lưu hoặc QC bỏ, để bản ghi nơi khác không thay mất số đang gõ. */
  const [draft, setDraft] = useState<{ base: GradeDecisionResponse | null; focus: ValueKey } | null>(null)
  /** Quyết định QC đang xem (null: chưa có đề xuất, undefined: chưa đọc lượt). Bản khác tới thì khoá và để QC tự mở, không thay ngay dưới tay. */
  const [seen, setSeen] = useState<string | null | undefined>(undefined)
  const [cancelling, setCancelling] = useState(false)
  const [busy, setBusy] = useState(false)
  const report = useCallback((locked: boolean, sending: boolean) => { setBusy(locked); onSending(sending) }, [onSending])
  const refuse = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: [measurementsPath(lock.sessionNo)] })
    void queryClient.invalidateQueries({ queryKey: [`/api/batches/${enc(lock.batchCode)}/grade-decisions`] })
    void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] })
  }, [queryClient, lock.sessionNo, lock.batchCode])

  const res = data.data
  const decision = res ? lockedDecision(res, lock) : null
  if (res && seen === undefined) {
    setSeen(decision?.decisionNo ?? null)
    if (res.session.status === 'Open') setDraft({ base: null, focus: 'weightG' })
  }
  const entering = draft ?? (res?.session.status === 'Open' ? { base: null, focus: 'weightG' as const } : null)

  // Đổi từ nhập số sang duyệt thì đưa tiêu điểm lên đầu thẻ.
  const reviewing = !!decision && !entering && res?.session.status === 'Measured'
  const wasReviewing = useRef<boolean | null>(null)
  useEffect(() => {
    if (reviewing && wasReviewing.current === false) showCard(titleRef.current)
    if (res) wasReviewing.current = reviewing
  }, [reviewing, res])

  const shell = (children: ReactNode) => (
    <OpPanel accent>
      <CrabHead crabCode={lock.crabCode} slotCode={slotCode} titleRef={titleRef} />
      {/* Báo cáo tới lúc đang cầm con này: giữ số đang gõ, máy chủ chưa nhận cho tới khi có kết luận. */}
      {underCheck?.has(lock.crabCode) && <OpNote tone="warn">Con này đang chờ kết luận ở thẻ Buổi thu hoạch phía trên. Chưa lưu số hay duyệt được.</OpNote>}
      {children}
    </OpPanel>
  )
  const leave = (text: string, tone: 'info' | 'warn' = 'info', next = 'Chọn con khác', extra?: ReactNode) => shell(
    <>
      <OpNote tone={tone}>{text}</OpNote>
      <div className="qc-acts"><OpBtn type="button" onClick={() => onLock(null)}>{next}</OpBtn>{extra}</div>
    </>,
  )

  if (!res) return shell(data.isError
    ? <><OpError error={data.error} onRetry={() => void data.refetch()} /><div className="qc-acts"><OpBtn type="button" variant="ghost" onClick={() => onLock(null)}>Chọn con khác</OpBtn></div></>
    : <OpLoading />)
  if (!isLocked(res.session, lock)) return leave('Dữ liệu lượt đo không khớp mã cua trên thẻ. Dừng lại và đối chiếu với người phụ trách.', 'warn')

  const cancelBox = cancelling && (
    <CancelBox lock={lock} title={crabTitle(lock.crabCode, slotCode)} onClose={() => setCancelling(false)} onRefused={refuse}
      onCancelled={() => { toast('Đã huỷ lượt đo.'); onLock(null) }} />
  )
  if (res.session.status === 'Cancelled' || res.session.status === 'Failed') return leave(`Lượt cân này ${res.session.status === 'Failed' ? 'bị lỗi' : 'đã huỷ'}. Chọn lại con để cân.`, 'warn')

  const rule = ruleSetOf(standards.data, summary.crabType, decision?.ruleSetVersion ?? summary.ruleSetVersion ?? -1)
  const needsBand = rule ? rule.rules.some((r) => r.metric === 'EdgeBandMm') : summary.crabType.includes('Roe')
  const saved = (next: SessionMeasurementsResponse) => { setSeen(lockedDecision(next, lock)?.decisionNo ?? null); setDraft(null) }
  const viewLatest = () => {
    void data.refetch().then((r) => {
      setSeen((r.data ? lockedDecision(r.data, lock) : null)?.decisionNo ?? null)
      setDraft(null)
    })
  }

  // Bản hiện hành của con này trong danh sách của Lô, có thể thuộc lượt đo khác.
  const listed = decisions.find((d) => d.crabCode === lock.crabCode)
  const newer = decision ? newerOf(decision, listed) : listed ?? null
  const latest = newer ?? decision

  if (latest && isDecided(latest) && latest.isCurrent) return leave(
    `Con này đã được xử lý: ${label('grade', latest.status)}${latest.finalGrade ? ` · ${label('gradeCode', latest.finalGrade)}` : ''}.`, 'info', 'Cân con khác')
  if (newer && newer.sessionNo !== lock.sessionNo) return leave(
    'Con này đã có số đo mới ở lượt khác. Không dùng số của lượt này để duyệt; mở bản mới và kiểm lại.', 'warn', 'Cân con khác',
    <>
      <OpBtn type="button" variant="ghost" onClick={() => { onLock(null); onQueue(newer.decisionNo) }}>Mở bản mới</OpBtn>
      {res.session.status === 'Open' && <OpBtn type="button" variant="ghost" onClick={() => setCancelling(true)}>Hủy lượt này</OpBtn>}
      {cancelBox}
    </>)

  const role = latest ? roleOf(latest) : null
  if (role === 'holder') return leave('Bạn đã giữ lại con này. Chờ người kiểm thứ hai.', 'info', 'Cân con khác')
  if (latest && role !== 'session') return leave('Con này không còn phân cho bạn duyệt ở đây.', 'info', 'Cân con khác',
    role === 'second' ? <OpBtn type="button" variant="ghost" onClick={() => { onLock(null); onQueue(latest.decisionNo) }}>Mở Chờ duyệt</OpBtn> : undefined)

  if (entering) return (
    <>
      {shell(
        <ManualMeasureForm key={entering.base?.decisionNo ?? 'first'} lock={lock} data={res} needsBand={needsBand} focus={entering.focus}
          conflict={(latest?.decisionNo ?? null) !== (entering.base?.decisionNo ?? null)} onViewLatest={viewLatest}
          onSaved={saved} onRefused={refuse} onDirty={onDirty} onBusy={report}>
          {res.session.status === 'Open'
            ? <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => setCancelling(true)}>Hủy lượt</OpBtn>
            : entering.base && <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => setDraft(null)}>Bỏ sửa</OpBtn>}
        </ManualMeasureForm>,
      )}
      {cancelBox}
    </>
  )

  if (!decision || !latest) return shell(
    <>
      <OpNote tone="warn">Số đo đã ghi nhưng chưa đọc được đề xuất của lượt này. Tải lại trước khi duyệt.</OpNote>
      {cancelBox}
      <div className="qc-acts"><OpBtn type="button" disabled={data.isFetching} onClick={() => void data.refetch()}><RefreshCw size={16} /> Tải lại</OpBtn></div>
    </>,
  )

  const stale = !!newer || decision.decisionNo !== seen || !isPending(decision)
  return shell(
    <>
      {cancelBox}
      {stale && (
        <div role="alert" className="op-stack" style={{ gap: 10 }}>
          <OpNote tone="warn">Con này vừa có bản đề xuất mới. Xem lại số đo và hạng trước khi duyệt.</OpNote>
          <OpBtn type="button" onClick={() => { void data.refetch().then((r) => setSeen((r.data ? lockedDecision(r.data, lock) : null)?.decisionNo ?? null)) }}>Xem bản mới</OpBtn>
        </div>
      )}
      {!stale && (
        <ManualReviewCard key={decision.decisionNo} decision={decision} crabType={summary.crabType} ruleSet={rule} reloadRules={() => void standards.refetch()}
          values={latestValues(res)} recordedAt={res.values.at(-1)?.recordedAt ?? res.session.capturedAt} hasNext={hasNext}
          onRemeasure={(focus) => setDraft({ base: decision, focus })} onCommitted={onDone} onRefused={refuse} onBusy={report} />
      )}
    </>,
  )
}

/** Huỷ lượt chưa có số đo. Trạm hay cửa sổ khác đã ghi số thì máy chủ từ chối và thẻ tải lại đúng lượt. */
function CancelBox({ lock, title, onClose, onCancelled, onRefused }: {
  lock: ManualLock
  title: string
  onClose: () => void
  onCancelled: () => void
  onRefused: () => void
}) {
  const queryClient = useQueryClient()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const [note, setNote] = useState<string | null>(null)

  const finish = () => {
    void queryClient.invalidateQueries()
    // Bỏ ngay lượt vừa huỷ khỏi danh sách đang có, để không mời tiếp tục lượt đó trong lúc chờ tải lại.
    queryClient.setQueryData<SessionResponse[]>(unfinishedKey(lock.batchCode), (old) => old?.filter((s) => s.sessionNo !== lock.sessionNo))
    onCancelled()
  }
  const cancel = async () => {
    if (pending) return
    setPending(true)
    setError(null)
    setNote(null)
    try {
      await http.post<SessionResponse>(`/api/measurement-sessions/${enc(lock.sessionNo)}/cancel`)
      return finish()
    } catch (failure) {
      if (!isUncertain(failure)) { setError(failure); onRefused() }
      else {
        try {
          if ((await http.get<SessionMeasurementsResponse>(measurementsPath(lock.sessionNo))).data.session.status === 'Cancelled') return finish()
          setNote('Mất kết nối và máy chủ chưa huỷ lượt. Bấm lại nếu vẫn muốn huỷ.')
        } catch {
          setNote('Mất kết nối, chưa rõ lượt đã huỷ hay chưa. Bấm lại khi có mạng.')
        }
      }
    }
    setPending(false)
  }
  return (
    <OpConfirm title="Huỷ lượt đo" sub={title} confirmLabel="Huỷ lượt đo" variant="danger" pending={pending} error={error} onConfirm={() => void cancel()} onClose={onClose}>
      <p>Con cua quay lại danh sách chưa cân. Số đang nhập sẽ bỏ.</p>
      {note && <OpNote tone="warn">{note}</OpNote>}
    </OpConfirm>
  )
}
