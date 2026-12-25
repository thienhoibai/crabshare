/* Mục "Thu hoạch và phân hạng" của một Lô: người nuôi bấm bắt đầu thu hoạch, bắt cua và xem kết quả.
   Nhân viên kiểm phẩm được phân tới trại cân từng con và duyệt hạng ở cổng của họ (BR-150, BR-151, BR-155…157). */
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { Sprout } from '../../../../shared/ui/icons'
import type { BatchGradingSummary, GradeDecisionResponse } from '../../../../shared/api/api.gen'
import {
  OpBadge, OpBtn, OpEmpty, OpFacts, OpMore, OpNote, OpPanel, OpTable, OpTabs, QueryView, StatusBadge, label, useGet,
} from '../../../../shared/ui/console'
import { SessionView } from '../../sales/SessionPanel'
import { enc, fmtNum } from '../../sales/common'
import '../../sales/sales.css'
import { HarvestSchedulePanel, StartHarvestDialog, useHarvestWindow } from './HarvestSchedule'
import { HarvestVisitPanel } from './HarvestVisitPanel'
import { useHarvestVisit } from '../../../../shared/harvest/visit'
import type { BatchTabProps } from '../types'
import { useSizeName, useSpecName } from '../../../../shared/api/useSizeName'
import { qualityText, qualityWithReason } from '../../../../shared/harvest/quality'
import { stockToWeigh } from '../../../qc/manualGrading'
import { shortCode } from '../../../../shared/lib/shortCode'

/** Người nuôi cần biết kiểm phẩm đã được phân và đã tới chưa, để chuẩn bị bắt cua. */
const WEIGHER_NOTE: Record<string, string> = {
  Unassigned: 'Chưa có nhân viên kiểm phẩm nào được phân cho lô. Báo Admin phân công; chưa cân được con nào trước đó.',
  Assigned: 'Đã phân nhân viên kiểm phẩm. Khi họ tới trại và điểm danh, bạn bắt cua đưa tới trạm để họ cân.',
  OnSite: 'Nhân viên kiểm phẩm đã có mặt tại trại và đang cân. Bạn bắt cua đưa tới trạm, kết quả hiện ở dưới.',
}

type Filter = '' | 'Draft' | 'Hold' | 'Approved' | 'Rejected'

export default function HarvestTab({ code, batch }: BatchTabProps) {
  const base = `/api/batches/${enc(code)}`
  const sizeName = useSizeName(batch.crabType)
  const { specName } = useSpecName()
  const [params, setParams] = useSearchParams()
  const sessionNo = params.get('luot')
  const [filter, setFilter] = useState<Filter>('')
  const [starting, setStarting] = useState(false)

  const summary = useGet<BatchGradingSummary>(`${base}/grading`, undefined, { refetchInterval: 20_000 })
  const decisions = useGet<GradeDecisionResponse[]>(`${base}/grade-decisions`, undefined, { refetchInterval: 20_000 })
  const visit = useHarvestVisit(code, batch.hasHolding)
  const v = visit.data?.applies ? visit.data : undefined
  const inProduction = batch.hasHolding && batch.status === 'InProduction'
  const liquidating = batch.hasHolding && batch.status === 'Liquidating'
  // Lô thanh lý sớm còn lưu nuôi mà buổi kiểm cho biết chưa bắt đầu thu hoạch: vẫn phải bắt đầu rồi mới cân.
  const notStarted = liquidating && !!v && !v.harvestStartedAt
  const canStart = inProduction || notStarted
  const harvestWindow = useHarvestWindow(code, inProduction)
  // Lô có lưu nuôi cân khi thu hoạch; Lô không lưu nuôi cân ngay sau khi nhận cua; Lô thanh lý sớm cân tiếp cua còn lại (BR-151).
  const weighing = stockToWeigh(batch.status, batch.hasHolding) !== null && !notStarted
  const roe = batch.crabType.includes('Roe')
  const openSession = (no: string | null) => setParams(no ? { luot: no } : {}, { replace: true })

  return (
    <QueryView query={decisions}>
      {(all) => {
        const shown = filter ? all.filter((d) => d.status === filter) : all
        const count = (status: string) => all.filter((d) => d.status === status).length
        const g = summary.data
        return (
          <>
            {canStart && (harvestWindow.data ? (
              <HarvestSchedulePanel code={code} window={harvestWindow.data}
                action={(
                  <OpBtn disabled={harvestWindow.data.tooEarly || !!v && !v.canStartHarvest} onClick={() => setStarting(true)}>
                    <Sprout size={17} /> Bắt đầu thu hoạch
                  </OpBtn>
                )}>
                {v && <HarvestVisitPanel view={v} />}
              </HarvestSchedulePanel>
            ) : (
              <OpPanel accent title="Thu hoạch">
                <div>
                  <OpBtn disabled={!!v && !v.canStartHarvest} onClick={() => setStarting(true)}><Sprout size={17} /> Bắt đầu thu hoạch</OpBtn>
                </div>
                {v && <HarvestVisitPanel view={v} />}
              </OpPanel>
            ))}
            {!canStart && v && (weighing || v.incidents.length > 0) && (
              <OpPanel title="Buổi kiểm thu hoạch"><HarvestVisitPanel view={v} /></OpPanel>
            )}

            {weighing && g && g.received > 0 && g.notMeasured + g.draft + g.hold > 0 && WEIGHER_NOTE[g.qcStage ?? ''] && (
              <OpNote tone={g.qcStage === 'Unassigned' ? 'warn' : 'info'}>{WEIGHER_NOTE[g.qcStage ?? '']}</OpNote>
            )}

            {sessionNo && <SessionView readOnly key={sessionNo} sessionNo={sessionNo} roe={roe} crabType={batch.crabType} onClose={() => openSession(null)} />}

            {g && g.received > 0 && (
              <OpFacts items={[
                { label: 'Chờ cân', value: g.notMeasured, tone: g.notMeasured ? 'warn' : undefined },
                { label: 'Chờ kiểm phẩm duyệt', value: g.draft + g.hold, tone: g.draft + g.hold ? 'info' : undefined },
                { label: 'Đã duyệt hạng', value: g.approved, tone: 'ok' },
                { label: 'Loại bỏ', value: g.rejected, tone: g.rejected ? 'danger' : undefined },
                ...(g.verifying ? [{ label: 'Chờ xác minh', value: g.verifying, tone: 'warn' as const }] : []),
                ...(g.lost ? [{ label: 'Thất thoát', value: g.lost, tone: 'danger' as const }] : []),
              ]} />
            )}

            {all.length === 0 && !canStart && <OpEmpty title="Lô chưa có con cua nào được đo" />}

            {all.length > 0 && (
              <OpPanel title="Kết quả từng con" subtitle="Nhân viên kiểm phẩm cân và duyệt hạng từng con. Bấm một dòng để xem số đo và ảnh.">
                <OpTabs<Filter>
                  items={[
                    { key: '', label: 'Tất cả', count: all.length },
                    { key: 'Draft', label: 'Chờ duyệt', count: count('Draft') },
                    { key: 'Hold', label: 'Giữ lại', count: count('Hold') },
                    { key: 'Approved', label: 'Đã duyệt', count: count('Approved') },
                    { key: 'Rejected', label: 'Loại bỏ', count: count('Rejected') },
                  ]}
                  value={filter}
                  onChange={setFilter}
                  label="Lọc kết quả"
                />
                <OpTable
                  rows={shown}
                  rowKey={(d) => d.decisionNo}
                  empty="Không có con nào ở trạng thái này"
                  onRowClick={(d) => openSession(d.sessionNo)}
                  columns={[
                    { key: 'crab', header: 'Mã cua', cell: (d) => <><b className="op-mono">{shortCode(d.crabCode)}</b><span className="os-sub">{d.weightG === null ? '' : `${fmtNum(d.weightG)} g`}{d.carapaceLengthCm === null ? '' : ` · mai ${fmtNum(d.carapaceLengthCm)} cm`}</span></> },
                    {
                      key: 'proposed', header: 'Đề xuất', cell: (d) => (
                        <>
                          {d.proposedSize ? sizeName(d.proposedSize) : '—'}
                          {d.proposedGrade && <span className="os-sub">{qualityWithReason(d, d.proposedGrade)}</span>}
                          {d.holdReasons.length > 0 && <span className="os-sub">{d.holdReasons.map((r) => label('holdReason', r)).join(', ')}</span>}
                        </>
                      ),
                    },
                    {
                      key: 'final', header: 'Hạng cuối', cell: (d) => (d.finalGrade
                        ? <><b>{sizeName(d.finalSize)}</b><span className="os-sub">{qualityText(d, d.finalGrade)}</span></>
                        : '—'),
                    },
                    { key: 'status', header: 'Trạng thái', cell: (d) => <><StatusBadge kind="grade" value={d.status} />{d.reason && <span className="os-sub">{d.reason}</span>}</> },
                  ]}
                />
                {g && g.bySpec.length > 0 && (
                  <OpMore label="Đã duyệt theo quy cách" count={g.bySpec.length}>
                    <OpTable
                      rows={g.bySpec}
                      rowKey={(s) => `${s.specCode}-${s.size}-${s.grade}`}
                      columns={[
                        { key: 'spec', header: 'Quy cách', cell: (s) => (s.specCode === 'SUBSTANDARD' ? <OpBadge tone="warn">{s.grade === 'BELOW' ? 'Loại 2' : 'Ngoài cỡ'}</OpBadge> : specName(s.specCode)) },
                        { key: 'size', header: 'Khoảng cân', cell: (s) => sizeName(s.size) || '—' },
                        { key: 'grade', header: 'Chất lượng', cell: (s) => (s.grade ? label('gradeCode', s.grade) : '—') },
                        { key: 'count', header: 'Số con', num: true, cell: (s) => <b>{s.count}</b> },
                      ]}
                    />
                  </OpMore>
                )}
              </OpPanel>
            )}

            {starting && <StartHarvestDialog code={code} window={harvestWindow.data} liquidating={liquidating} onClose={() => setStarting(false)} />}
          </>
        )
      }}
    </QueryView>
  )
}
