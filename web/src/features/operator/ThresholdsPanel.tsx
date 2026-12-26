/* Khoảng chỉ số nước của một Lô (GET/PUT /api/batches/{code}/production-thresholds). Mỗi lần đổi tạo một phiên bản mới.
   Theo BR-115 chỉ số nước chỉ để theo dõi: khoảng này chỉ dùng để đánh dấu dòng nhật ký nằm ngoài khoảng, không sinh cảnh báo.
   Thành phần là một khối gấp, đặt trong tab Nhật ký của Lô. */
import { useState } from 'react'
import { Save } from '../../shared/ui/icons'
import type { ProductionThresholdRequest, ProductionThresholdResponse, ProductionThresholdState } from '../../shared/api/api.gen'
import { ErrorNote, FormErrors, DecimalInput, Field, OpBtn, OpMore, formatDateTime, useGet, useSend } from '../../shared/ui/console'

type Draft = Omit<ProductionThresholdRequest, 'expectedVersionNo'>

function ThresholdForm({ code, state }: { code: string; state: ProductionThresholdState }) {
  const c = state.current
  const [f, setF] = useState<Draft>({
    phMin: c?.phMin ?? null, phMax: c?.phMax ?? null, waterTempMinC: c?.waterTempMinC ?? null, waterTempMaxC: c?.waterTempMaxC ?? null,
    salinityMinPpt: c?.salinityMinPpt ?? null, salinityMaxPpt: c?.salinityMaxPpt ?? null,
  })
  const save = useSend<ProductionThresholdResponse, ProductionThresholdRequest>('put', `/api/batches/${encodeURIComponent(code)}/production-thresholds`, {
    success: 'Đã lưu khoảng chỉ số nước.', quietError: true,
  })
  const set = (key: keyof Draft) => (value: number | null) => setF((old) => ({ ...old, [key]: value }))
  const complete = Object.values(f).every((v) => v !== null)
  const ordered = (f.phMin ?? 0) <= (f.phMax ?? 0) && (f.waterTempMinC ?? 0) <= (f.waterTempMaxC ?? 0) && (f.salinityMinPpt ?? 0) <= (f.salinityMaxPpt ?? 0)
  const disabled = !state.canConfigure

  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (complete && ordered) save.mutate({ expectedVersionNo: c?.versionNo ?? 0, ...f }) }}><FormErrors error={save.error}>
      {c && <small className="rd-muted">Đang áp dụng phiên bản #{c.versionNo} · cập nhật {formatDateTime(c.createdAt)}</small>}
      <div className="op-form__row">
        <Field name="phMin" label="pH từ"><DecimalInput sm value={f.phMin} disabled={disabled} onChange={set('phMin')} /></Field>
        <Field name="phMax" label="pH đến"><DecimalInput sm value={f.phMax} disabled={disabled} onChange={set('phMax')} /></Field>
        <Field name="waterTempMinC" label="Nhiệt độ từ"><DecimalInput sm unit="°C" value={f.waterTempMinC} disabled={disabled} onChange={set('waterTempMinC')} /></Field>
        <Field name="waterTempMaxC" label="Nhiệt độ đến"><DecimalInput sm unit="°C" value={f.waterTempMaxC} disabled={disabled} onChange={set('waterTempMaxC')} /></Field>
        <Field name="salinityMinPpt" label="Độ mặn từ"><DecimalInput sm unit="‰" value={f.salinityMinPpt} disabled={disabled} onChange={set('salinityMinPpt')} /></Field>
        <Field name="salinityMaxPpt" label="Độ mặn đến"><DecimalInput sm unit="‰" value={f.salinityMaxPpt} disabled={disabled} onChange={set('salinityMaxPpt')} /></Field>
      </div>
      <ErrorNote error={save.error} />
      {state.canConfigure && (
        <div className="op-formfoot">
          {complete && !ordered && <span className="op-warn" style={{ fontSize: 14, marginRight: 'auto' }}>Số “từ” phải nhỏ hơn số “đến”</span>}
          <OpBtn type="submit" variant="ghost" disabled={!complete || !ordered || save.isPending}><Save size={15} /> {save.isPending ? 'Đang lưu…' : 'Lưu khoảng'}</OpBtn>
        </div>
      )}
    </FormErrors></form>
  )
}

export default function ThresholdsPanel({ code }: { code: string }) {
  const state = useGet<ProductionThresholdState>(`/api/batches/${encodeURIComponent(code)}/production-thresholds`)
  if (!state.data) return null
  return (
    <OpMore label={state.data.current ? `Khoảng chỉ số nước để đối chiếu · Phiên bản #${state.data.current.versionNo}` : 'Đặt khoảng chỉ số nước để đối chiếu'}>
      <ThresholdForm key={state.data.current?.versionNo ?? 0} code={code} state={state.data} />
    </OpMore>
  )
}
