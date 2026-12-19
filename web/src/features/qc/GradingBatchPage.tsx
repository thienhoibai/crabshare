/* /qc/grading/:batchCode — Cân và duyệt phân hạng của một Lô (BR-155…157, BR-017).
   Người được phân việc GradingSession điểm danh rồi cân từng con ở tab Cân cua, sau đó duyệt ở tab Chờ duyệt.
   GET /api/batches/{code}/grade-decisions (quyết định hiện hành), lọc Draft và Hold thành hàng chờ, mỗi lần một con.
   Buổi đo: người được phân việc GradingSession duyệt, giữ lại, loại, nhập thước kẹp. Con đã bị giữ lại (QcHold):
   chỉ người được phân việc SecondReview xác nhận giữ rồi duyệt hoặc loại. Người khác bấm thì máy chủ trả 403.
   Đổi size hoặc hạng chỉ làm được với con đã duyệt nên nằm ở tab Đã xử lý. */
import { useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, Check, ChevronLeft, ChevronRight, PauseCircle, Ruler, ShieldCheck, Trash2 } from '../../shared/ui/icons'
import type { BatchGradingSummary, GradeDecisionResponse, GradeRuleSetResponse, GradingStandardResponse } from '../../shared/api/api.gen'
import {
  OpBack, OpBtn, OpEmpty, OpFacts, OpHeading, OpLoading, OpMore, OpNote, OpTabs, QueryView, StatusBadge, label, useGet,
} from '../../shared/ui/console'
import { DecisionCard } from './DecisionCard'
import { DecisionDialog, type DialogKind } from './DecisionDialogs'
import { HandledDecisions } from './HandledDecisions'
import { QcLocationCard } from './parts'
import { WeighTab } from './WeighTab'
import { ruleSetOf, useBatchHead, useMyId, useQcTasks } from './qc'

/** Vai của tôi với một quyết định đang chờ. */
type Role = 'session' | 'second' | 'holder' | 'none'
const ROLE_ORDER: Record<Role, number> = { session: 0, second: 0, holder: 1, none: 2 }

/** Thẻ một con đang chờ kèm nút thao tác theo vai của tôi. checking: chưa biết tôi có được phân hay không. */
function WaitingCard({ decision: d, crabType, role, ruleSet, checking, onRemeasured }: {
  decision: GradeDecisionResponse
  crabType?: string
  role: Role
  ruleSet: GradeRuleSetResponse | undefined
  checking: boolean
  onRemeasured: (decisionNo: string | null) => void
}) {
  const [dialog, setDialog] = useState<DialogKind | null>(null)
  const needCaliper = d.holdReasons.includes('CaliperRequired')
  const needConfirm = role === 'second' && d.secondConfirmedAt === null
  const caliper = <OpBtn variant={needCaliper ? 'primary' : 'ghost'} onClick={() => setDialog('caliper')}><Ruler size={18} /> Nhập thước kẹp</OpBtn>

  return (
    <>
      <DecisionCard decision={d} ruleSet={ruleSet} extra={role === 'session' && !needCaliper ? caliper : undefined}>
        {checking ? <OpLoading /> : role === 'holder' ? (
          <OpNote tone="info">Bạn đã giữ lại con này. Chờ người kiểm thứ hai.</OpNote>
        ) : role === 'none' ? (
          <OpNote tone="info">Con này không phân cho bạn.</OpNote>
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
                  {role === 'session' && <OpBtn variant="ghost" onClick={() => setDialog('hold')}><PauseCircle size={18} /> Giữ lại</OpBtn>}
                  <OpBtn variant="danger" onClick={() => setDialog('reject')}><Trash2 size={18} /> Loại bỏ</OpBtn>
                </>
              )}
            </div>
          </>
        )}
      </DecisionCard>
      {dialog && <DecisionDialog kind={dialog} decision={d} crabType={crabType} onClose={() => setDialog(null)} onRemeasured={onRemeasured} />}
    </>
  )
}

export default function GradingBatchPage() {
  const { batchCode = '' } = useParams()
  const path = `/api/batches/${encodeURIComponent(batchCode)}`
  const me = useMyId()
  const tasks = useQcTasks()
  const head = useBatchHead(batchCode)
  // Trạm xử lý ảnh xong mới có đề xuất, nên tự hỏi lại để thấy đề xuất mới.
  const summary = useGet<BatchGradingSummary>(`${path}/grading`, undefined, { refetchInterval: 20_000 })
  const decisions = useGet<GradeDecisionResponse[]>(`${path}/grade-decisions`, undefined, { refetchInterval: 20_000 })
  const standards = useGet<GradingStandardResponse[]>('/api/grading/standards', undefined, { staleTime: 600_000 })
  const [tab, setTab] = useState<'weigh' | 'waiting' | 'handled' | null>(null)
  const [pos, setPos] = useState(0)
  const [pinned, setPinned] = useState<string | null>(null)

  const mine = (tasks.data ?? []).filter((t) => t.batchCode === batchCode)
  const session = mine.find((t) => t.kind === 'GradingSession')
  const hasSession = !!session
  const secondReviews = new Set(mine.filter((t) => t.kind === 'SecondReview' && t.targetType === 'CrabUnit').map((t) => t.targetId))
  const roleOf = (d: GradeDecisionResponse): Role => {
    if (!d.holdReasons.includes('QcHold')) return hasSession ? 'session' : 'none'
    if (d.heldBy === me) return 'holder'
    return secondReviews.has(d.crabUnitId) ? 'second' : 'none'
  }
  const s = summary.data
  const location = mine.find((t) => t.location)?.location

  return (
    <>
      <OpHeading
        crumb={<OpBack href="/qc/grading"><ArrowLeft size={16} /> Cân và phân hạng</OpBack>}
        eyebrow={`Lô ${batchCode}${s ? ` · ${label('crabType', s.crabType)}` : ''}`}
        title={head.data?.title ?? batchCode}
        action={s ? <StatusBadge kind="batch" value={s.batchStatus} /> : undefined}
      />
      {s && (
        <OpFacts items={[
          { label: 'Chờ duyệt', value: s.draft + s.hold, tone: s.draft + s.hold > 0 ? 'warn' : undefined },
          { label: 'Chưa đo', value: s.notMeasured },
          { label: 'Đã duyệt', value: s.approved, tone: 'ok' },
          { label: 'Loại bỏ', value: s.rejected, tone: s.rejected > 0 ? 'danger' : undefined },
        ]} />
      )}
      {location && (
        <OpMore label="Địa điểm & liên hệ trại">
          <QcLocationCard location={location} kind="GradingSession" heading={false} />
        </OpMore>
      )}

      <QueryView query={decisions}>
        {(all) => {
          const queue = all.filter((d) => d.status === 'Draft' || d.status === 'Hold')
            .sort((a, b) => ROLE_ORDER[roleOf(a)] - ROLE_ORDER[roleOf(b)] || Date.parse(a.createdAt) - Date.parse(b.createdAt))
          const handled = all.filter((d) => d.status === 'Approved' || d.status === 'Rejected')
            .sort((a, b) => Date.parse(b.decidedAt ?? b.createdAt) - Date.parse(a.decidedAt ?? a.createdAt))
          // Sau khi nhập thước kẹp, bám theo phiên bản đề xuất mới của đúng con đó; còn lại giữ vị trí trong hàng chờ.
          const pinnedIndex = pinned ? queue.findIndex((d) => d.decisionNo === pinned) : -1
          const index = pinnedIndex >= 0 ? pinnedIndex : Math.min(pos, queue.length - 1)
          const current = queue[index]
          // Lô thử trạm do người nuôi tự cân; lô bán thì người được phân cân tới khi hết cua.
          const canWeigh = !!session && !!s && (s.batchStatus === 'Harvesting' || s.batchStatus === 'Sourcing' || s.batchStatus === 'Selling')
          const shown = tab ?? (canWeigh && queue.length === 0 && (s.notMeasured > 0 || !session.arrivedAt) ? 'weigh' : 'waiting')
          const go = (next: number) => { setPinned(null); setPos(next) }
          return (
            <>
              <OpTabs
                items={[...(canWeigh ? [{ key: 'weigh' as const, label: 'Cân cua', count: s.notMeasured }] : []), { key: 'waiting', label: 'Chờ duyệt', count: queue.length }, { key: 'handled', label: 'Đã xử lý', count: handled.length }]}
                value={shown}
                onChange={setTab}
              />
              {shown === 'weigh' && canWeigh && (
                <WeighTab
                  batch={{ batchCode, hasHolding: s.batchStatus === 'Harvesting' }}
                  task={session}
                  summary={s}
                  measured={new Set(all.map((d) => d.crabCode))}
                  onWeighed={() => { void summary.refetch(); void decisions.refetch() }}
                  onOpen={() => setTab('weigh')}
                />
              )}
              {shown === 'handled' && <HandledDecisions decisions={handled} bySpec={s?.bySpec ?? []} crabType={s?.crabType} />}
              {shown === 'waiting' && !current && (
                <OpEmpty title="Không có con nào chờ duyệt">{s && s.notMeasured > 0 ? `Còn ${s.notMeasured} con chưa cân.` : null}</OpEmpty>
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
                    onRemeasured={setPinned}
                  />
                </>
              )}
            </>
          )
        }}
      </QueryView>
    </>
  )
}
