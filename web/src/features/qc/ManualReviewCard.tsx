/* Vùng duyệt của đúng con vừa cân tay, thay chỗ biểu mẫu nhập số trên cùng một thẻ: đề xuất, hạng QC, căn cứ và một hành động chính.
   Lưu số đo không tự duyệt; chỉ nút Duyệt ở đây mới gửi phán quyết. Giữ lại và loại bỏ dùng lại hộp thoại của tab Chờ duyệt. */
import { useEffect, useState } from 'react'
import type { GradeDecisionResponse, GradeRuleSetResponse } from '../../shared/api/api.gen'
import { ruleSizeRange } from '../../shared/lib/weightRange'
import { fmtC } from '../../shared/harvest/quality'
import { ConditionFormulaLink, GradingSource } from '../../shared/ui/GradingSource'
import { OpBtn, OpKv, OpMore, OpNote, StatusBadge, errorMessage, formatDateTime, label } from '../../shared/ui/console'
import { Check, PauseCircle, RefreshCw, Ruler, Trash2 } from '../../shared/ui/icons'
import { ApproveFields, useApproveForm } from './ApproveForm'
import { DecisionDialog } from './DecisionDialogs'
import { SendNote } from './decisionSend'
import type { ValueKey, Values } from './manualGrading'
import { useArmed } from './parts'
import { nearHits, num } from './qc'
import { shortCode } from '../../shared/lib/shortCode'

export function ManualReviewCard({ decision: d, crabType, ruleSet, reloadRules, values, recordedAt, hasNext, onRemeasure, onCommitted, onRefused, onBusy }: {
  decision: GradeDecisionResponse
  crabType: string
  /** Bộ quy tắc khớp ruleSetVersion của quyết định; không có thì không suy ra khoảng cân. */
  ruleSet: GradeRuleSetResponse | undefined
  reloadRules: () => void
  values: Values
  recordedAt: string | null
  /** Còn con chưa cân hoặc lượt dở sau con này. */
  hasNext: boolean
  onRemeasure: (focus: ValueKey) => void
  onCommitted: (d: GradeDecisionResponse) => void
  onRefused: () => void
  onBusy: (locked: boolean, sending: boolean) => void
}) {
  const [dialog, setDialog] = useState<'hold' | 'reject' | null>(null)
  // Cú nhấn đúp vào "Xem đề xuất" không được rơi vào nút Duyệt.
  const armed = useArmed()

  const form = useApproveForm({
    decision: d, crabType, onRefused,
    success: (res) => `Đã duyệt ${shortCode(res.crabCode)} · ${num(res.weightG, 1)} g · ${label('gradeCode', res.finalGrade)}${res.boxCode ? ` · Trả cua về hộp ${res.boxCode}` : ''}`,
    onCommitted,
  })
  const { locked } = form.send
  useEffect(() => { onBusy(locked, form.send.busy); return () => onBusy(false, false) }, [locked, form.send.busy, onBusy])

  const range = ruleSizeRange(ruleSet, d.proposedSize, d.weightG)
  const needCaliper = d.holdReasons.includes('CaliperRequired')
  const near = nearHits(d, ruleSet)

  return (
    <>
      <p className="qc-measured">
        <b>{num(d.weightG, 1)} g</b>
        {values.carapaceLengthCm !== null && <span>Mai {num(values.carapaceLengthCm, 2)} cm</span>}
        <span>{range ?? 'Chưa tải được khoảng cân'}</span>
        {!range && <OpBtn type="button" sm variant="ghost" onClick={reloadRules}><RefreshCw size={14} /> Tải lại</OpBtn>}
      </p>
      {d.holdReasons.length > 0 && (
        <div className="op-inline">{d.holdReasons.map((code) => <StatusBadge key={code} kind="holdReason" value={code} />)}</div>
      )}
      {d.holdReasons.includes('WeightSuspect') && (
        <OpNote tone="danger">Khối lượng {num(d.weightG, 1)} g bất thường hoặc không khớp chiều dài mai. Cân lại con này trước khi duyệt.</OpNote>
      )}

      {needCaliper ? (
        <OpNote tone="warn">Chưa duyệt được: quy tắc của lô cần chiều dài mai đo bằng thước kẹp. Đo chiều dài mai trước khi chuyển cho QC thứ hai.</OpNote>
      ) : (
        <fieldset className="qc-fields" disabled={locked}>
          <ApproveFields form={form} compact />
          <p className="qc-check">Kiểm tra tình trạng sống và cảm quan trước khi duyệt.</p>
        </fieldset>
      )}

      <OpMore label="Chi tiết số đo và căn cứ phân hạng">
        <OpKv items={[
          { label: 'Chỉ số C', value: d.cIndex === null ? null : `${num(d.cIndex, 4)} g/cm³${d.cPassMark != null ? ` · Đạt từ ${fmtC(d.cPassMark)}` : ''}` },
          { label: 'Sát ngưỡng', value: near.map((h) => `${label('metric', h.metric)} ${num(h.bound, 4)}`).join(' · ') },
          { label: 'Chiều rộng mai', value: values.carapaceWidthCm === null ? null : `${num(values.carapaceWidthCm, 2)} cm` },
          { label: 'Dải mép khi soi đỏ', value: values.edgeBandMm === null ? null : `${num(values.edgeBandMm, 1)} mm` },
          { label: 'Theo soi đỏ', value: d.proposedSensory ? label('gradeCode', d.proposedSensory) : null },
          { label: 'Bộ quy tắc', value: `Phiên bản ${d.ruleSetVersion} · đề xuất ${d.versionNo}` },
          { label: 'Lượt đo', value: <span className="op-mono">{shortCode(d.sessionNo)}</span> },
          { label: 'Ghi số lúc', value: formatDateTime(recordedAt) },
        ].filter((i) => i.value !== null && i.value !== '')} />
        <p className="qc-formula"><ConditionFormulaLink /> <GradingSource topic="grade" passMark={d.cPassMark} /></p>
      </OpMore>

      <SendNote send={form.send} />
      {form.send.error != null && <div role="alert"><OpNote tone="danger">{errorMessage(form.send.error)}</OpNote></div>}

      <div className="qc-acts qc-acts--main">
        {needCaliper
          ? <OpBtn key="caliper" type="button" disabled={locked} onClick={() => onRemeasure('carapaceLengthCm')}><Ruler size={18} /> Nhập chiều dài mai</OpBtn>
          : (
            <OpBtn key="approve" type="button" disabled={locked || !armed || !form.ready} onClick={(e) => { if (e.detail <= 1) form.submit() }}>
              <Check size={18} /> {form.send.busy ? 'Đang gửi…' : hasNext ? 'Duyệt và cân con tiếp' : 'Duyệt con này'}
            </OpBtn>
          )}
        {!needCaliper && <OpBtn key="again" type="button" variant="ghost" disabled={locked} onClick={() => onRemeasure('weightG')}>Đo lại</OpBtn>}
      </div>
      <div className="qc-acts qc-acts--main qc-acts--second">
        <OpBtn type="button" variant="ghost" disabled={locked || needCaliper} onClick={() => setDialog('hold')}><PauseCircle size={18} /> Giữ lại kiểm thêm</OpBtn>
        <OpBtn type="button" variant="danger" disabled={locked} onClick={() => setDialog('reject')}><Trash2 size={18} /> Loại bỏ</OpBtn>
      </div>
      {dialog && <DecisionDialog kind={dialog} decision={d} crabType={crabType} onClose={() => setDialog(null)} onCommitted={onCommitted} onRefused={onRefused} />}
    </>
  )
}
