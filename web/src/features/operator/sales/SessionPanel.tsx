/* Chi tiết một lượt đo (BR-151, BR-153, BR-224, BR-226), mở từ kết quả trạm hoặc lịch sử cân.
   Số đo chi tiết, kết quả AI và giờ giấc gấp lại; ô nhập thước kẹp tự mở khi đề xuất bị giữ vì ảnh hoặc AI.
   Giới hạn, lỗi và cảnh báo số đo tay dùng chung với luồng cân tay của kiểm phẩm (features/qc/ManualMeasureForm).
   Số đo gửi kèm phiên bản đề xuất người nhập đang xem; đề xuất đã chuyển người thứ hai thì chỉ bổ sung được chiều dài mai còn thiếu.
   GET /api/measurement-sessions/{no}/measurements, /images/{white|red}, POST /cancel, /values, /process. */
import { useState } from 'react'
import { Ban, RefreshCw, Ruler } from '../../../shared/ui/icons'
import type {
  GradeDecisionResponse, MeasurementValuesRequest, SessionMeasurementsResponse, SessionResponse,
} from '../../../shared/api/api.gen'
import {
  ErrorNote, FormErrors, AuthImage, DecimalInput, Field, OpBadge, OpBtn, OpNote, OpConfirm, OpFlow, OpKv, OpMore, OpPanel, OpTable, QueryView, StatusBadge,
  formatDateTime, label, useGet, useSend, type FlowStep,
} from '../../../shared/ui/console'
import { errorMessage } from '../../../shared/api/http'
import { isConflict } from '../../qc/decisionSend'
import { MEASUREMENT_CONFLICT, versionKeys } from '../../qc/manualGrading'
import { enc, fmtNum } from './common'
import './sales.css'
import { useSizeName } from '../../../shared/api/useSizeName'
import { belowReason, fmtC, qualityAxis } from '../../../shared/harvest/quality'
import { shortCode } from '../../../shared/lib/shortCode'

/** Lý do giữ lại gỡ được bằng thước kẹp. */
const CALIPER_HOLDS = ['CaliperRequired', 'ImageQuality', 'LowConfidence']

const waitingFor = (status: string | undefined) => status === 'Open' || status === 'Received'

/** Các bước còn chờ của một lượt đo chưa có kết quả. */
function waitingSteps(s: SessionResponse): FlowStep[] {
  if (s.status === 'Failed') return [{ title: 'Lượt đo lỗi, mở lượt đo mới', sub: s.failReason ?? undefined, state: 'bad' }]
  if (s.procedure === 'Manual') return [{ title: 'Đã mở lượt đo', state: 'done' }, { title: 'Cân tay, đo mai rồi nhập số đo bên dưới', state: 'now' }]
  return [
    { title: 'Đã mở lượt đo', state: 'done' },
    { title: `Đặt cua lên trạm ${s.stationCode ?? ''}`, state: s.status === 'Open' ? 'now' : 'done' },
    { title: 'Trạm cân và chụp ảnh, hệ thống xử lý', state: s.status === 'Received' ? 'now' : 'todo' },
  ]
}

function Result({ d, weightG, crabType }: { d: GradeDecisionResponse; weightG: number | null; crabType?: string }) {
  const sizeName = useSizeName(crabType)
  const size = d.finalSize ?? d.proposedSize
  const grade = d.finalGrade ?? d.proposedGrade
  const w = d.weightG ?? weightG
  const cl = d.carapaceLengthCm
  // Khoảng cân chỉ chọn nhóm giá; Đạt / Chưa đạt là độ chắc thịt, tính từ chỉ số C = khối lượng ÷ (chiều dài mai)³.
  const cLine = d.cIndex != null && w != null && cl != null
    ? `C = ${fmtNum(w)} g ÷ (${fmtNum(cl)} cm)³ = ${fmtC(d.cIndex)}` + (d.cPassMark != null ? `, cần từ ${fmtC(d.cPassMark)} để Đạt` : '')
    : null
  const why = grade === 'BELOW' && !d.finalGrade ? belowReason(d) : null
  return (
    <div className="os-item">
      <div className="op-between">
        <span className="op-big">
          {size ? sizeName(size) : 'Chưa đủ số đo'}
          {weightG !== null && <small> {fmtNum(weightG)} g</small>}
        </span>
        <StatusBadge kind="grade" value={d.status} />
      </div>
      {grade && <p><b>{qualityAxis(d)}: {label('gradeCode', grade)}</b>{cLine && <span className="rd-muted"> · {cLine}</span>}</p>}
      {why && <p className="rd-muted">Chưa đạt vì {why}, không phải vì khoảng cân.</p>}
      {d.holdReasons.includes('WeightSuspect') && w != null && cl != null &&
        <OpNote tone="warn">Con {fmtNum(w)} g mà mai dài {fmtNum(cl)} cm là không khớp. Kiểm tra lại cân hoặc chiều dài mai rồi sửa số đo.</OpNote>}
      {d.holdReasons.length > 0 && <div className="op-inline">{d.holdReasons.map((r) => <StatusBadge key={r} kind="holdReason" value={r} />)}</div>}
    </div>
  )
}

/** Kết quả của một lượt đo; tự hỏi lại khi còn chờ trạm. */
export function SessionView({ sessionNo, roe, crabType, readOnly = false, onClose }: { sessionNo: string; /** Người nuôi chỉ xem; nhập số đo, huỷ lượt là việc của nhân viên kiểm phẩm. */ readOnly?: boolean; /** Cua gạch cần thêm số đo dải mép khi soi đỏ. */ roe: boolean; crabType?: string; onClose: () => void }) {
  const path = `/api/measurement-sessions/${enc(sessionNo)}`
  const data = useGet<SessionMeasurementsResponse>(`${path}/measurements`, undefined, {
    refetchInterval: (q) => (waitingFor(q.state.data?.session.status) ? 4000 : false),
  })
  const [cancelling, setCancelling] = useState(false)
  const cancel = useSend<SessionResponse, void>('post', `${path}/cancel`, { success: 'Đã huỷ lượt đo.', quietError: true, onSuccess: () => setCancelling(false) })
  const reprocess = useSend<SessionMeasurementsResponse, void>('post', `${path}/process`, { success: 'Đã xử lý lại lượt đo.' })
  // Biểu mẫu mở sẵn khi cần thước kẹp; đã mở rồi thì không tự gập, dù bản mới đã có đủ số.
  const [keepOpen, setKeepOpen] = useState(false)
  const needCaliper = !!data.data?.decision?.holdReasons.some((r) => CALIPER_HOLDS.includes(r))
  if (needCaliper && !keepOpen) setKeepOpen(true)
  /** Đổi để bỏ số đang nhập: sau khi ghi xong hoặc khi xem bản mới. */
  const [round, setRound] = useState(0)
  const nextRound = () => setRound((r) => r + 1)

  return (
    <QueryView query={data}>
      {({ session: s, values, inferences, decision }) => {
        const manual = s.procedure === 'Manual'
        // Con đã chốt thì không mở lại biểu mẫu nhập số; điều chỉnh ở tab Đã xử lý của kiểm phẩm.
        const settled = decision?.status === 'Approved' || decision?.status === 'Rejected'
        // Đề xuất của lượt này đã bị thay, hoặc đã chuyển người thứ hai, thì ghi thêm sẽ đổi số người kiểm đang dựa vào.
        const replaced = !!decision && !decision.isCurrent && !settled
        const held = !!decision && decision.holdReasons.includes('QcHold')
        const lengthOnly = held && decision.holdReasons.includes('CaliperRequired')
        const open = !readOnly && !settled && (manual ? s.status === 'Open' || s.status === 'Measured' : s.status === 'Measured')
        const canEnter = open && !replaced && (!held || lengthOnly)
        const form = (
          <ManualValuesForm key={`${s.sessionNo}-${round}`} session={s} roe={roe} decision={decision ?? null} lengthOnly={lengthOnly}
            onSaved={nextRound} onViewLatest={() => { void data.refetch().then(nextRound) }} />
        )
        return (
          <OpPanel
            accent
            title={`Cua ${shortCode(s.crabCode)}`}
            action={<span className="op-inline"><StatusBadge kind="session" value={s.status} /><OpBtn sm variant="ghost" onClick={onClose}>Đóng</OpBtn></span>}
          >
            {decision ? <Result d={decision} weightG={s.weightG} crabType={crabType} /> : s.status !== 'Cancelled' && <OpFlow steps={waitingSteps(s)} />}

            {(s.hasWhiteImage || s.hasRedImage) && (
              <div className="op-thumbs">
                {s.hasWhiteImage && <figure><AuthImage path={`${path}/images/white`} alt={`Ảnh đèn trắng của ${shortCode(s.crabCode)}`} /><figcaption>Đèn trắng</figcaption></figure>}
                {s.hasRedImage && <figure><AuthImage path={`${path}/images/red`} alt={`Ảnh soi đỏ của ${shortCode(s.crabCode)}`} /><figcaption>Soi đỏ</figcaption></figure>}
              </div>
            )}

            {open && !canEnter && (
              <OpNote tone="info">
                {replaced ? 'Đề xuất của lượt đo này đã được thay bằng bản mới hơn nên không sửa số ở đây.'
                  : 'Đã chuyển người kiểm thứ hai nên không sửa số đo. Người kiểm thứ hai sẽ quyết định con này.'}
              </OpNote>
            )}
            {canEnter && (manual && s.status === 'Open'
              ? form
              : <OpMore label={manual ? 'Sửa số đo tay' : 'Bổ sung số đo thước kẹp'} defaultOpen={keepOpen}>{form}</OpMore>)}

            {(values.length > 0 || inferences.length > 0) && (
              <OpMore label="Số đo chi tiết" count={values.length}>
                <div className="op-stack">
                  <OpKv items={[
                    { label: 'Lượt đo', value: <span className="op-mono">{shortCode(s.sessionNo)}</span> },
                    { label: 'Trạm đo', value: s.stationCode ?? 'Đo tay' },
                    { label: 'Mở lúc', value: formatDateTime(s.openedAt) },
                    { label: 'Nhận bản tin lúc', value: formatDateTime(s.receivedAt) },
                    { label: 'Chỉ số C', value: decision?.cIndex === null || decision?.cIndex === undefined ? null : fmtNum(decision.cIndex) },
                  ]} />
                  {values.length > 0 && (
                    <OpTable
                      rows={values}
                      rowKey={(v, i) => `${v.metric}-${v.recordedAt}-${i}`}
                      columns={[
                        { key: 'metric', header: 'Số đo', cell: (v) => label('metric', v.metric) },
                        { key: 'value', header: 'Giá trị', num: true, cell: (v) => <b>{fmtNum(v.value)} {v.unit}</b> },
                        { key: 'method', header: 'Cách đo', cell: (v) => <>{label('measureMethod', v.method)}{v.confidence !== null && <span className="os-sub">Độ tin cậy {fmtNum(v.confidence)}</span>}</> },
                      ]}
                    />
                  )}
                  {inferences.map((a, i) => (
                    <div key={`${a.imageKind}-${i}`} className="op-between">
                      <span>AI đọc ảnh {a.imageKind === 'Red' ? 'soi đỏ' : 'đèn trắng'}{a.errorReason ? `: ${a.errorReason}` : ''}</span>
                      <span className="op-inline">
                        {a.isSimulated && <OpBadge tone="warn">Số giả lập</OpBadge>}
                        <StatusBadge kind="imageQuality" value={a.imageQuality} />
                        <StatusBadge kind="ai" value={a.status} />
                      </span>
                    </div>
                  ))}
                </div>
              </OpMore>
            )}

            {!readOnly && waitingFor(s.status) && (
              <div className="op-formfoot">
                {s.status === 'Received' && <OpBtn sm variant="ghost" onClick={() => reprocess.mutate()} disabled={reprocess.isPending}><RefreshCw size={15} /> Xử lý lại</OpBtn>}
                {s.status === 'Open' && <OpBtn sm variant="ghost" onClick={() => { cancel.reset(); setCancelling(true) }}><Ban size={15} /> Huỷ lượt đo</OpBtn>}
              </div>
            )}

            {cancelling && (
              <OpConfirm
                title="Huỷ lượt đo"
                sub={`Cua ${shortCode(s.crabCode)}`}
                confirmLabel="Huỷ lượt đo"
                variant="danger"
                pending={cancel.isPending}
                error={cancel.error}
                onConfirm={() => cancel.mutate()}
                onClose={() => setCancelling(false)}
              />
            )}
          </OpPanel>
        )
      }}
    </QueryView>
  )
}

/** Khoảng hợp lý cho cua bùn khi đo tay — khớp với MeasurementValuesRequest ở API. */
export const MANUAL_LIMITS = {
  weightG: { min: 30, max: 1500, decimals: 1, label: 'Khối lượng', unit: 'g' },
  lengthCm: { min: 3, max: 20, decimals: 2, label: 'Chiều dài mai', unit: 'cm' },
  widthCm: { min: 4, max: 28, decimals: 2, label: 'Chiều rộng mai', unit: 'cm' },
  bandMm: { min: 0, max: 20, decimals: 1, label: 'Dải mép', unit: 'mm' },
} as const

type Limit = { min: number; max: number; decimals: number; label: string; unit: string }
const vn = (n: number) => n.toLocaleString('vi-VN')

/** Trả về lỗi tiếng Việt khi số nằm ngoài khoảng hợp lý hoặc có quá nhiều chữ số thập phân. */
export function rangeError(value: number | null, l: Limit): string | undefined {
  if (value === null) return undefined
  if (value < l.min || value > l.max) return `${l.label} phải từ ${vn(l.min)} đến ${vn(l.max)} ${l.unit}.`
  const [, frac = ''] = String(value).split('.')
  if (frac.length > l.decimals) return `${l.label} chỉ ghi tối đa ${l.decimals} chữ số sau dấu phẩy.`
  return undefined
}

export interface ManualValues { weightG: number | null; lengthCm: number | null; widthCm: number | null; bandMm: number | null }

/** Lỗi của từng số đo tay, khớp với MeasurementValuesRequest ở API. */
export const manualErrors = ({ weightG, lengthCm, widthCm, bandMm }: ManualValues): Partial<Record<keyof ManualValues, string>> => ({
  weightG: rangeError(weightG, MANUAL_LIMITS.weightG),
  lengthCm: rangeError(lengthCm, MANUAL_LIMITS.lengthCm),
  widthCm: rangeError(widthCm, MANUAL_LIMITS.widthCm)
    ?? (widthCm !== null && lengthCm !== null && widthCm <= lengthCm ? 'Mai cua bùn rộng hơn dài: chiều rộng phải lớn hơn chiều dài mai.' : undefined),
  bandMm: rangeError(bandMm, MANUAL_LIMITS.bandMm),
})

/** Cảnh báo số đo bất thường; chỉ nhắc cân lại, không chặn ghi và không phải ngưỡng phân hạng. */
export function ManualWarnings({ weightG, lengthCm }: Pick<ManualValues, 'weightG' | 'lengthCm'>) {
  const weightOk = weightG !== null && !rangeError(weightG, MANUAL_LIMITS.weightG)
  const lengthOk = lengthCm !== null && !rangeError(lengthCm, MANUAL_LIMITS.lengthCm)
  // Hệ số béo C = W / CL³ của cua thực tế thường quanh 0,4–1,2; lệch xa là dấu hiệu gõ nhầm đơn vị.
  // Khớp GradeEngine: trên 1.000 g hoặc C ngoài 0,4–2 thì gắn cờ khối lượng bất thường.
  const condition = weightOk && lengthOk ? weightG / lengthCm ** 3 : null
  if (condition !== null && (condition < 0.4 || condition > 2)) return (
    <OpNote tone="warn">
      Khối lượng và chiều dài mai không khớp nhau (hệ số béo {condition.toLocaleString('vi-VN', { maximumFractionDigits: 2 })}). Kiểm tra lại đơn vị g và cm trước khi ghi. Nếu vẫn ghi, kết quả sẽ gắn cờ khối lượng bất thường để kiểm phẩm cân lại.
    </OpNote>
  )
  if (weightOk && weightG > 1000) return (
    <OpNote tone="warn">
      Cua thương phẩm hiếm khi nặng hơn 1.000 g. Cân lại cho chắc; nếu vẫn ghi, kết quả sẽ gắn cờ khối lượng bất thường để kiểm phẩm cân lại.
    </OpNote>
  )
  return null
}

/** Nhập số đo tay: lượt đo tay cần khối lượng trước; lượt đo bằng trạm chỉ bổ sung số thước kẹp. */
function ManualValuesForm({ session, roe, decision, lengthOnly, onSaved, onViewLatest }: {
  session: SessionResponse
  roe: boolean
  /** Đề xuất của lượt đo theo lần tải mới nhất. */
  decision: GradeDecisionResponse | null
  /** Đã chuyển người thứ hai mà còn thiếu chiều dài mai: chỉ ghi được đúng số đó. */
  lengthOnly: boolean
  onSaved: () => void
  onViewLatest: () => void
}) {
  const manual = session.procedure === 'Manual'
  const [weightG, setWeightG] = useState<number | null>(null)
  const [lengthCm, setLengthCm] = useState<number | null>(null)
  const [widthCm, setWidthCm] = useState<number | null>(null)
  const [bandMm, setBandMm] = useState<number | null>(null)
  // Đề xuất đang xem lúc bắt đầu gõ: bản đó đổi thì số đang gõ không còn căn cứ.
  const [source, setSource] = useState<{ decision: GradeDecisionResponse | null } | null>(null)
  const typed = (set: (value: number | null) => void) => (value: number | null) => { setSource((old) => old ?? { decision }); set(value) }
  const save = useSend<SessionMeasurementsResponse, MeasurementValuesRequest>('post', `/api/measurement-sessions/${enc(session.sessionNo)}/values`, {
    success: 'Đã ghi số đo.',
    quietError: true,
    onSuccess: onSaved,
  })
  const needWeight = manual && session.status === 'Open'
  const errors = manualErrors({ weightG, lengthCm, widthCm, bandMm })
  const hasError = Object.values(errors).some(Boolean)
  const any = weightG !== null || lengthCm !== null || widthCm !== null || bandMm !== null
  const refused = isConflict(save.error)
  const changed = !!source && (source.decision?.decisionNo ?? null) !== (decision?.decisionNo ?? null)
  // Đang gửi hoặc vừa ghi xong thì bản mới chính là số của mình.
  const conflicted = refused || (changed && !save.isPending && !save.isSuccess)
  const valid = any && !hasError && !conflicted && (!needWeight || weightG !== null)
  const numberProps = { maxLength: 8 }
  const band = <Field name="edgeBandMm" label="Dải mép khi soi đỏ" error={errors.bandMm} hint="0–20 mm">
    <DecimalInput value={bandMm} onChange={typed(setBandMm)} unit="mm" {...numberProps} /></Field>
  const length = <Field name="carapaceLengthCm" label="Chiều dài mai" error={errors.lengthCm} hint="3–20 cm">
    <DecimalInput value={lengthCm} onChange={typed(setLengthCm)} unit="cm" {...numberProps} /></Field>

  return (
    <form
      className="op-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        if (!valid) return
        const seen = versionKeys(source ? source.decision : decision)
        save.mutate(lengthOnly
          ? { carapaceLengthCm: lengthCm, ...seen }
          : { weightG: manual ? weightG : null, carapaceLengthCm: lengthCm, carapaceWidthCm: widthCm, edgeBandMm: bandMm, ...seen })
      }}
    ><FormErrors error={save.error}>
      {lengthOnly ? (
        <>
          <OpNote tone="warn">Thiếu chiều dài mai. Chỉ bổ sung đúng số này; khối lượng và lý do giữ lại được giữ nguyên.</OpNote>
          <div className="op-form__row">{length}</div>
        </>
      ) : (
        <>
          <div className="op-form__row">
            {manual && <Field name="weightG" label="Khối lượng cân tay" required={needWeight} error={errors.weightG} hint="30–1.500 g">
              <DecimalInput value={weightG} onChange={typed(setWeightG)} unit="g" {...numberProps} /></Field>}
            {length}
            {roe && band}
          </div>
          <ManualWarnings weightG={weightG} lengthCm={lengthCm} />
          <OpMore label="Tuỳ chọn thêm" defaultOpen={!!errors.widthCm || (!roe && !!errors.bandMm)}>
            <div className="op-form__row">
              <Field name="carapaceWidthCm" label="Chiều rộng mai" error={errors.widthCm} hint="4–28 cm, lớn hơn chiều dài">
                <DecimalInput value={widthCm} onChange={typed(setWidthCm)} unit="cm" {...numberProps} /></Field>
              {!roe && band}
            </div>
          </OpMore>
        </>
      )}
      {conflicted && <div role="alert"><OpNote tone="warn">{refused ? errorMessage(save.error) : MEASUREMENT_CONFLICT}</OpNote></div>}
      {!conflicted && <ErrorNote error={save.error} />}
      <div className="op-formfoot">
        {conflicted && <OpBtn type="button" variant="ghost" onClick={onViewLatest}><RefreshCw size={15} /> Xem bản mới</OpBtn>}
        <OpBtn type="submit" variant="primary" disabled={!valid || save.isPending}><Ruler size={17} /> {save.isPending ? 'Đang ghi…' : 'Ghi số đo'}</OpBtn>
      </div>
    </FormErrors></form>
  )
}
