import { GradingRulesHelp } from '../../public/GradingStandardPage'
import type { SessionMeasurementsResponse, SessionResponse } from '../../../shared/api/api.gen'
import { formatDateTime, label } from '../../../shared/ui/console'
import { ConditionFormulaLink, GradingSource } from '../../../shared/ui/GradingSource'
import { StationResultEvidence } from './StationResultEvidence'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

const gradeName = (value: string | null) => value == null ? 'Chưa có' :
  ({ SPECIAL: 'Đạt', G1: 'Đạt', BELOW: 'Chưa đạt', OUT: 'Ngoài quy cách' }[value] ?? value)
const number = (value: number | null | undefined, digits = 2) =>
  value == null ? '—' : value.toLocaleString('vi-VN', { maximumFractionDigits: digits })

export function StationGrading({ crabType, session, activeOpen, data, error, onRetry, onDetails, inPopup = false }: {
  crabType?: string
  session?: SessionResponse
  activeOpen?: SessionResponse
  data?: SessionMeasurementsResponse
  error: boolean
  onRetry: () => void
  onDetails: () => void
  inPopup?: boolean
}) {
  // Keep every result tied to its saved session, including during query changes.
  const saved = data?.session.sessionNo === session?.sessionNo && data?.session.crabCode === session?.crabCode
    && data?.session.batchCode === session?.batchCode ? data : undefined
  const candidate = saved?.decision
  const decision = candidate?.sessionNo === session?.sessionNo && candidate?.crabCode === session?.crabCode
    && candidate?.batchCode === session?.batchCode ? candidate : undefined
  const previous = activeOpen && activeOpen.sessionNo !== session?.sessionNo
  const approved = decision?.status === 'Approved' && decision.isCurrent
  const held = !!decision && (decision.status === 'Hold' || decision.holdReasons.length > 0)
  const state = !session ? 'Chờ lượt đo' : error ? 'Không tải được kết quả' : !saved ? 'Đang tải kết quả' :
    !decision ? 'Chưa có đề xuất' : !decision.isCurrent ? 'Kết quả lịch sử' : approved ? 'QC đã duyệt' :
    decision.status === 'Rejected' ? 'QC đã loại' : held ? 'Cần kiểm tra lại' : 'Đề xuất · Chờ QC'
  const blocked = decision?.holdReasons.some(r => ['ImageQuality', 'LowConfidence', 'CaliperRequired'].includes(r))
  const proposed = decision?.isCurrent && (decision.status === 'Draft' || decision.status === 'Hold')
    && !blocked && !decision.proposedSensory && decision.proposedSize !== 'OUT' ? decision.proposedGrade : null

  return (
    <section className={inPopup ? 'ga-grading ga-grading--popup' : 'ga-card ga-grading'}
      aria-label="Đánh giá phân hạng cua" aria-busy={!!session && !saved && !error}>
      <div className="ga-grading-head">
        <h2>Đánh giá phân hạng cua</h2>
        <span className={`ga-tag ${approved ? 'ga-tag--good' : ''}`}>{state}</span>
      </div>
      {session ? <>
        {!inPopup && <p className="ga-grading-identity"><strong>Con {shortCode(session.gradeAiTag) ?? shortCode(session.crabCode)}</strong> · <LotName code={session.batchCode} />
          <br /><small>Lượt {shortCode(session.sessionNo)} · {formatDateTime(session.capturedAt ?? session.openedAt)}</small></p>}
        {previous && <p className="ga-grading-notice">Đây là kết quả lượt trước. Lượt đang mở: {shortCode(activeOpen.gradeAiTag) ?? shortCode(activeOpen.crabCode)}. Kết quả mới xuất hiện khi đã nhận số đo.</p>}
        {error ? <p role="alert">Chưa tải được đánh giá. <button type="button" className="ga-link-accent" onClick={onRetry}>Thử lại</button></p> : !saved ?
          <p role="status">Đang nhận số đo và đề xuất của lượt này…</p> : <>
          <div className="ga-grading-grid">
            <div><span>Phân cỡ đề xuất<GradingSource topic="size" /></span><strong>{decision?.proposedSize === 'OUT' ? 'Ngoài quy cách' : decision?.proposedSize ?? 'Chưa có'}</strong></div>
            <div><span>Chỉ số hình thái C<GradingSource topic="condition" /></span><strong>{decision?.cIndex == null ? '—' : number(decision.cIndex, 4)}</strong><small>g/cm³ · từ khối lượng và chiều dài mai</small></div>
            <div><span>{proposed ? 'Hạng đề xuất' : 'Kết luận kiểm phẩm'}<GradingSource topic="grade" alignEnd /></span><strong>{approved ? gradeName(decision.finalGrade) : decision?.status === 'Rejected' ? 'Đã loại' : proposed ? gradeName(proposed) : 'Chưa duyệt'}</strong><small>{approved ? formatDateTime(decision.decidedAt) : 'QC kiểm cảm quan và quyết định hạng cuối'}</small></div>
          </div>
          <GradingRulesHelp crabType={crabType} version={decision?.ruleSetVersion} />
          {!decision && <p className="ga-grading-notice">Lượt này chưa có đề xuất phân hạng. Xem trạng thái nhận dữ liệu và ảnh trong chi tiết lượt đo.</p>}
          {decision?.holdReasons.includes('WeightSuspect') && <p className="ga-grading-notice" role="alert"><strong>Khối lượng từ cân trạm bất thường
            ({number(saved.session.weightG, 1)} g).</strong> Số cân dưới 30 g, trên 1.000 g (hiếm với cua thương phẩm) hoặc không khớp chiều dài mai đo được. Kiểm tra cân của trạm rồi đo lại,
            hoặc cân tay. Nếu giữ kết quả này, kiểm phẩm sẽ thấy cờ cảnh báo khi duyệt.</p>}
          {decision?.proposedSize === 'OUT' && <p className="ga-grading-notice">Khối lượng ngoài quy cách của lô. Chờ QC xác nhận.</p>}
          {decision && !decision.proposedCLevel && !blocked && <p className="ga-grading-notice">Lô này chưa có mức đầy thịt theo bộ quy tắc. Kiểm tra số đo và cấu hình quy tắc trước khi kết luận.</p>}
          {decision && decision.holdReasons.length > 0 && <div className="ga-grading-notice"><strong>Cần QC kiểm tra:</strong><ul>{decision.holdReasons.map(reason => <li key={reason}>{label('holdReason', reason)}</li>)}</ul></div>}
          {decision?.roeAssessment
            ? <p className="ga-grading-notice"><strong>Phán quyết gạch (QC):</strong> {label('roeAssessment', decision.roeAssessment)}<GradingSource topic="roe" /></p>
            : decision?.isCurrent && (decision.status === 'Draft' || decision.status === 'Hold') && saved.session.hasRedImage &&
              <p className="ga-grading-notice">Đánh giá gạch do QC trực tiếp phán quyết từ ảnh soi khi duyệt hạng.<GradingSource topic="roe" /></p>}
          {decision?.reason && <p>Ghi chú QC: {decision.reason}</p>}
        </>}
        {(session.weightG != null || session.hasWhiteImage || session.hasRedImage) &&
          <StationResultEvidence session={saved?.session ?? session} data={saved}
            gradingLength={decision?.carapaceLengthCm} zoom={!inPopup} />}
        {decision && <p className="ga-grading-basis">
          {decision.cIndex != null && <>Số dùng tính C · {number(decision.weightG, 1)} g · Dài mai {number(decision.carapaceLengthCm)} cm. </>}
          Bộ quy tắc v{decision.ruleSetVersion} · Quyết định {shortCode(decision.decisionNo)}, lần {decision.versionNo}.
        </p>}
      </> : <p>Cân và chụp ảnh xong một lượt để xem đánh giá. Cũng có thể chọn lượt cũ trong lịch sử.</p>}
      {session && <p className="ga-grading-footnote"><ConditionFormulaLink /> · Chỉ số hình thái thử nghiệm, chưa xác nhận độ chắc thịt hoặc phần trăm thịt.</p>}
      {session && <button type="button" className="ga-link-accent" onClick={onDetails}>Xem số đo và hồ sơ kiểm phẩm →</button>}
    </section>
  )
}
