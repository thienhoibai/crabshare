/* Phần duyệt hạng cuối dùng chung cho hộp thoại Duyệt (tab Chờ duyệt) và thẻ cân tay: trường nhập, điều kiện hợp lệ, payload và lời gọi
   POST /api/grade-decisions/{no}/approve. Hạng cuối chỉ bằng hoặc thấp hơn đề xuất; hạ hạng phải có lý do. Size theo cân, không đổi ở bước này. */
import { useState } from 'react'
import type { ApproveDecisionRequest, GradeDecisionResponse, SessionMeasurementsResponse } from '../../shared/api/api.gen'
import { AuthImage, Field, OpMore, OpNote, RadioCards, Select, TextArea, label, useGet } from '../../shared/ui/console'
import { GradingSource } from '../../shared/ui/GradingSource'
import { RoeSign } from '../../shared/ui/RoeSign'
import { belowReason } from '../../shared/harvest/quality'
import { useDecisionSend } from './decisionSend'
import { Group } from './parts'
import { ROE_ASSESSMENTS, gradesAllowed, isSubstandard, requiresRoeAssessment, showsRoeAssessment } from './qc'
import { shortCode } from '../../shared/lib/shortCode'

function RoeReferenceGuide() {
  return (
    <OpMore label="Tiêu chí tham chiếu gạch cua (Fishes 2026 & Animals 2026)">
      <div className="op-stack" style={{ gap: 6, fontSize: 13 }}>
        <p style={{ margin: 0 }}>
          Tham chiếu thang phát triển buồng trứng cua bùn cái <i>Scylla paramamosain</i> theo Huang và cs. (<i>Fishes</i> 2026,
          10.3390/fishes11070388; <i>Animals</i> 2026, 10.3390/ani16223674):
        </p>
        <ul style={{ margin: 0, paddingLeft: 18 }}>
          <li><b>Không có gạch (Gđ I–II):</b> Buồng trứng chưa phát triển, không thấy vùng gạch rõ dưới đèn soi → không có gạch, Chưa đạt.</li>
          <li><b>Gạch ít (Gđ III–IV):</b> Đang phát triển, vùng gạch hẹp/mờ (chưa thành thục thương mại) → tính là không có gạch, Chưa đạt.</li>
          <li><b>Gạch nhiều / Đầy gạch (Gđ V):</b> Thành thục, mảng gạch rộng, đặc, tương phản cao, dải viền hẹp → có gạch, Đạt.</li>
        </ul>
        <p className="rd-muted" style={{ margin: 0 }}>
          Ảnh soi một vùng có thể gợi ý dấu hiệu gạch tại vùng đó. QC kiểm cảm quan trước khi xác nhận mức gạch của cả con.
        </p>
      </div>
    </OpMore>
  )
}

export function useApproveForm({ decision: d, crabType, success, onCommitted, onRefused }: {
  decision: GradeDecisionResponse
  crabType?: string
  success: (res: GradeDecisionResponse) => string
  onCommitted: (res: GradeDecisionResponse) => void
  onRefused?: () => void
}) {
  const roeRequired = requiresRoeAssessment(crabType)
  const sessionPath = `/api/measurement-sessions/${encodeURIComponent(d.sessionNo)}`
  const measured = useGet<SessionMeasurementsResponse>(`${sessionPath}/measurements`)
  const hasRoeImage = !!measured.data?.session.hasRedImage
  const [roe, setRoe] = useState<string | null>(null)
  const [grade, setGrade] = useState<string | null>(d.proposedGrade)
  const [sensory, setSensory] = useState('')
  const [reason, setReason] = useState('')
  const allowed = gradesAllowed(d.proposedGrade, crabType, roe)
  const lowered = d.proposedGrade !== null && grade !== null && grade !== d.proposedGrade

  const changeRoe = (next: string) => {
    setRoe(next)
    const nextAllowed = gradesAllowed(d.proposedGrade, crabType, next)
    // Hạng đang chọn không còn hợp lệ thì hạ theo mức gạch. Chưa chọn hạng thì để QC tự chọn, không gán sẵn.
    if (grade && !nextAllowed.includes(grade)) setGrade(nextAllowed[0] ?? null)
  }

  const send = useDecisionSend<ApproveDecisionRequest>(d, 'approve', { success, onCommitted, onRefused })
  const ready = !d.holdReasons.includes('CaliperRequired') && !!grade && allowed.includes(grade) && (!roeRequired || !!roe) && (!lowered || !!reason.trim())
  const submit = () => {
    if (!ready || send.locked) return
    send.run({ finalGrade: grade, ...(roe ? { roeAssessment: roe } : {}), sensoryNote: sensory.trim() || null, reason: reason.trim() || null })
  }

  return {
    decision: d, sessionPath, roeRequired, roeProminent: showsRoeAssessment(crabType) || hasRoeImage, hasRoeImage, roeSign: measured.data?.session.roeSign,
    roe, changeRoe, grade, setGrade, sensory, setSensory, reason, setReason, allowed, lowered, ready, submit, send,
  }
}

/** compact: hạng cuối là một ô chọn cạnh đề xuất (thẻ cân tay); mặc định là hai thẻ chọn như hộp thoại. */
export function ApproveFields({ form: f, compact = false }: { form: ReturnType<typeof useApproveForm>; compact?: boolean }) {
  const d = f.decision
  const roeField = (
    <Group title="Phán quyết gạch cua (QC)" required={f.roeRequired} source={<GradingSource topic="roe" />}>
      {f.hasRoeImage && <RoeSign value={f.roeSign} />}
      {f.hasRoeImage && <AuthImage path={`${f.sessionPath}/images/red`} alt={`Ảnh soi gạch của ${shortCode(d.crabCode)}`} zoom={false} />}
      <RadioCards<string>
        value={f.roe}
        onChange={f.changeRoe}
        options={ROE_ASSESSMENTS.map((o) => ({ value: o.value, label: o.label, hint: o.hint }))}
      />
    </Group>
  )
  const why = d.proposedGrade === 'BELOW' ? belowReason(d) : null

  return (
    <>
      {f.roeProminent && roeField}
      {compact ? (
        <div className="qc-verdict">
          <div className="op-field">
            <span className="op-label">Đề xuất</span>
            <b>{d.proposedGrade ? label('gradeCode', d.proposedGrade) : 'Chưa có hạng'}</b>
          </div>
          <Field name="finalGrade" label="Hạng QC">
            <Select value={f.grade ?? ''} onChange={(e) => f.setGrade(e.target.value || null)}>
              {f.grade === null && <option value="">Chọn hạng…</option>}
              {f.allowed.map((g) => <option key={g} value={g}>{label('gradeCode', g)}</option>)}
            </Select>
          </Field>
        </div>
      ) : (
        <Group title="Hạng cuối" source={<GradingSource topic="grade" passMark={d.cPassMark} />}>
          <RadioCards<string>
            value={f.grade}
            onChange={f.setGrade}
            options={f.allowed.map((g) => ({
              value: g,
              label: label('gradeCode', g),
              hint: g === d.proposedGrade ? `Hệ thống đề xuất${g === 'BELOW' && why ? `: ${why}` : ''}` : undefined,
            }))}
          />
        </Group>
      )}
      {compact && why && <p className="rd-muted">Chưa đạt vì {why}, không phải vì khoảng cân.</p>}
      {d.proposedGrade === 'BELOW' && (
        <OpNote tone="info">
          {compact
            ? 'Không nâng lên Đạt được. Nếu thấy số đo sai, bấm Đo lại.'
            : 'QC chỉ giữ hoặc hạ hạng so với số đo, không nâng lên Đạt được. Nếu thấy số đo sai, đóng hộp này và nhờ người nuôi đo lại.'}
        </OpNote>
      )}
      {f.lowered && (
        <Field name="reason" label="Lý do hạ hạng" required>
          <TextArea rows={2} maxLength={300} value={f.reason} onChange={(e) => f.setReason(e.target.value)} />
        </Field>
      )}
      {isSubstandard(d.proposedSize, f.grade) && <OpNote>Duyệt Chưa đạt: cua được ghi là dưới chuẩn. Vẫn bán được trên trang mua sỉ với giá loại 2, không tự giao cho đơn đặt trước.</OpNote>}
      {f.roeProminent && <RoeReferenceGuide />}
      <OpMore label={f.roeProminent ? 'Ghi chú cảm quan' : 'Ghi chú cảm quan và gạch (tuỳ chọn)'}>
        <div className="op-stack" style={{ gap: 10 }}>
          {!f.roeProminent && roeField}
          <TextArea rows={2} maxLength={300} aria-label="Ghi chú cảm quan" value={f.sensory} onChange={(e) => f.setSensory(e.target.value)} />
        </div>
      </OpMore>
    </>
  )
}
