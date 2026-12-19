/* Lượt đo một con cua (BR-151, BR-153, BR-224, BR-226), dùng khi đứng ở trạm: chọn cua, mở lượt đo, xem kết quả.
   Số đo chi tiết, kết quả AI và giờ giấc gấp lại; ô nhập thước kẹp tự mở khi đề xuất bị giữ vì ảnh hoặc AI.
   POST /api/measurement-sessions, GET /api/measurement-sessions/{no}/measurements, /images/{white|red}, POST /cancel, /values, /process. */
import { useState } from 'react'
import { Ban, RefreshCw, Ruler, Scale } from '../../../shared/ui/icons'
import type {
  BatchResponse, CrabUnitResponse, DeviceResponse, GradeDecisionResponse, MeasurementValuesRequest, OpenSessionRequest, PagedResultOfSessionResponse,
  SessionMeasurementsResponse, SessionResponse,
} from '../../../shared/api/api.gen'
import { errorMessage, http } from '../../../shared/api/http'
import {
  AuthImage, Checkbox, DecimalInput, Field, OpBadge, OpBtn, OpNote, OpConfirm, OpFlow, OpKv, OpMore, OpPanel, OpTable, QueryView, Select, StatusBadge,
  formatDateTime, label, useGet, useSend, type FlowStep,
} from '../../../shared/ui/console'
import { enc, fmtNum } from './common'
import './sales.css'
import { useSizeName } from '../../../shared/api/useSizeName'
import { belowReason, fmtC, qualityAxis } from '../../../shared/harvest/quality'

/** Lý do giữ lại mà người nuôi tự gỡ được bằng thước kẹp. */
const CALIPER_HOLDS = ['CaliperRequired', 'ImageQuality', 'LowConfidence']

/** Chọn cua và mở lượt đo. Mặc định đo bằng trạm; đo tay và đổi trạm nằm trong "Tuỳ chọn thêm". */
export function OpenSessionForm({ batch, measured, onOpened }: {
  batch: BatchResponse
  /** Mã các con đã có đề xuất phân hạng hiện hành. */
  measured: Set<string>
  onOpened: (sessionNo: string) => void
}) {
  const crabs = useGet<CrabUnitResponse[]>(`/api/batches/${enc(batch.batchCode)}/crab-units`, { status: batch.hasHolding ? 'Holding' : 'Received' })
  const openList = useGet<PagedResultOfSessionResponse>(`/api/batches/${enc(batch.batchCode)}/measurement-sessions`, { status: 'Open', pageSize: 100 })
  const devices = useGet<DeviceResponse[]>('/api/operators/me/devices')
  const stations = (devices.data ?? []).filter((d) => d.deviceType === 'Station' && d.status !== 'Removed')
  const [byHand, setByHand] = useState(false)
  const [station, setStation] = useState('')
  const [crabCode, setCrabCode] = useState('')
  const [switching, setSwitching] = useState(false)
  const [switchError, setSwitchError] = useState<unknown>(null)
  const open = useSend<SessionResponse, OpenSessionRequest>('post', '/api/measurement-sessions', {
    onSuccess: (s) => { setCrabCode(''); onOpened(s.sessionNo) },
  })
  const noStation = devices.isSuccess && stations.length === 0
  const manual = byHand || noStation
  const stationCode = station || stations[0]?.deviceCode || ''
  const openOf = new Map((openList.data?.items ?? []).map((s) => [s.crabCode, s]))
  const sorted = [...(crabs.data ?? [])].sort((a, b) => Number(measured.has(a.crabCode)) - Number(measured.has(b.crabCode)))
  // Mặc định chọn sẵn con kế tiếp chưa đo và chưa có lượt mở; người nuôi vẫn đổi được.
  const next = sorted.find((c) => !measured.has(c.crabCode) && !openOf.has(c.crabCode))?.crabCode ?? ''
  const chosen = crabCode || next
  const existing = chosen ? openOf.get(chosen) : undefined
  const sameWay = !!existing && (manual ? existing.procedure === 'Manual' : existing.procedure === 'Station' && existing.stationCode === stationCode)
  const target = manual ? 'đo tay' : `trạm ${stationCode}`
  const valid = !!chosen && (manual || !!stationCode)
  const busy = open.isPending || switching
  const request: OpenSessionRequest = { crabCode: chosen, procedure: manual ? 'Manual' : 'Station', stationCode: manual ? null : stationCode }

  const submit = async () => {
    if (!valid || busy) return
    if (existing && sameWay) { setCrabCode(''); onOpened(existing.sessionNo); return }
    if (existing) {
      // Đổi cách đo: huỷ lượt đang mở của con này rồi mở lượt mới bằng trạm hoặc đo tay đã chọn.
      setSwitching(true)
      setSwitchError(null)
      try { await http.post(`/api/measurement-sessions/${enc(existing.sessionNo)}/cancel`) } catch (e) { setSwitchError(e); return } finally { setSwitching(false) }
    }
    open.mutate(request)
  }

  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); void submit() }}>
      <Field label={`Con cua cần đo (còn ${sorted.filter((c) => !measured.has(c.crabCode)).length} con chưa đo)`}
        hint={noStation ? 'Chưa có trạm đo, sẽ đo tay' : crabCode ? undefined : next ? 'Đã chọn sẵn con kế tiếp chưa đo, có thể đổi.' : undefined}>
        <Select value={chosen} onChange={(e) => setCrabCode(e.target.value)} required>
          <option value="">Chọn mã cua</option>
          {sorted.map((c) => (
            <option key={c.crabCode} value={c.crabCode}>
              {c.crabCode}{c.currentSlotCode ? ` · hộp ${c.currentSlotCode}` : ''}{openOf.has(c.crabCode) ? ' · đang đo' : measured.has(c.crabCode) ? ' · đã đo' : ''}
            </option>
          ))}
        </Select>
      </Field>
      {existing && !sameWay && <OpNote tone="warn">
        Con {existing.crabCode} đang có lượt đo {existing.procedure === 'Manual' ? 'tay' : `ở trạm ${existing.stationCode ?? ''}`}. Bấm nút dưới để huỷ lượt đó và đo bằng {target}.
      </OpNote>}
      {switchError != null && <OpNote tone="danger">Không huỷ được lượt đang mở: {errorMessage(switchError)}</OpNote>}
      <OpBtn type="submit" full disabled={!valid || busy}>
        <Scale size={17} /> {busy ? 'Đang mở…'
          : existing ? (sameWay ? 'Tiếp tục lượt đo đang mở' : `Chuyển lượt đo sang ${target}`)
          : manual ? 'Mở lượt đo tay' : `Mở lượt đo ở trạm ${stationCode}`}
      </OpBtn>
      {!noStation && (
        <OpMore label="Tuỳ chọn thêm" defaultOpen={byHand}>
          <div className="op-form">
            {stations.length > 1 && !byHand && (
              <Field label="Trạm đo">
                <Select value={stationCode} onChange={(e) => setStation(e.target.value)}>
                  {stations.map((d) => <option key={d.deviceCode} value={d.deviceCode}>{d.deviceCode} · {label('device', d.status)}</option>)}
                </Select>
              </Field>
            )}
            <Checkbox checked={byHand} onChange={setByHand}>Đo tay bằng cân và thước kẹp</Checkbox>
          </div>
        </OpMore>
      )}
    </form>
  )
}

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
export function SessionView({ sessionNo, roe, crabType, onClose }: { sessionNo: string; /** Cua gạch cần thêm số đo dải mép khi soi đỏ. */ roe: boolean; crabType?: string; onClose: () => void }) {
  const path = `/api/measurement-sessions/${enc(sessionNo)}`
  const data = useGet<SessionMeasurementsResponse>(`${path}/measurements`, undefined, {
    refetchInterval: (q) => (waitingFor(q.state.data?.session.status) ? 4000 : false),
  })
  const [cancelling, setCancelling] = useState(false)
  const cancel = useSend<SessionResponse, void>('post', `${path}/cancel`, { success: 'Đã huỷ lượt đo.', quietError: true, onSuccess: () => setCancelling(false) })
  const reprocess = useSend<SessionMeasurementsResponse, void>('post', `${path}/process`, { success: 'Đã xử lý lại lượt đo.' })

  return (
    <QueryView query={data}>
      {({ session: s, values, inferences, decision }) => {
        const manual = s.procedure === 'Manual'
        const canEnter = manual ? s.status === 'Open' || s.status === 'Measured' : s.status === 'Measured'
        const needCaliper = !!decision && decision.holdReasons.some((r) => CALIPER_HOLDS.includes(r))
        const form = <ManualValuesForm key={`${s.sessionNo}-${values.length}`} session={s} roe={roe} />
        return (
          <OpPanel
            accent
            title={`Cua ${s.crabCode}`}
            action={<span className="op-inline"><StatusBadge kind="session" value={s.status} /><OpBtn sm variant="ghost" onClick={onClose}>Đóng</OpBtn></span>}
          >
            {decision ? <Result d={decision} weightG={s.weightG} crabType={crabType} /> : s.status !== 'Cancelled' && <OpFlow steps={waitingSteps(s)} />}

            {(s.hasWhiteImage || s.hasRedImage) && (
              <div className="op-thumbs">
                {s.hasWhiteImage && <figure><AuthImage path={`${path}/images/white`} alt={`Ảnh đèn trắng của ${s.crabCode}`} /><figcaption>Đèn trắng</figcaption></figure>}
                {s.hasRedImage && <figure><AuthImage path={`${path}/images/red`} alt={`Ảnh soi đỏ của ${s.crabCode}`} /><figcaption>Soi đỏ</figcaption></figure>}
              </div>
            )}

            {canEnter && (manual && s.status === 'Open'
              ? form
              : <OpMore label={manual ? 'Sửa số đo tay' : 'Bổ sung số đo thước kẹp'} defaultOpen={needCaliper}>{form}</OpMore>)}

            {(values.length > 0 || inferences.length > 0) && (
              <OpMore label="Số đo chi tiết" count={values.length}>
                <div className="op-stack">
                  <OpKv items={[
                    { label: 'Lượt đo', value: <span className="op-mono">{s.sessionNo}</span> },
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

            {waitingFor(s.status) && (
              <div className="op-formfoot">
                {s.status === 'Received' && <OpBtn sm variant="ghost" onClick={() => reprocess.mutate()} disabled={reprocess.isPending}><RefreshCw size={15} /> Xử lý lại</OpBtn>}
                {s.status === 'Open' && <OpBtn sm variant="ghost" onClick={() => { cancel.reset(); setCancelling(true) }}><Ban size={15} /> Huỷ lượt đo</OpBtn>}
              </div>
            )}

            {cancelling && (
              <OpConfirm
                title="Huỷ lượt đo"
                sub={`Cua ${s.crabCode}`}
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

/** Nhập số đo tay: lượt đo tay cần khối lượng trước; lượt đo bằng trạm chỉ bổ sung số thước kẹp. */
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

function ManualValuesForm({ session, roe }: { session: SessionResponse; roe: boolean }) {
  const manual = session.procedure === 'Manual'
  const [weightG, setWeightG] = useState<number | null>(null)
  const [lengthCm, setLengthCm] = useState<number | null>(null)
  const [widthCm, setWidthCm] = useState<number | null>(null)
  const [bandMm, setBandMm] = useState<number | null>(null)
  const save = useSend<SessionMeasurementsResponse, MeasurementValuesRequest>('post', `/api/measurement-sessions/${enc(session.sessionNo)}/values`, {
    success: 'Đã ghi số đo.',
  })
  const needWeight = manual && session.status === 'Open'
  const errors = {
    weightG: rangeError(weightG, MANUAL_LIMITS.weightG),
    lengthCm: rangeError(lengthCm, MANUAL_LIMITS.lengthCm),
    widthCm: rangeError(widthCm, MANUAL_LIMITS.widthCm)
      ?? (widthCm !== null && lengthCm !== null && widthCm <= lengthCm ? 'Mai cua bùn rộng hơn dài: chiều rộng phải lớn hơn chiều dài mai.' : undefined),
    bandMm: rangeError(bandMm, MANUAL_LIMITS.bandMm),
  }
  const hasError = Object.values(errors).some(Boolean)
  // Hệ số béo C = W / CL³ của cua thực tế thường quanh 0,4–1,2; lệch xa là dấu hiệu gõ nhầm đơn vị.
  // Khớp GradeEngine: trên 1.000 g hoặc C ngoài 0,4–2 thì gắn cờ khối lượng bất thường.
  const condition = weightG !== null && lengthCm !== null && !errors.weightG && !errors.lengthCm ? weightG / lengthCm ** 3 : null
  const conditionOff = condition !== null && (condition < 0.4 || condition > 2)
  const heavy = weightG !== null && !errors.weightG && weightG > 1000
  const any = weightG !== null || lengthCm !== null || widthCm !== null || bandMm !== null
  const valid = any && !hasError && (!needWeight || weightG !== null)
  const numberProps = { maxLength: 8 }
  const band = <Field label="Dải mép khi soi đỏ" error={errors.bandMm} hint="0–20 mm">
    <DecimalInput value={bandMm} onChange={setBandMm} unit="mm" {...numberProps} /></Field>

  return (
    <form
      className="op-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        if (valid) save.mutate({ weightG: manual ? weightG : null, carapaceLengthCm: lengthCm, carapaceWidthCm: widthCm, edgeBandMm: bandMm })
      }}
    >
      <div className="op-form__row">
        {manual && <Field label="Khối lượng cân tay" required={needWeight} error={errors.weightG} hint="30–1.500 g">
          <DecimalInput value={weightG} onChange={setWeightG} unit="g" {...numberProps} /></Field>}
        <Field label="Chiều dài mai" error={errors.lengthCm} hint="3–20 cm">
          <DecimalInput value={lengthCm} onChange={setLengthCm} unit="cm" {...numberProps} /></Field>
        {roe && band}
      </div>
      {conditionOff && <OpNote tone="warn">
        Khối lượng và chiều dài mai không khớp nhau (hệ số béo {condition!.toLocaleString('vi-VN', { maximumFractionDigits: 2 })}). Kiểm tra lại đơn vị g và cm trước khi ghi. Nếu vẫn ghi, kết quả sẽ gắn cờ khối lượng bất thường để kiểm phẩm cân lại.
      </OpNote>}
      {heavy && !conditionOff && <OpNote tone="warn">
        Cua thương phẩm hiếm khi nặng hơn 1.000 g. Cân lại cho chắc; nếu vẫn ghi, kết quả sẽ gắn cờ khối lượng bất thường để kiểm phẩm cân lại.
      </OpNote>}
      <OpMore label="Tuỳ chọn thêm" defaultOpen={!!errors.widthCm || (!roe && !!errors.bandMm)}>
        <div className="op-form__row">
          <Field label="Chiều rộng mai" error={errors.widthCm} hint="4–28 cm, lớn hơn chiều dài">
            <DecimalInput value={widthCm} onChange={setWidthCm} unit="cm" {...numberProps} /></Field>
          {!roe && band}
        </div>
      </OpMore>
      <div className="op-formfoot">
        <OpBtn type="submit" variant="ink" disabled={!valid || save.isPending}><Ruler size={17} /> {save.isPending ? 'Đang ghi…' : 'Ghi số đo'}</OpBtn>
      </div>
    </form>
  )
}
