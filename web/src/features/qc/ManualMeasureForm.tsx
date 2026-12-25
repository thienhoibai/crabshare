/* Biểu mẫu số đo của đúng một con đang cân tay: nhập lần đầu (lượt Open) hoặc đo lại (cùng lượt, nạp sẵn số đã lưu).
   POST /api/measurement-sessions/{no}/values lưu số đo và trả đề xuất; việc lưu không bao giờ kèm duyệt.
   Mất phản hồi thì đọc lại GET …/measurements trước khi cho gửi lần nữa, để không sinh thêm phiên bản.
   Số đo gửi kèm phiên bản đề xuất lúc mở biểu mẫu; bản đó đổi ở cửa sổ khác thì khoá lưu, giữ số đang nhập cho tới khi QC xem bản mới. */
import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { MeasurementValuesRequest, SessionMeasurementsResponse } from '../../shared/api/api.gen'
import { ErrorNote, FormErrors, DecimalInput, Field, OpBtn, OpMore, OpNote, errorMessage, http } from '../../shared/ui/console'
import { RefreshCw } from '../../shared/ui/icons'
import { ManualWarnings, manualErrors } from '../operator/sales/SessionPanel'
import { isConflict, isUncertain } from './decisionSend'
import {
  MEASUREMENT_CONFLICT, VALUE_KEYS, isLocked, latestValues, lockedDecision, valuesRecorded, versionKeys, type ManualLock, type ValueKey, type Values,
} from './manualGrading'

const shown = (value: number | null) => (value === null ? '' : String(value).replace('.', ','))

const FIELDS: Record<ValueKey, { label: string; unit: string; hint: string }> = {
  weightG: { label: 'Khối lượng', unit: 'g', hint: '30–1.500 g' },
  carapaceLengthCm: { label: 'Chiều dài mai', unit: 'cm', hint: '3–20 cm' },
  carapaceWidthCm: { label: 'Chiều rộng mai', unit: 'cm', hint: '4–28 cm, lớn hơn chiều dài' },
  edgeBandMm: { label: 'Dải mép khi soi đỏ', unit: 'mm', hint: '0–20 mm' },
}

export const measurementsPath = (sessionNo: string) => `/api/measurement-sessions/${encodeURIComponent(sessionNo)}/measurements`

export function ManualMeasureForm({ lock, data, needsBand, focus = 'weightG', conflict, onViewLatest, onSaved, onRefused, onDirty, onBusy, children }: {
  lock: ManualLock
  data: SessionMeasurementsResponse
  /** Quy tắc của lô có dùng dải mép: mở sẵn phần số đo bổ sung. */
  needsBand: boolean
  focus?: ValueKey
  /** Đề xuất của con này đã khác bản lúc mở biểu mẫu. */
  conflict: boolean
  /** Bỏ số đang nhập để xem bản mới nhất. */
  onViewLatest: () => void
  /** Máy chủ đã ghi; phản hồi đầy đủ gồm đề xuất mới. */
  onSaved: (res: SessionMeasurementsResponse) => void
  onRefused: () => void
  onDirty: (dirty: boolean) => void
  /** locked: chưa được thao tác gì khác trên thẻ (gồm cả lúc chưa rõ kết quả); sending: đang gửi hoặc đang đọc lại. */
  onBusy: (locked: boolean, sending: boolean) => void
  /** Nút phụ cạnh nút chính: Hủy lượt hoặc Bỏ sửa. */
  children?: ReactNode
}) {
  const queryClient = useQueryClient()
  // Số đã lưu và đề xuất đang xem tính tại lúc mở biểu mẫu; lần tự tải lại sau đó không đổi số đang nhập.
  const [first] = useState(() => data.session.status === 'Open')
  const [saved] = useState<Values>(() => latestValues(data))
  const [before] = useState(() => lockedDecision(data, lock))
  const [values, setValues] = useState<Values>(saved)
  const [raw, setRaw] = useState<Record<ValueKey, string>>(() => ({
    weightG: shown(saved.weightG), carapaceLengthCm: shown(saved.carapaceLengthCm), carapaceWidthCm: shown(saved.carapaceWidthCm), edgeBandMm: shown(saved.edgeBandMm),
  }))
  const [extraOpen, setExtraOpen] = useState(needsBand || saved.carapaceWidthCm !== null || saved.edgeBandMm !== null)
  const [tried, setTried] = useState(false)
  const [phase, setPhase] = useState<'idle' | 'sending' | 'checking' | 'unknown'>('idle')
  const [error, setError] = useState<unknown>(null)
  const [note, setNote] = useState<string | null>(null)
  /** Lý do máy chủ từ chối vì bản đã đổi. */
  const [refused, setRefused] = useState<string | null>(null)
  const gate = useRef(false)
  const sent = useRef<MeasurementValuesRequest>({})
  const formRef = useRef<HTMLFormElement>(null)

  const ranges = manualErrors({ weightG: values.weightG, lengthCm: values.carapaceLengthCm, widthCm: values.carapaceWidthCm, bandMm: values.edgeBandMm })
  const rangeOf: Record<ValueKey, string | undefined> = {
    weightG: ranges.weightG, carapaceLengthCm: ranges.lengthCm, carapaceWidthCm: ranges.widthCm, edgeBandMm: ranges.bandMm,
  }
  const errorOf = (key: ValueKey): string | undefined => {
    if (raw[key] !== '' && values[key] === null) return 'Số chưa đúng, nhập dạng 8,2.'
    // Máy chủ chỉ ghi thêm số đo, bỏ trống không xoá được số đã lưu.
    if (raw[key] === '' && saved[key] !== null) return 'Nhập giá trị thay thế hoặc bỏ sửa.'
    if (key === 'weightG' && first && tried && values.weightG === null) return 'Nhập khối lượng cân được.'
    return rangeOf[key]
  }
  const changed = VALUE_KEYS.filter((key) => values[key] !== null && values[key] !== saved[key])
  const dirty = VALUE_KEYS.some((key) => values[key] !== saved[key] || (raw[key] !== '' && values[key] === null))
  const locked = phase !== 'idle'
  // Đang gửi thì bản mới có thể chính là số của mình: chỉ xét xung đột khi không có gì đang bay.
  const conflicted = refused !== null || (conflict && phase === 'idle')

  useEffect(() => { onDirty(dirty); return () => onDirty(false) }, [dirty, onDirty])
  const sending = phase === 'sending' || phase === 'checking'
  useEffect(() => { onBusy(locked, sending); return () => onBusy(false, false) }, [locked, sending, onBusy])

  const inputs = () => [...(formRef.current?.querySelectorAll<HTMLInputElement>('input[data-value]') ?? [])]
  const focusOn = (key: ValueKey) => window.requestAnimationFrame(() => {
    const input = inputs().find((i) => i.dataset.value === key)
    // QC có thể đã tự gập phần bổ sung; mở lại để thấy ô cần sửa.
    const box = input?.closest('details')
    if (box) box.open = true
    input?.focus()
  })
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { focusOn(focus) }, [])

  /** Enter chỉ sang ô chính còn trống kế tiếp; hết ô trống thì xem đề xuất. Không có đường nào từ ô số tới nút duyệt. */
  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key !== 'Enter') return
    const all = inputs()
    const next = all.slice(all.indexOf(e.currentTarget) + 1).find((i) => i.value === '' && i.dataset.main === 'true' && !i.closest('details:not([open])'))
    if (next) { e.preventDefault(); next.focus() }
  }

  const accept = (res: SessionMeasurementsResponse) => {
    gate.current = true
    queryClient.setQueryData([measurementsPath(lock.sessionNo), undefined], res)
    void queryClient.invalidateQueries()
    onSaved(res)
  }

  const recheck = async () => {
    setPhase('checking')
    setNote(null)
    try {
      const real = (await http.get<SessionMeasurementsResponse>(measurementsPath(lock.sessionNo))).data
      const now = lockedDecision(real, lock)
      if (valuesRecorded(real, lock, sent.current, before?.decisionNo ?? null)) return accept(real)
      if (!isLocked(real.session, lock) || !['Open', 'Measured'].includes(real.session.status) || (now?.decisionNo ?? null) !== (before?.decisionNo ?? null)) {
        // Lượt đã bị huỷ hoặc có người ghi số khác: để thẻ hiện trạng thái thật.
        queryClient.setQueryData([measurementsPath(lock.sessionNo), undefined], real)
        setRefused(MEASUREMENT_CONFLICT)
        setPhase('idle')
        return onRefused()
      }
      gate.current = false
      setPhase('idle')
      setNote('Mất kết nối và máy chủ chưa ghi số đo này. Kiểm lại số rồi bấm Xem đề xuất lần nữa.')
    } catch {
      setPhase('unknown')
      setNote('Mất kết nối, chưa rõ máy chủ đã ghi số đo hay chưa. Bấm Kiểm tra lại trước khi làm tiếp.')
    }
  }

  const save = async () => {
    if (gate.current) return
    gate.current = true
    const pick = (key: ValueKey) => (changed.includes(key) ? values[key] : null)
    const body: MeasurementValuesRequest = {
      weightG: pick('weightG'), carapaceLengthCm: pick('carapaceLengthCm'), carapaceWidthCm: pick('carapaceWidthCm'), edgeBandMm: pick('edgeBandMm'),
      ...versionKeys(before),
    }
    sent.current = body
    setPhase('sending')
    setError(null)
    setNote(null)
    try {
      const res = (await http.post<SessionMeasurementsResponse>(`/api/measurement-sessions/${encodeURIComponent(lock.sessionNo)}/values`, body)).data
      // Phản hồi của lượt khác thì không dùng; đọc lại đúng lượt này.
      if (isLocked(res.session, lock)) accept(res)
      else void recheck()
    } catch (failure) {
      if (isUncertain(failure)) return void recheck()
      gate.current = false
      setPhase('idle')
      if (isConflict(failure)) setRefused(errorMessage(failure))
      else setError(failure)
      onRefused()
    }
  }

  const submit = () => {
    if (locked || conflicted) return
    setTried(true)
    const bad = VALUE_KEYS.find((key) => errorOf(key)) ?? (first && values.weightG === null ? 'weightG' as const : undefined)
    if (bad) return focusOn(bad)
    if (changed.length > 0) void save()
  }

  const input = (key: ValueKey, main = true) => (
    <Field name={key} key={key} label={FIELDS[key].label} required={key === 'weightG' && first} error={errorOf(key)} hint={FIELDS[key].hint}>
      <DecimalInput
        value={values[key]} unit={FIELDS[key].unit} maxLength={8} autoComplete="off" enterKeyHint="next" disabled={locked}
        data-value={key} data-main={main} aria-invalid={!!errorOf(key)} onKeyDown={onKeyDown}
        onInput={(e) => {
          const text = e.currentTarget.value.replace(/[^\d.,-]/g, '')
          setRaw((r) => ({ ...r, [key]: text }))
          // Đã nhập ở phần bổ sung thì giữ phần đó mở, kể cả khi xoá để gõ lại.
          if (key === 'carapaceWidthCm' || key === 'edgeBandMm') setExtraOpen(true)
        }}
        onChange={(value) => setValues((v) => ({ ...v, [key]: value }))}
      />
    </Field>
  )

  return (
    <form ref={formRef} className="op-form" noValidate onSubmit={(e) => { e.preventDefault(); submit() }}><FormErrors error={error}>
      <div className="op-form__row qc-measure">
        {input('weightG')}
        {input('carapaceLengthCm')}
      </div>
      <ManualWarnings weightG={values.weightG} lengthCm={values.carapaceLengthCm} />
      <OpMore label="Số đo bổ sung" defaultOpen={extraOpen}>
        <div className="op-form__row">
          {needsBand && input('edgeBandMm')}
          {input('carapaceWidthCm', false)}
          {!needsBand && input('edgeBandMm', false)}
        </div>
      </OpMore>
      {phase === 'checking' && <OpNote tone="info">Mất phản hồi, đang đọc lại từ máy chủ…</OpNote>}
      {note && <div role="alert"><OpNote tone="warn">{note}</OpNote></div>}
      {conflicted && <div role="alert"><OpNote tone="warn">{refused ?? MEASUREMENT_CONFLICT}</OpNote></div>}
      <ErrorNote error={error} />
      <div className="qc-acts">
        {phase === 'unknown'
          ? <OpBtn key="recheck" type="button" onClick={() => void recheck()}><RefreshCw size={17} /> Kiểm tra lại</OpBtn>
          : <OpBtn key="propose" type="submit" disabled={locked || conflicted || (!first && !dirty)}>{phase === 'sending' ? 'Đang lưu…' : 'Xem đề xuất'}</OpBtn>}
        {conflicted && <OpBtn key="latest" type="button" onClick={onViewLatest}><RefreshCw size={16} /> Xem bản mới</OpBtn>}
        {children}
      </div>
    </FormErrors></form>
  )
}
