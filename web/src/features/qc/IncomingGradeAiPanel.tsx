import { useState, type ReactNode } from 'react'
import { AuthImage, Field, OpBadge, OpBtn, OpConfirm, OpFacts, OpMore, OpNote, RadioCards, StatusBadge, TextArea, errorMessage, label, useSend } from '../../shared/ui/console'
import { ConditionFormulaLink, GradingSource } from '../../shared/ui/GradingSource'
import { GradingRulesHelp } from '../public/GradingStandardPage'
import { RoeSign } from '../../shared/ui/RoeSign'
import { gradesAllowed, num, requiresRoeAssessment, ROE_ASSESSMENTS } from './qc'

export interface IncomingGradeAiAssessment {
  sessionNo: string
  crabNumber: number
  status: 'Open' | 'Expired' | 'Received' | 'Ready'
  weightG: number | null
  carapaceLengthCm: number | null
  cIndex: number | null
  proposedSize: string | null
  proposedGrade: string | null
  holdReasons: string[]
  hasWhiteImage: boolean
  hasRedImage: boolean
  roeSign?: boolean | null
  isDemo: boolean
  reviewAction: 'Approve' | 'Regrade' | 'Reject' | null
  reviewedGrade: string | null
  roeAssessment: string | null
  reviewReason: string | null
}

export interface IncomingAssessments {
  current: IncomingGradeAiAssessment | null
  reviewed: IncomingGradeAiAssessment[]
}

export interface IncomingGradeAiReview {
  assessmentSessionNo: string
  assessmentDecision: 'Approve' | 'Regrade' | 'Reject'
  manualGrade?: string
  roeAssessment?: string
  assessmentReason?: string
}

export function IntakeFacts({ assessment: a, reviewed = false }: { assessment: IncomingGradeAiAssessment | null; reviewed?: boolean }) {
  const grade = reviewed ? a?.reviewedGrade : a?.proposedGrade
  return <div className="qc-intake-facts">
    <OpFacts items={[
      { label: 'Khối lượng', value: a?.weightG == null ? '— g' : `${num(a.weightG, 1)} g` },
      { label: 'Chiều dài mai', value: a?.carapaceLengthCm == null ? '— cm' : `${num(a.carapaceLengthCm, 2)} cm` },
      { label: 'Cỡ', value: a?.proposedSize ? label('sizeCode', a.proposedSize) : '—' },
      { label: reviewed ? 'Hạng đã duyệt' : 'Hạng dự tính', value: grade ? label('gradeCode', grade)
        : reviewed && a?.reviewAction === 'Reject' ? 'Đã từ chối' : 'Chờ đánh giá', labelExtra: <GradingSource topic="grade" /> },
    ]} />
  </div>
}

function IntakeImages({ base, assessment: a, onlyRoe = false, zoom = true }: {
  base: string
  assessment: IncomingGradeAiAssessment
  onlyRoe?: boolean
  zoom?: boolean
}) {
  const path = `${base}/${encodeURIComponent(a.sessionNo)}/images`
  return <div className={onlyRoe ? 'qc-intake-roe-image' : 'qc-shots qc-intake-shots'}>
    {!onlyRoe && a.hasWhiteImage && <figure>
      <AuthImage path={`${path}/white`} alt={`Ảnh đèn trắng con ${a.crabNumber}`} zoom={zoom} />
      <figcaption>Đèn trắng · Mai cua</figcaption>
    </figure>}
    {a.hasRedImage && <figure>
      <AuthImage path={`${path}/red`} alt={`Ảnh soi gạch con ${a.crabNumber}`} zoom={zoom} />
      <figcaption>Ảnh soi gạch<GradingSource topic="roe" alignEnd /> · GradeAI <RoeSign value={a.roeSign} /></figcaption>
    </figure>}
  </div>
}

export function IncomingGradeAiPanel({ base, assessment: a, crabType, fails, isSaving, error, onReview, onCloseReview, children }: {
  base: string
  assessment: IncomingGradeAiAssessment | null
  crabType?: string
  fails: string[]
  isSaving: boolean
  error: unknown
  onReview: (value: IncomingGradeAiReview) => void
  onCloseReview: () => void
  children: ReactNode
}) {
  const [regrade, setRegrade] = useState(false)
  const [reject, setReject] = useState(false)
  const [grade, setGrade] = useState<string | null>(null)
  const [roe, setRoe] = useState<string | null>(null)
  const [rejectReason, setRejectReason] = useState('')
  const [reason, setReason] = useState('')
  const open = useSend<IncomingGradeAiAssessment, void>('post', base, { quietError: true })
  const path = a ? `${base}/${encodeURIComponent(a.sessionNo)}` : base
  const cancel = useSend<void, void>('delete', path, { quietError: true })
  const process = useSend<void, void>('post', `${path}/process`, { quietError: true })
  const busy = open.isPending || cancel.isPending || process.isPending
  const requestError = open.error ?? cancel.error ?? process.error
  const ready = a?.status === 'Ready'
  const needsReview = a?.holdReasons.some(r => ['ImageQuality', 'LowConfidence', 'CaliperRequired'].includes(r))
  const roeRequired = requiresRoeAssessment(crabType)
  const allowedGrades = gradesAllowed(null, crabType, roe)
  const chosenGrade = regrade ? grade : a?.proposedGrade
  const gradeAllowed = !!chosenGrade && allowedGrades.includes(chosenGrade)
  const approve = () => {
    if (!a || isSaving || fails.length || !gradeAllowed || (roeRequired && !roe)
      || (regrade ? !reason.trim() : needsReview)) return
    onReview({
      assessmentSessionNo: a.sessionNo, assessmentDecision: regrade ? 'Regrade' : 'Approve',
      ...(regrade && grade ? { manualGrade: grade, assessmentReason: reason.trim() } : {}),
      ...(roe ? { roeAssessment: roe } : {}),
    })
  }
  return <section className="op-stack qc-intake-gradeai" aria-label="Kết quả GradeAI">
    <IntakeFacts assessment={a} />
    <GradingRulesHelp crabType={crabType} />
    {!a || a.status === 'Expired' ? <div className="op-inline">
      <OpBtn type="button" disabled={busy} onClick={() => open.mutate()}>{busy ? 'Đang mở lượt…' : 'Mở lượt đo GradeAI'}</OpBtn>
      <small>{a ? 'Lượt cũ đã hết hạn.' : 'Mở lượt trước khi đặt cua lên trạm.'}</small>
    </div> : a.status === 'Open' ? <div className="op-stack">
      <OpNote tone="info">Đặt cua lên trạm, đóng cửa và nhấn nút vật lý để cân và chụp ảnh.</OpNote>
      <div><OpBtn type="button" variant="ghost" disabled={busy} onClick={() => cancel.mutate()}>Hủy lượt đo</OpBtn></div>
    </div> : a.status === 'Received' ? <div className="op-inline">
      <OpNote tone="info">Đã nhận ảnh. Đang tính chiều dài mai và đề xuất hạng.</OpNote>
      <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => process.mutate()}>Tính lại đề xuất</OpBtn>
      <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => cancel.mutate()}>Hủy lượt đo</OpBtn>
    </div> : null}
    {requestError != null && <OpNote tone="danger">{errorMessage(requestError)}</OpNote>}
    {a && ready && <>
      <div className="op-inline qc-intake-meta">
        {a.cIndex !== null && <span>Chỉ số C <b>{num(a.cIndex, 4)} g/cm³</b> · <ConditionFormulaLink /></span>}
        {a.isDemo && <OpBadge tone="info">Dữ liệu demo</OpBadge>}
        {a.holdReasons.map(code => <StatusBadge key={code} kind="holdReason" value={code} />)}
      </div>
      <IntakeImages base={base} assessment={a} />
    </>}
    {a && ready && <div className="op-stack">
      <div role="group" aria-label="Mức gạch">
        <span className="op-label">QC đánh giá gạch {roeRequired ? '(bắt buộc)' : '(tùy chọn)'}<GradingSource topic="roe" /></span>
        <RadioCards<string> value={roe} onChange={setRoe} options={[...ROE_ASSESSMENTS]} />
      </div>
      {regrade && <>
        <div role="group" aria-label="Hạng thủ công">
          <span className="op-label">QC chọn hạng</span>
          <RadioCards<string> value={gradeAllowed ? grade : null} onChange={setGrade}
            options={allowedGrades.map(value => ({ value, label: label('gradeCode', value) }))} />
        </div>
        <Field label="Lý do đổi hạng" required>
          <TextArea rows={2} maxLength={300} value={reason} onChange={e => setReason(e.target.value)} />
        </Field>
      </>}
      {!gradeAllowed && chosenGrade && <small role="status">Chọn lại hạng phù hợp với mức gạch QC vừa đánh giá.</small>}
    </div>}
    {children}
    {a && ready && <>
      {error != null && !reject && <OpNote tone="danger">{errorMessage(error)}</OpNote>}
      <div className="qc-acts">
        <OpBtn type="button" disabled={isSaving || fails.length > 0 || !gradeAllowed || (roeRequired && !roe)
          || (regrade ? !reason.trim() : needsReview)} onClick={approve}>{regrade ? 'Lưu hạng và gạch' : 'Duyệt hạng và gạch'}</OpBtn>
        <OpBtn type="button" variant="ghost" disabled={isSaving || fails.length > 0} onClick={() => {
          onCloseReview(); setRegrade(!regrade); setGrade(a.proposedGrade); setReason('')
        }}>{regrade ? 'Hủy đổi hạng' : 'Phân hạng lại'}</OpBtn>
        <OpBtn type="button" variant="danger" disabled={isSaving} onClick={() => {
          onCloseReview(); setReject(true); setRejectReason(fails.join(', '))
        }}>Từ chối</OpBtn>
      </div>
      {fails.length > 0 && <small>Điều kiện chưa đạt · {fails.join(', ')}</small>}
    </>}
    {a && reject && <OpConfirm title="Từ chối con cua" sub={`Con thứ ${a.crabNumber}`} variant="danger" confirmLabel="Ghi từ chối"
      disabled={!rejectReason.trim()} pending={isSaving} error={error}
      onClose={() => { setReject(false); onCloseReview() }}
      onConfirm={() => onReview({ assessmentSessionNo: a.sessionNo, assessmentDecision: 'Reject', assessmentReason: rejectReason.trim() })}>
      <Field label="Lý do" required>
        <TextArea rows={2} maxLength={300} value={rejectReason} onChange={e => setRejectReason(e.target.value)} />
      </Field>
    </OpConfirm>}
  </section>
}

export function IncomingGradeAiHistory({ base, reviewed }: { base: string; reviewed: IncomingGradeAiAssessment[] }) {
  if (reviewed.length === 0) return null
  return <OpMore label="Kết quả GradeAI đã lưu" count={reviewed.length}>
    {reviewed.map(a => <OpMore key={a.sessionNo} label={`Con thứ ${a.crabNumber} · ${a.reviewAction === 'Reject'
      ? 'Đã từ chối' : label('gradeCode', a.reviewedGrade ?? '')}`} defaultOpen={a.sessionNo === reviewed[0].sessionNo}>
      <IntakeFacts assessment={a} reviewed />
      {a.roeAssessment && <p className="qc-formula">QC đánh giá gạch · {label('roeAssessment', a.roeAssessment)}</p>}
      {a.reviewReason && <p className="qc-formula">{a.reviewReason}</p>}
      {a.hasRedImage && <IntakeImages base={base} assessment={a} onlyRoe />}
    </OpMore>)}
  </OpMore>
}
