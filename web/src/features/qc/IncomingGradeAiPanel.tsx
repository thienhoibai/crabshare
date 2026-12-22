import { RoeSign } from '../../shared/ui/RoeSign'
import { AuthImage, OpFacts, OpMore, label } from '../../shared/ui/console'
import { useSizeName } from '../../shared/api/useSizeName'
import { GradingSource } from '../../shared/ui/GradingSource'
import { num } from './qc'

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

export function IntakeFacts({ assessment: a, reviewed = false, crabType }: { assessment: IncomingGradeAiAssessment | null; reviewed?: boolean; crabType?: string }) {
  const sizeName = useSizeName(crabType)
  const grade = reviewed ? a?.reviewedGrade : a?.proposedGrade
  return <div className="qc-intake-facts">
    <OpFacts items={[
      { label: 'Khối lượng', value: a?.weightG == null ? '— g' : `${num(a.weightG, 1)} g` },
      { label: 'Chiều dài mai', value: a?.carapaceLengthCm == null ? '— cm' : `${num(a.carapaceLengthCm, 2)} cm` },
      { label: 'Khoảng cân', value: sizeName(a?.proposedSize) || '—' },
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

export function IncomingGradeAiHistory({ base, reviewed, crabType }: { base: string; reviewed: IncomingGradeAiAssessment[]; crabType?: string }) {
  if (reviewed.length === 0) return null
  return <OpMore label="Kết quả GradeAI đã lưu" count={reviewed.length}>
    {reviewed.map(a => <OpMore key={a.sessionNo} label={`Con thứ ${a.crabNumber} · ${a.reviewAction === 'Reject'
      ? 'Đã từ chối' : label('gradeCode', a.reviewedGrade ?? '')}`} defaultOpen={a.sessionNo === reviewed[0].sessionNo}>
      <IntakeFacts assessment={a} reviewed crabType={crabType} />
      {a.roeAssessment && <p className="qc-formula">QC đánh giá gạch · {label('roeAssessment', a.roeAssessment)}</p>}
      {a.reviewReason && <p className="qc-formula">{a.reviewReason}</p>}
      {a.hasRedImage && <IntakeImages base={base} assessment={a} onlyRoe />}
    </OpMore>)}
  </OpMore>
}
