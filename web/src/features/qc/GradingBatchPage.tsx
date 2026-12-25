/* /qc/grading/:batchCode — Cân và duyệt phân hạng của một Lô (BR-155…157, BR-017).
   Người được phân việc GradingSession điểm danh rồi cân từng con ở tab Cân cua: cân tay thì duyệt ngay trên thẻ của con đó,
   cân bằng trạm thì duyệt ở tab Chờ duyệt. Trang giữ khoá lượt cân tay (lô, con, số lượt) để đổi tab hay tải lại không lạc con.
   GET /api/batches/{code}/grade-decisions (quyết định hiện hành), lọc Draft và Hold thành hàng chờ, mỗi lần một con.
   Buổi đo: người được phân việc GradingSession duyệt, giữ lại, loại, nhập thước kẹp. Con đã bị giữ lại (QcHold):
   chỉ người được phân việc SecondReview xác nhận giữ rồi duyệt hoặc loại. Người khác bấm thì máy chủ trả 403.
   Con còn thiếu chiều dài mai thì chưa giữ lại được; hồ sơ cũ đã giữ mà thiếu số này do người được cân lô bổ sung.
   Đổi size hoặc hạng chỉ làm được với con đã duyệt nên nằm ở tab Đã xử lý. */
import { useEffect, useRef, useState } from 'react'
import { useBlocker, useParams } from 'react-router'
import { ArrowLeft, Check, ChevronLeft, ChevronRight, PauseCircle, RefreshCw, Ruler, ShieldCheck, Trash2 } from '../../shared/ui/icons'
import type {
  BatchGradingSummary, GradeDecisionResponse, GradeRuleSetResponse, GradingStandardResponse, SessionMeasurementsResponse,
} from '../../shared/api/api.gen'
import {
  OpBack, OpBtn, OpConfirm, OpEmpty, OpFacts, OpHeading, OpLoading, OpMore, OpNote, OpPanel, OpTabs, QueryView, StatusBadge, formatDateTime, label, useGet,
} from '../../shared/ui/console'
import { BatchWeighingHistory } from '../operator/devices/BatchWeighingHistory'
import { SessionView } from '../operator/sales/SessionPanel'
import { isOpenIncident } from '../../shared/harvest/IncidentList'
import { useHarvestVisit } from '../../shared/harvest/visit'
import { DecisionCard } from './DecisionCard'
import { CaliperDialog, DecisionDialog, type DialogKind } from './DecisionDialogs'
import { HandledDecisions } from './HandledDecisions'
import { HarvestVisitCard } from './HarvestVisitCard'
import { NoneLeft, type ManualRole } from './ManualGradingFlow'
import { measurementsPath } from './ManualMeasureForm'
import { progressOf, readLock, stockToWeigh, writeLock, type ManualLock } from './manualGrading'
import { QcLocationCard } from './parts'
import { WeighTab } from './WeighTab'
import { ruleSetOf, useBatchHead, useMyId, useQcTasks } from './qc'
import { LotName } from '../../shared/lots/lots'

type Tab = 'weigh' | 'waiting' | 'handled'
const ROLE_ORDER: Record<ManualRole, number> = { session: 0, second: 0, holder: 1, none: 2 }

/** Thẻ một con đang chờ kèm nút thao tác theo vai của tôi. checking: chưa biết tôi có được phân hay không. */
function WaitingCard({ decision: d, crabType, role, ruleSet, checking, blocked, underCheck, weigher, onCaliper, onManual, onCommitted, onRefused }: {
  decision: GradeDecisionResponse
  crabType?: string
  role: ManualRole
  ruleSet: GradeRuleSetResponse | undefined
  checking: boolean
  /** Buổi kiểm đang tạm dừng hoặc chưa điểm danh hôm nay: chỉ xem, chưa chốt được. */
  blocked?: boolean
  /** Con này đang chờ kết luận báo cáo cua chết hoặc hộp trống: không ai chốt được. */
  underCheck?: boolean
  /** Việc cân lô này của tôi: chưa được phân, được phân mà chưa điểm danh, hoặc đã có mặt. */
  weigher: 'none' | 'assigned' | 'arrived'
  onCaliper: () => void
  /** Mở lại đúng lượt cân tay của con này để đo lại; chỉ có khi tôi đang được cân lô này. */
  onManual?: () => void
  onCommitted: (d: GradeDecisionResponse) => void
  onRefused: () => void
}) {
  const [dialog, setDialog] = useState<DialogKind | null>(null)
  const needCaliper = d.holdReasons.includes('CaliperRequired')
  // Hồ sơ cũ: đã chuyển người thứ hai khi còn thiếu chiều dài mai. Chỉ người được cân lô bổ sung được, kể cả khi chính họ đã giữ.
  const stuck = needCaliper && d.holdReasons.includes('QcHold')
  const needConfirm = role === 'second' && d.secondConfirmedAt === null
  const measured = useGet<SessionMeasurementsResponse>(measurementsPath(d.sessionNo))
  const again = role === 'session' && onManual && measured.data?.session.procedure === 'Manual'
  const caliper = <OpBtn variant={needCaliper ? 'primary' : 'ghost'} onClick={onCaliper}><Ruler size={18} /> Nhập thước kẹp</OpBtn>

  return (
    <>
      <DecisionCard decision={d} ruleSet={ruleSet} extra={role === 'session' && !needCaliper && !blocked && !underCheck ? caliper : undefined}>
        {checking ? <OpLoading /> : underCheck ? (
          <OpNote tone="warn">Con này đang chờ kết luận ở thẻ Buổi thu hoạch phía trên nên chưa chốt được.</OpNote>
        ) : stuck ? (
          <>
            <OpNote tone="warn">
              Thiếu chiều dài mai · Cần QC buổi cân bổ sung.{' '}
              {blocked && weigher !== 'none' ? 'Buổi kiểm đang tạm dừng hoặc bạn chưa điểm danh hôm nay.'
                : weigher === 'arrived' ? 'Đo mai con này rồi ghi số, lý do giữ lại được giữ nguyên.'
                : weigher === 'assigned' ? 'Điểm danh tại trại ở tab Cân cua rồi bổ sung.'
                  : role === 'second' ? 'Chờ QC buổi cân đo xong rồi bạn xác nhận giữ.'
                    : 'Nếu chưa ai được phân cân lô này, liên hệ Admin để phân việc.'}
            </OpNote>
            <div className="qc-acts">
              {weigher === 'arrived' && !blocked && <OpBtn onClick={onCaliper}><Ruler size={18} /> Bổ sung chiều dài mai</OpBtn>}
              {role === 'second' && d.secondConfirmedAt !== null && <OpBtn variant="danger" onClick={() => setDialog('reject')}><Trash2 size={18} /> Loại bỏ</OpBtn>}
            </div>
          </>
        ) : role === 'holder' ? (
          <OpNote tone="info">Bạn đã giữ lại con này. Chờ người kiểm thứ hai.</OpNote>
        ) : role === 'none' ? (
          <OpNote tone="info">Con này không phân cho bạn.</OpNote>
        ) : blocked && role === 'session' ? (
          <OpNote tone="info">Buổi kiểm đang tạm dừng hoặc bạn chưa điểm danh hôm nay, nên chưa chốt được con này.</OpNote>
        ) : (
          <>
            {/* Lý do giữ lại đã hiện trên thẻ (DecisionCard) cho mọi con bị giữ, không lặp lại ở đây. */}
            <div className="qc-acts">
              {needConfirm ? (
                <OpBtn onClick={() => setDialog('confirm')}><ShieldCheck size={18} /> Xác nhận giữ</OpBtn>
              ) : (
                <>
                  {needCaliper && role === 'session'
                    ? caliper
                    : <OpBtn disabled={needCaliper} onClick={() => setDialog('approve')}><Check size={18} /> Duyệt</OpBtn>}
                  {role === 'session' && <OpBtn variant="ghost" disabled={needCaliper} onClick={() => setDialog('hold')}><PauseCircle size={18} /> Giữ lại</OpBtn>}
                  {again && <OpBtn variant="ghost" onClick={() => onManual()}><Ruler size={18} /> Đo lại</OpBtn>}
                  <OpBtn variant="danger" onClick={() => setDialog('reject')}><Trash2 size={18} /> Loại bỏ</OpBtn>
                </>
              )}
            </div>
            {needCaliper && role === 'session' && <OpNote tone="warn">Đo chiều dài mai trước khi chuyển cho QC thứ hai.</OpNote>}
          </>
        )}
      </DecisionCard>
      {dialog && <DecisionDialog kind={dialog} decision={d} crabType={crabType} onClose={() => setDialog(null)} onCommitted={onCommitted} onRefused={onRefused} />}
    </>
  )
}

/** Lịch sử mọi lượt cân của lô, gồm lượt huỷ và lần đo cũ; chỉ xem, tải khi mở. */
function WeighingLog({ batchCode, crabType }: { batchCode: string; crabType: string }) {
  const [shown, setShown] = useState(false)
  const [sessionNo, setSessionNo] = useState('')
  if (!shown) return <div className="qc-acts"><OpBtn variant="ghost" onClick={() => setShown(true)}>Xem lịch sử lượt cân</OpBtn></div>
  return (
    <>
      {sessionNo && <SessionView key={sessionNo} sessionNo={sessionNo} roe={crabType.includes('Roe')} crabType={crabType} readOnly onClose={() => setSessionNo('')} />}
      <BatchWeighingHistory code={batchCode} onSelect={setSessionNo} />
    </>
  )
}

export default function GradingBatchPage() {
  const { batchCode = '' } = useParams()
  // Đổi lô thì bỏ mọi trạng thái đang nhập của lô trước.
  return <BatchPage key={batchCode} batchCode={batchCode} />
}

function BatchPage({ batchCode }: { batchCode: string }) {
  const path = `/api/batches/${encodeURIComponent(batchCode)}`
  const me = useMyId()
  const tasks = useQcTasks()
  const head = useBatchHead(batchCode)
  // Trạm xử lý ảnh xong mới có đề xuất, nên tự hỏi lại để thấy đề xuất mới.
  const summary = useGet<BatchGradingSummary>(`${path}/grading`, undefined, { refetchInterval: 20_000 })
  const decisions = useGet<GradeDecisionResponse[]>(`${path}/grade-decisions`, undefined, { refetchInterval: 20_000 })
  // Lô khoá bộ quy tắc từ lúc duyệt nên có thể đang cân theo bộ đã ngừng áp dụng.
  const standards = useGet<GradingStandardResponse[]>('/api/grading/standards', { includeRetired: true }, { staleTime: 600_000 })
  const [tab, setTab] = useState<Tab | null>(null)
  const [pos, setPos] = useState(0)
  const [pinned, setPinned] = useState<string | null>(null)
  /** Đề xuất đang xem lúc mở hộp thước kẹp; giữ ở trang để bản mới tới không đóng hộp đang nhập. */
  const [measuring, setMeasuring] = useState<GradeDecisionResponse | null>(null)

  /* Luồng cân tay: con đang thao tác, các con vừa xử lý trong lần làm việc này, số đo chưa gửi. */
  const [lock, setLock] = useState<ManualLock | null>(() => readLock(me, batchCode))
  const [done, setDone] = useState<ReadonlySet<string>>(new Set())
  const [committedAt, setCommittedAt] = useState(0)
  const [dirty, setDirty] = useState(false)
  const [sending, setSending] = useState(false)
  const [leavingTo, setLeavingTo] = useState<Tab | null>(null)
  const changeLock = (next: ManualLock | null) => { setLock(next); writeLock(me, batchCode, next) }
  const lockRef = useRef(lock)
  useEffect(() => { lockRef.current = lock }, [lock])
  /** Máy chủ đã xác nhận duyệt, giữ hoặc loại một con. Chỉ bỏ khoá nếu khoá vẫn là con đó. */
  const commit = (d: GradeDecisionResponse) => {
    setDone((old) => new Set(old).add(d.crabCode))
    setCommittedAt(Date.now())
    if (lockRef.current?.crabCode === d.crabCode) changeLock(null)
  }
  const synced = summary.dataUpdatedAt >= committedAt && decisions.dataUpdatedAt >= committedAt
  const reload = () => { void summary.refetch(); void decisions.refetch() }

  useEffect(() => {
    if (!dirty) return
    const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = '' }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty])
  const blocker = useBlocker(({ currentLocation, nextLocation }) => dirty && currentLocation.pathname !== nextLocation.pathname)

  const mine = (tasks.data ?? []).filter((t) => t.batchCode === batchCode)
  const session = mine.find((t) => t.kind === 'GradingSession')
  const hasSession = !!session
  const secondReviews = new Set(mine.filter((t) => t.kind === 'SecondReview' && t.targetType === 'CrabUnit').map((t) => t.targetId))
  const roleOf = (d: GradeDecisionResponse): ManualRole => {
    if (!d.holdReasons.includes('QcHold')) return hasSession ? 'session' : 'none'
    if (d.heldBy === me) return 'holder'
    return secondReviews.has(d.crabUnitId) ? 'second' : 'none'
  }
  // Buổi thu hoạch của lô lưu nuôi; lô không lưu nuôi trả applies = false và giữ cách điểm danh cũ.
  const visit = useHarvestVisit(batchCode, hasSession)
  const v = visit.data?.applies ? visit.data : undefined
  const arrived = v ? v.arrivedToday : !!session?.arrivedAt
  // Hộp trống chờ Quản trị viên, cua chết do người nuôi báo chờ chính người kiểm: chỉ riêng các con này bị khoá.
  const underCheck = new Set((v?.incidents ?? []).filter((i) => (i.kind === 'MissingCrab' || i.kind === 'DeathReport') && isOpenIncident(i))
    .flatMap((i) => (i.crabCode ? [i.crabCode] : [])))
  const locked = !!v && !v.canMeasure
  useEffect(() => { if (locked) setDirty(false) }, [locked])
  const s = summary.data
  const p = s && progressOf(s)
  const location = mine.find((t) => t.location)?.location

  const body = (all: GradeDecisionResponse[]) => {
    const queue = all.filter((d) => d.status === 'Draft' || d.status === 'Hold')
      .sort((a, b) => ROLE_ORDER[roleOf(a)] - ROLE_ORDER[roleOf(b)] || Date.parse(a.createdAt) - Date.parse(b.createdAt))
    const handled = all.filter((d) => d.status === 'Approved' || d.status === 'Rejected')
      .sort((a, b) => Date.parse(b.decidedAt ?? b.createdAt) - Date.parse(a.decidedAt ?? a.createdAt))
    // Sau khi nhập thước kẹp, bám theo phiên bản đề xuất mới của đúng con đó; còn lại giữ vị trí trong hàng chờ.
    const pinnedIndex = pinned ? queue.findIndex((d) => d.decisionNo === pinned) : -1
    const index = pinnedIndex >= 0 ? pinnedIndex : Math.min(pos, queue.length - 1)
    const current = queue[index]
    // Lô thử trạm do người nuôi tự cân; lô bán thì người được phân cân tới khi hết cua. Chưa đọc được loại lô thì không đoán.
    const known = typeof s?.hasHolding === 'boolean'
    const stock = s && known ? stockToWeigh(s.batchStatus, s.hasHolding) : null
    // Lô lưu nuôi thanh lý sớm còn phải bấm bắt đầu thu hoạch rồi mới cân. Đang tải buổi kiểm thì chờ, để không mở tab Cân rồi giữ luôn;
    // tải xong mà không đọc được thì để máy chủ quyết.
    const notStarted = !!s && s.hasHolding && s.batchStatus === 'Liquidating' && (visit.isLoading || (!!v && !v.harvestStartedAt))
    const canWeigh = !!session && !!s && !!stock && !notStarted
    const unsure = !!session && !!s && !known
    // Được phân, còn cua chưa cân mà chưa mở được lượt mới: nói rõ lý do.
    const closed = !session || !s || !known || s.notMeasured === 0 ? null
      : !stock ? `Lô "${label('batch', s.batchStatus)}" nên không mở lượt cân mới.`
        : notStarted && !visit.isLoading ? 'Lô chưa bắt đầu thu hoạch nên chưa mở lượt cân mới.' : null
    const shown = tab ?? ((unsure || canWeigh) && (lock || (queue.length === 0 && (unsure || s!.notMeasured > 0 || !arrived))) ? 'weigh' : 'waiting')
    const go = (next: number) => { setPinned(null); setPos(next) }
    const openQueue = (decisionNo?: string) => { setPinned(decisionNo ?? null); setTab('waiting') }
    return (
      <>
        <OpTabs<Tab>
          items={[
            // Chốt con cuối thì máy chủ đóng việc cân; vẫn giữ tab đang đứng để QC thấy kết quả.
            ...(canWeigh || unsure || shown === 'weigh' ? [{ key: 'weigh' as const, label: 'Cân cua', count: s?.notMeasured }] : []),
            { key: 'waiting', label: 'Chờ duyệt', count: queue.length }, { key: 'handled', label: 'Đã xử lý', count: handled.length },
          ]}
          value={shown}
          onChange={(next) => {
            // Đang gửi thì chờ phản hồi đã, để cùng một con không bị xử lý từ hai tab.
            if (sending) return
            if (dirty && next !== shown) setLeavingTo(next)
            else setTab(next)
          }}
        />
        {shown === 'weigh' && canWeigh && (
          <WeighTab
            batch={{ batchCode, hasHolding: s.hasHolding, status: s.batchStatus }}
            task={session}
            visit={v}
            checking={visit.isLoading}
            manual={{
              summary: s, decisions: all, standards, roleOf, lock, onLock: changeLock, done, onDone: commit, synced, onDirty: setDirty, onSending: setSending, onQueue: openQueue,
              underCheck, canReportMissing: !!v?.canReportMissingCrab,
            }}
            measured={new Set(all.map((d) => d.crabCode))}
            onWeighed={reload}
            onOpen={() => setTab('weigh')}
          />
        )}
        {shown === 'weigh' && unsure && (
          <OpPanel accent>
            {summary.isFetching ? <OpLoading /> : <OpNote tone="warn">Chưa đọc được loại lô nên chưa mở được lượt cân mới.</OpNote>}
            <div className="qc-acts"><OpBtn onClick={reload}><RefreshCw size={16} /> Tải lại</OpBtn></div>
          </OpPanel>
        )}
        {shown === 'weigh' && !canWeigh && !unsure && s && (!tasks.isPending && synced && s.notMeasured > 0
          ? <OpNote tone="warn">{closed ?? 'Việc cân lô này không còn phân cho bạn.'} Còn {s.notMeasured} con chưa cân.</OpNote>
          : <NoneLeft summary={s} synced={synced && !tasks.isPending} reload={reload} onQueue={openQueue} />)}
        {shown === 'handled' && (
          <>
            <HandledDecisions decisions={handled} bySpec={s?.bySpec ?? []} crabType={s?.crabType} canEdit={!!session && (v ? v.canDecide : arrived)} />
            {s && <WeighingLog batchCode={batchCode} crabType={s.crabType} />}
          </>
        )}
        {shown === 'waiting' && !current && (
          <OpEmpty title="Không có con nào chờ duyệt">{s && s.notMeasured > 0 ? [`Còn ${s.notMeasured} con chưa cân.`, closed].filter(Boolean).join(' ') : null}</OpEmpty>
        )}
        {shown === 'waiting' && current && (
          <>
            {queue.length > 1 && (
              <div className="qc-pager">
                <OpBtn variant="ghost" disabled={index === 0} onClick={() => go(index - 1)} aria-label="Con trước"><ChevronLeft size={18} /> Trước</OpBtn>
                <span>Con {index + 1} / {queue.length}</span>
                <OpBtn variant="ghost" disabled={index >= queue.length - 1} onClick={() => go(index + 1)} aria-label="Con sau">Sau <ChevronRight size={18} /></OpBtn>
              </div>
            )}
            <WaitingCard
              key={current.decisionNo}
              decision={current}
              crabType={s?.crabType}
              role={roleOf(current)}
              ruleSet={ruleSetOf(standards.data, s?.crabType, current.ruleSetVersion)}
              checking={tasks.isPending}
              blocked={!!v && !v.canDecide}
              underCheck={underCheck.has(current.crabCode)}
              weigher={!session ? 'none' : arrived ? 'arrived' : 'assigned'}
              onCaliper={() => setMeasuring(current)}
              onRefused={reload}
              onManual={canWeigh && (v ? v.canMeasure : !!session.arrivedAt)
                ? () => { changeLock({ batchCode, crabCode: current.crabCode, sessionNo: current.sessionNo, slotCode: null }); setTab('weigh') }
                : undefined}
              onCommitted={commit}
            />
          </>
        )}
      </>
    )
  }

  return (
    <>
      <OpHeading
        crumb={<OpBack href="/qc/grading"><ArrowLeft size={16} /> Cân và phân hạng</OpBack>}
        eyebrow={s ? label('crabType', s.crabType) : undefined}
        title={<LotName code={batchCode} title={head.data?.title} bare />}
        action={s ? <StatusBadge kind="batch" value={s.batchStatus} /> : undefined}
      />
      {p && (
        <p className="qc-progress" aria-label="Tiến độ phân hạng">
          <span>Đã chốt <b>{p.decided}/{p.total}</b></span>
          <span>Chưa cân <b>{p.notMeasured}</b></span>
          <span>Chờ duyệt <b>{p.waiting}</b></span>
          {p.verifying > 0 && <span>Chờ xác minh <b>{p.verifying}</b></span>}
          {p.lost > 0 && <span>Thất thoát <b>{p.lost}</b> · Đã xử lý <b>{p.decided + p.lost}/{p.total}</b></span>}
        </p>
      )}
      {s && (
        <OpMore label="Thông tin lô">
          <OpFacts items={[
            { label: 'Đã duyệt', value: s.approved, tone: 'ok' },
            { label: 'Loại bỏ', value: s.rejected, tone: s.rejected > 0 ? 'danger' : undefined },
            { label: 'Điểm danh', value: formatDateTime(session?.arrivedAt ?? s.qcArrivedAt) || 'Chưa điểm danh' },
          ]} />
          {location && !v && <QcLocationCard location={location} kind="GradingSession" heading={false} />}
        </OpMore>
      )}
      {v && <HarvestVisitCard view={v} location={location} unsaved={dirty} />}
      {committedAt > 0 && !synced && (summary.isError || decisions.isError) && (
        <div role="alert" className="op-stack" style={{ gap: 10 }}>
          <OpNote tone="warn">Đã ghi nhận, đang tải lại danh sách. Số liệu bên dưới có thể chưa mới.</OpNote>
          <OpBtn variant="ghost" onClick={reload}><RefreshCw size={16} /> Tải lại danh sách</OpBtn>
        </div>
      )}

      {/* Đã có dữ liệu thì một lần tải lại lỗi không được gỡ thẻ đang nhập. */}
      {decisions.data ? body(decisions.data) : <QueryView query={decisions}>{() => null}</QueryView>}

      {measuring && decisions.data && (() => {
        const latest = decisions.data.find((d) => d.crabCode === measuring.crabCode)
        return (
          <CaliperDialog
            key={measuring.decisionNo}
            decision={measuring}
            latest={latest}
            onClose={() => setMeasuring(null)}
            onViewLatest={() => { reload(); setPinned(latest?.decisionNo ?? null); setMeasuring(null) }}
            onRemeasured={setPinned}
          />
        )
      })()}

      {(leavingTo || blocker.state === 'blocked') && (
        <OpConfirm
          title="Bỏ số đo chưa lưu?"
          confirmLabel="Rời đi"
          cancelLabel="Ở lại"
          variant="danger"
          onConfirm={() => { setDirty(false); if (leavingTo) { setTab(leavingTo); setLeavingTo(null) } else blocker.proceed?.() }}
          onClose={() => { setLeavingTo(null); blocker.reset?.() }}
        >
          <p>Số vừa nhập chưa gửi lên máy chủ. Rời trang thì phải nhập lại; lượt cân vẫn mở để tiếp tục.</p>
        </OpConfirm>
      )}
    </>
  )
}
