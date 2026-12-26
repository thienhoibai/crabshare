/* Hộp xác nhận cho từng thao tác trên một quyết định phân hạng (BR-155…157, BR-017, BR-226):
   duyệt, giữ lại, xác nhận giữ, loại bỏ (multipart, kèm ảnh), đổi size hoặc hạng (multipart, kèm ảnh), nhập số thước kẹp (CaliperDialog, gửi kèm phiên bản đề xuất đang xem).
   Mỗi hộp chỉ hiện ô bắt buộc; ô tuỳ chọn nằm trong phần gấp lại. Lỗi quy tắc từ API hiện ngay trong hộp. */
import { useState, type ReactNode } from 'react'
import type {
  GradeDecisionResponse, HoldDecisionRequest, MeasurementValuesRequest, SessionMeasurementsResponse,
} from '../../shared/api/api.gen'
import {
  DecimalInput, Field, OpBtn, OpConfirm, OpMore, OpNote, OpPhoto, RadioCards, Select, TextArea, errorMessage, label, useSend,
} from '../../shared/ui/console'
import { manualErrors } from '../operator/sales/SessionPanel'
import { ApproveFields, useApproveForm } from './ApproveForm'
import { SendNote, closeOrRecheck, isConflict, useDecisionSend } from './decisionSend'
import { MEASUREMENT_CONFLICT, versionKeys } from './manualGrading'
import { Group } from './parts'
import { GradingSource } from '../../shared/ui/GradingSource'
import {
  FOOD_SAFETY, LIVE_STATUS, ROE_ASSESSMENTS, gradesAllowed, isSubstandard, num, requiresRoeAssessment, showsRoeAssessment,
} from './qc'
import { useSizeName } from '../../shared/api/useSizeName'
import { shortCode } from '../../shared/lib/shortCode'

export type DialogKind = 'approve' | 'hold' | 'confirm' | 'reject' | 'revise'

interface DialogProps {
  decision: GradeDecisionResponse
  crabType?: string
  /** Chỉ đóng hộp; bấm Đóng, huỷ chụp ảnh hay máy chủ từ chối đều không phải là đã xử lý xong. */
  onClose: () => void
  /** Máy chủ đã ghi nhận duyệt, giữ lại hoặc loại bỏ. */
  onCommitted?: (decision: GradeDecisionResponse) => void
  /** Máy chủ từ chối hoặc quyết định đã đổi: nơi gọi tải lại bản mới. */
  onRefused?: () => void
}

const url = (d: GradeDecisionResponse, action: string) => `/api/grade-decisions/${encodeURIComponent(d.decisionNo)}/${action}`

/** Duyệt: trường nhập, điều kiện và payload nằm trong ApproveForm, dùng chung với thẻ cân tay. */
function ApproveDialog({ decision: d, crabType, onClose, onCommitted, onRefused }: DialogProps) {
  const sizeName = useSizeName(crabType)
  const form = useApproveForm({
    decision: d, crabType, onRefused,
    success: (res) => `Đã duyệt ${shortCode(res.crabCode)}: ${[sizeName(res.finalSize), res.finalGrade && label('gradeCode', res.finalGrade)].filter(Boolean).join(' · ')}.${res.boxCode ? ` Trả cua về hộp ${res.boxCode}.` : ''}`,
    onCommitted: (res) => { onCommitted?.(res); onClose() },
  })
  return (
    <OpConfirm
      title={`Duyệt ${shortCode(d.crabCode)}`}
      sub={sizeName(d.proposedSize)}
      confirmLabel="Duyệt hạng"
      pending={form.send.busy}
      error={form.send.error}
      disabled={!form.ready || form.send.locked}
      onConfirm={form.submit}
      onClose={closeOrRecheck(form.send, onClose)}
    >
      <ApproveFields form={form} />
      <SendNote send={form.send} />
    </OpConfirm>
  )
}

function HoldDialog({ decision: d, onClose, onCommitted, onRefused }: DialogProps) {
  const [reason, setReason] = useState('')
  const send = useDecisionSend<HoldDecisionRequest>(d, 'hold', {
    success: 'Đã giữ lại, chờ người kiểm thứ hai.',
    onCommitted: (res) => { onCommitted?.(res); onClose() },
    onRefused,
  })
  return (
    <OpConfirm
      title={`Giữ lại ${shortCode(d.crabCode)}`}
      sub="Người kiểm thứ hai sẽ quyết định con này."
      confirmLabel="Giữ lại"
      variant="primary"
      pending={send.busy}
      error={send.error}
      disabled={reason.trim().length < 3 || send.locked}
      onConfirm={() => send.run({ reason: reason.trim() })}
      onClose={closeOrRecheck(send, onClose)}
    >
      <Field name="reason" label="Lý do" required>
        <TextArea rows={3} maxLength={300} autoFocus value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <SendNote send={send} />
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
      title={`Xác nhận giữ ${shortCode(d.crabCode)}`}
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

function RejectDialog({ decision: d, onClose, onCommitted, onRefused }: DialogProps) {
  const [live, setLive] = useState<string | null>(null)
  const [safety, setSafety] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const healthy = live === 'Alive' && safety === 'Pass'
  const send = useDecisionSend<{ LiveStatus: string; FoodSafety: string; Reason: string; Photo: File }>(d, 'reject', {
    form: true,
    success: (res) => `Đã loại bỏ ${shortCode(res.crabCode)}.`,
    onCommitted: (res) => { onCommitted?.(res); onClose() },
    onRefused,
  })
  return (
    <OpConfirm
      title={`Loại bỏ ${shortCode(d.crabCode)}`}
      sub="Cua bị loại sẽ tiêu huỷ, không hoàn lại được."
      confirmLabel="Loại bỏ"
      variant="danger"
      pending={send.busy}
      error={send.error}
      disabled={!live || !safety || healthy || reason.trim().length < 3 || !photo || send.locked}
      onConfirm={() => { if (live && safety && photo) send.run({ LiveStatus: live, FoodSafety: safety, Reason: reason.trim(), Photo: photo }) }}
      onClose={closeOrRecheck(send, onClose)}
    >
      <Group title="Tình trạng" required>
        <RadioCards<string> value={live} onChange={setLive} options={['Dead', 'Weak', 'Alive'].map((v) => ({
          value: v, label: LIVE_STATUS[v], hint: v === 'Alive' ? 'Chỉ loại khi không an toàn thực phẩm' : undefined,
        }))} />
      </Group>
      <Group title="An toàn thực phẩm" required>
        <RadioCards<string> value={safety} onChange={setSafety} options={['Fail', 'Pass'].map((v) => ({ value: v, label: FOOD_SAFETY[v] }))} />
      </Group>
      {healthy && <OpNote>Cua còn sống, khoẻ và an toàn thì không loại. Nếu chỉ kém chất lượng, hãy Duyệt hạng Chưa đạt để bán trên trang mua sỉ với giá loại 2.</OpNote>}
      <Field name="reason" label="Lý do" required>
        <TextArea rows={2} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field name="photo" label="Ảnh con cua" required>
        <OpPhoto value={photo} onChange={setPhoto} />
      </Field>
      <SendNote send={send} />
    </OpConfirm>
  )
}

/** Sửa con đã duyệt: tạo phiên bản mới. Khoảng cân đi theo số gram (máy chủ tính theo bộ quy tắc của lô), muốn đổi thì cân lại. */
function ReviseDialog({ decision: d, crabType, onClose }: DialogProps) {
  const sizeName = useSizeName(crabType)
  const gradeText = (size?: string | null, grade?: string | null) => [sizeName(size), grade && label('gradeCode', grade)].filter(Boolean).join(' · ')
  const roeRequired = requiresRoeAssessment(crabType)
  const initialRoe = d.roeAssessment ?? null
  const roeProminent = showsRoeAssessment(crabType) || initialRoe !== null
  const [roe, setRoe] = useState<string | null>(initialRoe)
  const [grade, setGrade] = useState(d.finalGrade ?? '')
  const [weight, setWeight] = useState<number | null>(null)
  const [length, setLength] = useState<number | null>(null)
  const [reason, setReason] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const errors = manualErrors({ weightG: weight, lengthCm: length, widthCm: null, bandMm: null })
  const reweighed = (weight !== null && weight !== d.weightG) || (length !== null && length !== d.carapaceLengthCm)

  /** Hạng được chọn: chưa cân lại thì theo đề xuất cũ; cân lại thì theo chỉ số C của số mới, máy chủ kiểm lại. */
  const gradesFor = (nextRoe: string | null, nextWeight: number | null, nextLength: number | null) => {
    const changed = (nextWeight !== null && nextWeight !== d.weightG) || (nextLength !== null && nextLength !== d.carapaceLengthCm)
    if (!changed) return gradesAllowed(d.proposedGrade, crabType, nextRoe)
    const w = nextWeight ?? d.weightG
    const l = nextLength ?? d.carapaceLengthCm
    const below = !!d.cPassMark && !!w && !!l && w / l ** 3 < d.cPassMark
    return gradesAllowed(below ? 'BELOW' : 'G1', crabType, nextRoe)
  }
  const allowed = gradesFor(roe, weight, length)
  // Giữ nguyên lựa chọn của người kiểm; chỉ khi số mới không cho phép thì tạm hiện hạng cao nhất còn chọn được (đang gõ dở không làm mất).
  const picked = allowed.includes(grade) ? grade : allowed[0] ?? ''
  const same = !reweighed && picked === d.finalGrade && roe === initialRoe

  const send = useSend<GradeDecisionResponse, Record<string, string | File>>('post', url(d, 'revise'), {
    form: true,
    quietError: true,
    success: (res) => `Đã đổi ${shortCode(res.crabCode)} thành ${gradeText(res.finalSize, res.finalGrade)}.`,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title={`Đổi hạng ${shortCode(d.crabCode)}`}
      sub={`Hiện tại: ${gradeText(d.finalSize, d.finalGrade)}${d.roeAssessment ? ` · ${label('roeAssessment', d.roeAssessment)}` : ''}`}
      confirmLabel="Lưu"
      variant="primary"
      pending={send.isPending}
      error={send.error}
      disabled={!picked || (roeRequired && !roe) || same || !!errors.weightG || !!errors.lengthCm
        || reason.trim().length < 3 || !photo}
      onConfirm={() => {
        if (!photo) return
        const payload: Record<string, string | File> = {
          ...(weight !== null && { WeightG: String(weight) }),
          ...(length !== null && { CarapaceLengthCm: String(length) }),
          FinalGrade: picked, Reason: reason.trim(), Photo: photo,
        }
        if (roe) payload.RoeAssessment = roe
        send.mutate(payload)
      }}
      onClose={onClose}
    >
      {roeProminent && (
        <Group title="Phán quyết gạch (QC)" required={roeRequired} source={<GradingSource topic="roe" />}>
          <Select aria-label="Phán quyết gạch (QC)" value={roe ?? ''} onChange={(e) => setRoe(e.target.value || null)}>
            {!roeRequired && !initialRoe && <option value="">Không ghi nhận</option>}
            {roeRequired && !roe && <option value="">Chọn mức gạch…</option>}
            {ROE_ASSESSMENTS.map((o) => <option key={o.value} value={o.value}>{o.label} ({o.hint})</option>)}
          </Select>
        </Group>
      )}
      <Field name="finalGrade" label="Hạng">
        <Select value={picked} onChange={(e) => setGrade(e.target.value)}>
          {allowed.map((g) => <option key={g} value={g}>{label('gradeCode', g)}</option>)}
        </Select>
      </Field>
      <OpNote>Khoảng cân tính từ số gram ({num(weight ?? d.weightG, 1)} g). Muốn đổi khoảng thì cân lại con cua.</OpNote>
      <OpMore label="Cân lại">
        <div className="op-form__row">
          <Field name="weightG" label="Khối lượng cân lại" error={errors.weightG}>
            <DecimalInput value={weight} onChange={setWeight} unit="g" />
          </Field>
          <Field name="carapaceLengthCm" label="Dài mai đo lại" hint="bỏ trống: dùng số đã đo" error={errors.lengthCm}>
            <DecimalInput value={length} onChange={setLength} unit="cm" />
          </Field>
        </div>
      </OpMore>
      {!same && isSubstandard(reweighed ? null : d.finalSize, picked) && <OpNote>Cua dưới chuẩn, rời quy cách đặt trước.</OpNote>}
      <Field name="reason" label="Lý do" required>
        <TextArea rows={2} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <Field name="photo" label="Ảnh căn cứ" required>
        <OpPhoto value={photo} onChange={setPhoto} />
      </Field>
    </OpConfirm>
  )
}

/** Nhập số thước kẹp cho một đề xuất đang chờ. `decision` là bản QC đang xem lúc mở hộp; bản hiện hành đổi trong lúc nhập thì khoá lưu.
    Đề xuất đã chuyển người thứ hai mà còn thiếu chiều dài mai thì chỉ bổ sung đúng số đó. */
export function CaliperDialog({ decision: d, latest, onClose, onViewLatest, onRemeasured }: {
  decision: GradeDecisionResponse
  /** Quyết định hiện hành của con này theo lần tải mới nhất. */
  latest: GradeDecisionResponse | undefined
  onClose: () => void
  onViewLatest: () => void
  /** Hệ thống tạo phiên bản đề xuất mới; trả mã quyết định mới để trang bám theo. */
  onRemeasured: (decisionNo: string | null) => void
}) {
  const supplement = d.holdReasons.includes('QcHold')
  const [length, setLength] = useState<number | null>(null)
  const [width, setWidth] = useState<number | null>(null)
  const [band, setBand] = useState<number | null>(null)
  const errors = manualErrors({ weightG: null, lengthCm: length, widthCm: width, bandMm: band })
  const valid = (supplement ? length !== null : length !== null || width !== null || band !== null) && !Object.values(errors).some(Boolean)
  const send = useSend<SessionMeasurementsResponse, MeasurementValuesRequest>('post', `/api/measurement-sessions/${encodeURIComponent(d.sessionNo)}/values`, {
    quietError: true,
    success: 'Đã ghi số đo. Đề xuất được tính lại.',
    onSuccess: (res) => { onRemeasured(res.decision?.decisionNo ?? null); onClose() },
  })
  const changed = !latest || latest.decisionNo !== d.decisionNo || latest.status === 'Approved' || latest.status === 'Rejected'
    || latest.holdReasons.includes('QcHold') !== supplement
  const refused = isConflict(send.error)
  // Đang gửi hoặc vừa ghi xong thì bản mới chính là số của mình.
  const conflicted = refused || (changed && !send.isPending && !send.isSuccess)
  return (
    <OpConfirm
      title={supplement ? `Bổ sung chiều dài mai · ${shortCode(d.crabCode)}` : `Thước kẹp ${shortCode(d.crabCode)}`}
      confirmLabel="Ghi số đo"
      variant="primary"
      pending={send.isPending}
      error={conflicted ? null : send.error}
      disabled={!valid || conflicted}
      onConfirm={() => send.mutate(supplement
        ? { carapaceLengthCm: length, ...versionKeys(d) }
        : { carapaceLengthCm: length, carapaceWidthCm: width, edgeBandMm: band, ...versionKeys(d) })}
      onClose={onClose}
    >
      <Field name="carapaceLengthCm" label="Dài mai (CL)" hint="3 đến 20 cm" error={errors.lengthCm}>
        <DecimalInput value={length} onChange={setLength} unit="cm" autoFocus />
      </Field>
      {supplement ? <OpNote>Khối lượng và lý do giữ lại được giữ nguyên.</OpNote> : (
        <OpMore label="Tuỳ chọn thêm">
          <div className="op-form__row">
            <Field name="carapaceWidthCm" label="Rộng mai (CW)" hint="4 đến 28 cm, lớn hơn chiều dài" error={errors.widthCm}>
              <DecimalInput value={width} onChange={setWidth} unit="cm" />
            </Field>
            <Field name="edgeBandMm" label="Dải mép soi đỏ" hint="0 đến 20 mm" error={errors.bandMm}>
              <DecimalInput value={band} onChange={setBand} unit="mm" />
            </Field>
          </div>
        </OpMore>
      )}
      {conflicted && (
        <div role="alert" className="op-stack" style={{ gap: 10 }}>
          <OpNote tone="warn">{refused ? errorMessage(send.error) : MEASUREMENT_CONFLICT}</OpNote>
          <OpBtn type="button" variant="ghost" onClick={onViewLatest}>Xem bản mới</OpBtn>
        </div>
      )}
    </OpConfirm>
  )
}

const DIALOGS: Record<DialogKind, (props: DialogProps) => ReactNode> = {
  approve: ApproveDialog, hold: HoldDialog, confirm: ConfirmHoldDialog, reject: RejectDialog, revise: ReviseDialog,
}

export function DecisionDialog({ kind, ...props }: DialogProps & { kind: DialogKind }) {
  const Dialog = DIALOGS[kind]
  return <Dialog {...props} />
}
