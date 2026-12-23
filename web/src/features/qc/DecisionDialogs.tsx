/* Hộp xác nhận cho từng thao tác trên một quyết định phân hạng (BR-155…157, BR-017, BR-226):
   duyệt, giữ lại, xác nhận giữ, loại bỏ (multipart, kèm ảnh), đổi size hoặc hạng (multipart, kèm ảnh), nhập số thước kẹp.
   Mỗi hộp chỉ hiện ô bắt buộc; ô tuỳ chọn nằm trong phần gấp lại. Lỗi quy tắc từ API hiện ngay trong hộp. */
import { useState, type ReactNode } from 'react'
import type {
  ApproveDecisionRequest, GradeDecisionResponse, HoldDecisionRequest, MeasurementValuesRequest, SessionMeasurementsResponse,
} from '../../shared/api/api.gen'
import {
  AuthImage, DecimalInput, Field, OpConfirm, OpMore, OpNote, OpPhoto, RadioCards, Select, TextArea, label, useGet, useSend,
} from '../../shared/ui/console'
import { Group } from './parts'
import { GradingSource } from '../../shared/ui/GradingSource'
import { RoeSign } from '../../shared/ui/RoeSign'
import {
  FOOD_SAFETY, LIVE_STATUS, ROE_ASSESSMENTS, gradesAllowed, isSubstandard, requiresRoeAssessment, showsRoeAssessment, sizesUpTo,
} from './qc'
import { belowReason } from '../../shared/harvest/quality'
import { useSizeName } from '../../shared/api/useSizeName'

export type DialogKind = 'approve' | 'hold' | 'confirm' | 'reject' | 'revise' | 'caliper'

interface DialogProps {
  decision: GradeDecisionResponse
  crabType?: string
  onClose: () => void
  /** Sau khi nhập thước kẹp, hệ thống tạo phiên bản đề xuất mới; trả mã quyết định mới để trang bám theo. */
  onRemeasured?: (decisionNo: string | null) => void
}

const url = (d: GradeDecisionResponse, action: string) => `/api/grade-decisions/${encodeURIComponent(d.decisionNo)}/${action}`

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

/** Duyệt: hạng cuối chỉ bằng hoặc thấp hơn đề xuất; hạ hạng phải có lý do. Size theo cân, không đổi ở bước này. */
function ApproveDialog({ decision: d, crabType, onClose }: DialogProps) {
  const sizeName = useSizeName(crabType)
  const gradeText = (size?: string | null, grade?: string | null) => [sizeName(size), grade && label('gradeCode', grade)].filter(Boolean).join(' · ')
  const roeRequired = requiresRoeAssessment(crabType)
  const sessionPath = `/api/measurement-sessions/${encodeURIComponent(d.sessionNo)}`
  const measured = useGet<SessionMeasurementsResponse>(`${sessionPath}/measurements`)
  const hasRoeImage = measured.data?.session.hasRedImage
  const roeProminent = showsRoeAssessment(crabType) || hasRoeImage
  const [roe, setRoe] = useState<string | null>(null)
  const [grade, setGrade] = useState<string | null>(d.proposedGrade)
  const [sensory, setSensory] = useState('')
  const [reason, setReason] = useState('')
  const allowed = gradesAllowed(d.proposedGrade, crabType, roe)
  const lowered = d.proposedGrade !== null && grade !== null && grade !== d.proposedGrade

  const onRoeChange = (next: string) => {
    setRoe(next)
    const nextAllowed = gradesAllowed(d.proposedGrade, crabType, next)
    if (!grade || !nextAllowed.includes(grade)) setGrade(nextAllowed[0] ?? null)
  }

  const send = useSend<GradeDecisionResponse, ApproveDecisionRequest>('post', url(d, 'approve'), {
    quietError: true,
    success: (res) => `Đã duyệt ${res.crabCode}: ${gradeText(res.finalSize, res.finalGrade)}.`,
    onSuccess: onClose,
  })

  const roeField = (
    <Group title="Phán quyết gạch cua (QC)" required={roeRequired} source={<GradingSource topic="roe" />}>
      {hasRoeImage && <RoeSign value={measured.data?.session.roeSign} />}
      {hasRoeImage && <AuthImage path={`${sessionPath}/images/red`} alt={`Ảnh soi gạch của ${d.crabCode}`} zoom={false} />}
      <RadioCards<string>
        value={roe}
        onChange={onRoeChange}
        options={ROE_ASSESSMENTS.map((o) => ({ value: o.value, label: o.label, hint: o.hint }))}
      />
    </Group>
  )

  return (
    <OpConfirm
      title={`Duyệt ${d.crabCode}`}
      sub={sizeName(d.proposedSize)}
      confirmLabel="Duyệt hạng"
      pending={send.isPending}
      error={send.error}
      disabled={!grade || !allowed.includes(grade) || (roeRequired && !roe) || (lowered && !reason.trim())}
      onConfirm={() => send.mutate({
        finalGrade: grade,
        ...(roe ? { roeAssessment: roe } : {}),
        sensoryNote: sensory.trim() || null,
        reason: reason.trim() || null,
      })}
      onClose={onClose}
    >
      {roeProminent && roeField}
      <Group title="Hạng cuối" source={<GradingSource topic="grade" passMark={d.cPassMark} />}>
        <RadioCards<string>
          value={grade}
          onChange={setGrade}
          options={allowed.map((g) => ({
            value: g,
            label: label('gradeCode', g),
            hint: g === d.proposedGrade ? `Hệ thống đề xuất${g === 'BELOW' && belowReason(d) ? `: ${belowReason(d)}` : ''}` : undefined,
          }))}
        />
      </Group>
      {d.proposedGrade === 'BELOW' && (
        <OpNote tone="info">
          QC chỉ giữ hoặc hạ hạng so với số đo, không nâng lên Đạt được. Nếu thấy số đo sai, đóng hộp này và nhờ người nuôi đo lại.
        </OpNote>
      )}
      {lowered && (
        <Field label="Lý do hạ hạng" required>
          <TextArea rows={2} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
        </Field>
      )}
      {isSubstandard(d.proposedSize, grade) && <OpNote>Duyệt Chưa đạt: cua được ghi là dưới chuẩn. Vẫn bán được qua mục Bán có hoá đơn, không giao cho đơn đặt trước.</OpNote>}
      {roeProminent && <RoeReferenceGuide />}
      <OpMore label={roeProminent ? 'Ghi chú cảm quan' : 'Ghi chú cảm quan và gạch (tuỳ chọn)'}>
        <div className="op-stack" style={{ gap: 10 }}>
          {!roeProminent && roeField}
          <TextArea rows={2} maxLength={300} aria-label="Ghi chú cảm quan" value={sensory} onChange={(e) => setSensory(e.target.value)} />
        </div>
      </OpMore>
    </OpConfirm>
  )
}

function HoldDialog({ decision: d, onClose }: DialogProps) {
  const [reason, setReason] = useState('')
  const send = useSend<GradeDecisionResponse, HoldDecisionRequest>('post', url(d, 'hold'), {
    quietError: true,
    success: 'Đã giữ lại, chờ người kiểm thứ hai.',
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title={`Giữ lại ${d.crabCode}`}
      sub="Người kiểm thứ hai sẽ quyết định con này."
      confirmLabel="Giữ lại"
      variant="primary"
      pending={send.isPending}
      error={send.error}
      disabled={reason.trim().length < 3}
      onConfirm={() => send.mutate({ reason: reason.trim() })}
      onClose={onClose}
    >
      <Field label="Lý do" required>
        <TextArea rows={3} maxLength={300} autoFocus value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

function ConfirmHoldDialog({ decision: d, onClose }: DialogProps) {
  const send = useSend<GradeDecisionResponse, void>('post', url(d, 'confirm-hold'), {
    quietError: true,
    success: 'Đã xác nhận giữ. Giờ bạn duyệt hoặc loại.',
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title={`Xác nhận giữ ${d.crabCode}`}
      sub="Sau đó bạn duyệt hoặc loại con này."
      confirmLabel="Xác nhận giữ"
      pending={send.isPending}
      error={send.error}
      onConfirm={() => send.mutate()}
      onClose={onClose}
    >
      {d.reason && <OpNote>Lý do giữ lại: {d.reason}</OpNote>}
    </OpConfirm>
  )
}

function RejectDialog({ decision: d, onClose }: DialogProps) {
  const [live, setLive] = useState<string | null>(null)
  const [safety, setSafety] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const healthy = live === 'Alive' && safety === 'Pass'
  const send = useSend<GradeDecisionResponse, { LiveStatus: string; FoodSafety: string; Reason: string; Photo: File }>('post', url(d, 'reject'), {
    form: true,
    quietError: true,
    success: (res) => `Đã loại bỏ ${res.crabCode}.`,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title={`Loại bỏ ${d.crabCode}`}
      sub="Cua bị loại sẽ tiêu huỷ, không hoàn lại được."
      confirmLabel="Loại bỏ"
      variant="danger"
      pending={send.isPending}
      error={send.error}
      disabled={!live || !safety || healthy || reason.trim().length < 3 || !photo}
      onConfirm={() => { if (live && safety && photo) send.mutate({ LiveStatus: live, FoodSafety: safety, Reason: reason.trim(), Photo: photo }) }}
      onClose={onClose}
    >
      <Group title="Tình trạng" required>
        <RadioCards<string> value={live} onChange={setLive} options={['Dead', 'Weak', 'Alive'].map((v) => ({
          value: v, label: LIVE_STATUS[v], hint: v === 'Alive' ? 'Chỉ loại khi không an toàn thực phẩm' : undefined,
        }))} />
      </Group>
      <Group title="An toàn thực phẩm" required>
        <RadioCards<string> value={safety} onChange={setSafety} options={['Fail', 'Pass'].map((v) => ({ value: v, label: FOOD_SAFETY[v] }))} />
      </Group>
      {healthy && <OpNote>Cua còn sống, khoẻ và an toàn thì không loại. Nếu chỉ kém chất lượng, hãy Duyệt hạng Chưa đạt để bán qua mục Bán có hoá đơn.</OpNote>}
      <Field label="Lý do" required>
        <TextArea rows={2} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field label="Ảnh con cua" required>
        <OpPhoto value={photo} onChange={setPhoto} />
      </Field>
    </OpConfirm>
  )
}

/** Đổi size hoặc hạng của con đã duyệt: tạo phiên bản mới, không nâng quá số đo (các ô chọn chỉ có giá trị được phép). */
function ReviseDialog({ decision: d, crabType, onClose }: DialogProps) {
  const sizeName = useSizeName(crabType)
  const gradeText = (size?: string | null, grade?: string | null) => [sizeName(size), grade && label('gradeCode', grade)].filter(Boolean).join(' · ')
  const roeRequired = requiresRoeAssessment(crabType)
  const initialRoe = d.roeAssessment ?? null
  const roeProminent = showsRoeAssessment(crabType) || initialRoe !== null
  const [size, setSize] = useState(d.finalSize ?? d.proposedSize ?? '')
  const [roe, setRoe] = useState<string | null>(initialRoe)
  const [grade, setGrade] = useState(d.finalGrade ?? '')
  const [reason, setReason] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const allowed = gradesAllowed(d.proposedGrade, crabType, roe)
  const same = size === d.finalSize && grade === d.finalGrade && roe === initialRoe

  const onRoeChange = (next: string) => {
    const value = next || null
    setRoe(value)
    const nextAllowed = gradesAllowed(d.proposedGrade, crabType, value)
    if (!nextAllowed.includes(grade)) setGrade(nextAllowed[0] ?? '')
  }

  const send = useSend<GradeDecisionResponse, Record<string, string | File>>('post', url(d, 'revise'), {
    form: true,
    quietError: true,
    success: (res) => `Đã đổi ${res.crabCode} thành ${gradeText(res.finalSize, res.finalGrade)}.`,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title={`Đổi hạng ${d.crabCode}`}
      sub={`Hiện tại: ${gradeText(d.finalSize, d.finalGrade)}${d.roeAssessment ? ` · ${label('roeAssessment', d.roeAssessment)}` : ''}`}
      confirmLabel="Lưu"
      variant="primary"
      pending={send.isPending}
      error={send.error}
      disabled={!size || !grade || !allowed.includes(grade) || (roeRequired && !roe) || same || reason.trim().length < 3 || !photo}
      onConfirm={() => {
        if (!photo) return
        const payload: Record<string, string | File> = { FinalSize: size, FinalGrade: grade, Reason: reason.trim(), Photo: photo }
        if (roe) payload.RoeAssessment = roe
        send.mutate(payload)
      }}
      onClose={onClose}
    >
      {roeProminent && (
        <Group title="Phán quyết gạch (QC)" required={roeRequired} source={<GradingSource topic="roe" />}>
          <Select aria-label="Phán quyết gạch (QC)" value={roe ?? ''} onChange={(e) => onRoeChange(e.target.value)}>
            {!roeRequired && !initialRoe && <option value="">Không ghi nhận</option>}
            {roeRequired && !roe && <option value="">Chọn mức gạch…</option>}
            {ROE_ASSESSMENTS.map((o) => <option key={o.value} value={o.value}>{o.label} ({o.hint})</option>)}
          </Select>
        </Group>
      )}
      <div className="op-form__row">
        <Field label="Size">
          <Select value={size} onChange={(e) => setSize(e.target.value)}>
            {sizesUpTo(d.proposedSize).map((s) => <option key={s} value={s}>{sizeName(s)}</option>)}
          </Select>
        </Field>
        <Field label="Hạng">
          <Select value={grade} onChange={(e) => setGrade(e.target.value)}>
            {allowed.map((g) => <option key={g} value={g}>{label('gradeCode', g)}</option>)}
          </Select>
        </Field>
      </div>
      {!same && isSubstandard(size, grade) && <OpNote>Cua dưới chuẩn, rời quy cách đặt trước.</OpNote>}
      <Field label="Lý do" required>
        <TextArea rows={2} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field label="Ảnh căn cứ" required>
        <OpPhoto value={photo} onChange={setPhoto} />
      </Field>
    </OpConfirm>
  )
}

function CaliperDialog({ decision: d, onClose, onRemeasured }: DialogProps) {
  const [length, setLength] = useState<number | null>(null)
  const [width, setWidth] = useState<number | null>(null)
  const [band, setBand] = useState<number | null>(null)
  const inRange = (v: number | null, min: number, max: number) => v === null || (v >= min && v <= max)
  const valid = (length !== null || width !== null || band !== null) && inRange(length, 1, 30) && inRange(width, 1, 40) && inRange(band, 0, 50)
  const send = useSend<SessionMeasurementsResponse, MeasurementValuesRequest>('post', `/api/measurement-sessions/${encodeURIComponent(d.sessionNo)}/values`, {
    quietError: true,
    success: 'Đã ghi số đo. Đề xuất được tính lại.',
    onSuccess: (res) => { onRemeasured?.(res.decision?.decisionNo ?? null); onClose() },
  })
  return (
    <OpConfirm
      title={`Thước kẹp ${d.crabCode}`}
      confirmLabel="Ghi số đo"
      variant="primary"
      pending={send.isPending}
      error={send.error}
      disabled={!valid}
      onConfirm={() => send.mutate({ carapaceLengthCm: length, carapaceWidthCm: width, edgeBandMm: band })}
      onClose={onClose}
    >
      <Field label="Dài mai (CL)" hint="1 đến 30 cm">
        <DecimalInput value={length} onChange={setLength} unit="cm" autoFocus />
      </Field>
      <OpMore label="Tuỳ chọn thêm">
        <div className="op-form__row">
          <Field label="Rộng mai (CW)" hint="1 đến 40 cm">
            <DecimalInput value={width} onChange={setWidth} unit="cm" />
          </Field>
          <Field label="Dải mép soi đỏ" hint="0 đến 50 mm">
            <DecimalInput value={band} onChange={setBand} unit="mm" />
          </Field>
        </div>
      </OpMore>
    </OpConfirm>
  )
}

const DIALOGS: Record<DialogKind, (props: DialogProps) => ReactNode> = {
  approve: ApproveDialog, hold: HoldDialog, confirm: ConfirmHoldDialog, reject: RejectDialog, revise: ReviseDialog, caliper: CaliperDialog,
}

export function DecisionDialog({ kind, ...props }: DialogProps & { kind: DialogKind }) {
  const Dialog = DIALOGS[kind]
  return <Dialog {...props} />
}
