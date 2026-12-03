import { useMemo, useState } from 'react'
import { ArrowLeft, ArrowRight, Check, Grid3x3, Layers, Sparkles } from 'lucide-react'
import {
  Field, Input, NumberInput, OpBtn, OpModal, OpNote, RadioCards, Select, errorMessage, useSend,
} from '../../../shared/ui/console'
import type {
  BoxLayoutItem, HorizontalDir, NumberOrder, NumberScope, VerticalDir, WizardBoxesRequest, WizardBoxesResponse, WizardMode,
  WizardRowRequest,
} from './boxTypes'
import { formatSlotNumber, suggestNextSlotNumber } from './numberingEngine'

interface Props {
  existingSlots: readonly BoxLayoutItem[]
  approvedCapacity: number
  layoutVersion: string
  onCreated: (res: WizardBoxesResponse) => void
  onClose: () => void
}

function defaultRows(existingSlots: readonly BoxLayoutItem[], mode: WizardMode, rowCount: number, racksPerRow: number, tiers: number, cols: number): WizardRowRequest[] {
  const existingRows = new Map<string, number>()
  for (const s of existingSlots) {
    if (!s.rowCode || !s.rackNo) continue
    const key = s.rowCode.toUpperCase()
    existingRows.set(key, Math.max(existingRows.get(key) ?? 0, s.rackNo))
  }

  let startLetterCode = 65 // 'A'
  if (mode === 'Append' && existingRows.size > 0) {
    // Gợi ý bắt đầu sau chữ cái dãy cuối cùng hiện có.
    const maxChar = [...existingRows.keys()]
      .filter((k) => /^[A-Z]$/.test(k))
      .map((k) => k.charCodeAt(0))
      .reduce((m, c) => Math.max(m, c), 64)
    startLetterCode = Math.min(90, maxChar + 1)
  }

  return Array.from({ length: Math.max(1, Math.min(26, rowCount)) }, (_, idx) => {
    const code = String.fromCharCode(Math.min(90, startLetterCode + idx))
    const startRack = mode === 'Append' ? (existingRows.get(code) ?? 0) + 1 : 1
    return {
      rowCode: code,
      rackCount: racksPerRow,
      startRackNo: startRack,
      tiersPerRack: tiers,
      columnsPerTier: cols,
    }
  })
}

export default function RackWizardModal({ existingSlots, approvedCapacity, layoutVersion, onCreated, onClose }: Props) {
  const hasExisting = existingSlots.length > 0
  const hasOccupied = existingSlots.some((s) => s.status === 'Occupied')
  const [step, setStep] = useState<'config' | 'preview'>('config')
  const [mode, setMode] = useState<WizardMode>(hasExisting ? 'Append' : 'Create')
  const [rowCount, setRowCount] = useState<number | null>(hasExisting ? 1 : 4)
  const [racksPerRow, setRacksPerRow] = useState<number | null>(3)
  const [tiersPerRack, setTiersPerRack] = useState<number | null>(5)
  const [columnsPerTier, setColumnsPerTier] = useState<number | null>(5)
  const [customPerRow, setCustomPerRow] = useState(false)
  const [customRows, setCustomRows] = useState<WizardRowRequest[]>(() => defaultRows(existingSlots, hasExisting ? 'Append' : 'Create', hasExisting ? 1 : 4, 3, 5, 5))

  const [autoNumberEnabled, setAutoNumberEnabled] = useState(true)
  const [startFrom, setStartFrom] = useState<number | null>(() => (hasExisting ? suggestNextSlotNumber(existingSlots) : 1))
  const [width, setWidth] = useState<number>(1)
  const [scope, setScope] = useState<NumberScope>('Farm')
  const [order, setOrder] = useState<NumberOrder>('RowFirst')
  const [horizontal, setHorizontal] = useState<HorizontalDir>('LeftToRight')
  const [vertical, setVertical] = useState<VerticalDir>('TopToBottom')
  const [prefix, setPrefix] = useState('')

  const wizard = useSend<WizardBoxesResponse, WizardBoxesRequest>('post', '/api/boxes/wizard', {
    success: (r) => `Đã dựng xong ${r.created.toLocaleString('vi-VN')} ô hộp nuôi (tổng ${r.total.toLocaleString('vi-VN')} ô).`,
    onSuccess: (r) => {
      onCreated(r)
      onClose()
    },
    quietError: true,
  })

  const effectiveRows = useMemo<WizardRowRequest[]>(() => {
    if (customPerRow) return customRows
    return defaultRows(
      existingSlots,
      mode,
      rowCount ?? 1,
      racksPerRow ?? 1,
      tiersPerRack ?? 1,
      columnsPerTier ?? 1,
    )
  }, [customPerRow, customRows, existingSlots, mode, rowCount, racksPerRow, tiersPerRack, columnsPerTier])

  const totalNew = useMemo(
    () => effectiveRows.reduce((sum, r) => sum + r.rackCount * r.tiersPerRack * r.columnsPerTier, 0),
    [effectiveRows],
  )
  const projectedTotal = (mode === 'Replace' ? 0 : existingSlots.length) + totalNew
  const overCapacity = projectedTotal > approvedCapacity
  const overBatchLimit = totalNew < 1 || totalNew > 5000

  const handleModeChange = (next: WizardMode) => {
    setMode(next)
    if (next === 'Append') {
      setStartFrom(suggestNextSlotNumber(existingSlots))
    } else if (next === 'Replace') {
      setStartFrom(1)
    }
    if (customPerRow) {
      setCustomRows(defaultRows(existingSlots, next, rowCount ?? 1, racksPerRow ?? 3, tiersPerRack ?? 5, columnsPerTier ?? 5))
    }
  }

  const toggleCustomPerRow = (on: boolean) => {
    if (on) {
      setCustomRows(defaultRows(existingSlots, mode, rowCount ?? 1, racksPerRow ?? 3, tiersPerRack ?? 5, columnsPerTier ?? 5))
    }
    setCustomPerRow(on)
  }

  const updateCustomRow = (idx: number, patch: Partial<WizardRowRequest>) => {
    setCustomRows((prev) => prev.map((r, i) => (i === idx ? { ...r, ...patch } : r)))
  }

  // Tạo lưới xem trước cho dãy đầu tiên (hiển thị tối đa 2 kệ để vừa mắt).
  const previewData = useMemo(() => {
    const firstRow = effectiveRows[0]
    if (!firstRow) return null
    const shownRacks = Math.min(firstRow.rackCount, 2)
    const tiers = Array.from({ length: firstRow.tiersPerRack }, (_, i) => firstRow.tiersPerRack - i) // Tầng cao ở trên
    const cols = Array.from({ length: firstRow.columnsPerTier }, (_, i) => i + 1)

    const sampleCodes = new Map<string, string>()
    if (autoNumberEnabled) {
      let counter = startFrom ?? 1
      const orderedRacks = Array.from({ length: firstRow.rackCount }, (_, i) => firstRow.startRackNo + i)
      const hRacks = horizontal === 'RightToLeft' ? [...orderedRacks].reverse() : orderedRacks
      const vTiers = vertical === 'BottomToTop'
        ? Array.from({ length: firstRow.tiersPerRack }, (_, i) => i + 1)
        : Array.from({ length: firstRow.tiersPerRack }, (_, i) => firstRow.tiersPerRack - i)
      const hCols = horizontal === 'RightToLeft' ? [...cols].reverse() : cols

      const prefixFor = (rackNo: number) => {
        const p = prefix.trim()
        if (scope === 'Row') return p ? `${p}${firstRow.rowCode}-` : `${firstRow.rowCode}-`
        if (scope === 'Rack') return p ? `${p}${firstRow.rowCode}${rackNo}-` : `${firstRow.rowCode}${rackNo}-`
        return p
      }

      if (scope === 'Rack') {
        for (const r of hRacks) {
          counter = startFrom ?? 1
          const p = prefixFor(r)
          if (order === 'ColFirst') {
            for (const c of hCols) for (const t of vTiers) sampleCodes.set(`${r}-${t}-${c}`, formatSlotNumber(counter++, width, p))
          } else {
            for (const t of vTiers) for (const c of hCols) sampleCodes.set(`${r}-${t}-${c}`, formatSlotNumber(counter++, width, p))
          }
        }
      } else {
        const p = prefixFor(firstRow.startRackNo)
        if (order === 'ColFirst') {
          for (const r of hRacks) for (const c of hCols) for (const t of vTiers) sampleCodes.set(`${r}-${t}-${c}`, formatSlotNumber(counter++, width, p))
        } else {
          for (const t of vTiers) for (const r of hRacks) for (const c of hCols) sampleCodes.set(`${r}-${t}-${c}`, formatSlotNumber(counter++, width, p))
        }
      }
    }

    return {
      rowCode: firstRow.rowCode,
      racks: Array.from({ length: shownRacks }, (_, i) => firstRow.startRackNo + i),
      totalRacksInRow: firstRow.rackCount,
      tiers,
      cols,
      sampleCodes,
    }
  }, [effectiveRows, autoNumberEnabled, startFrom, width, scope, order, horizontal, vertical, prefix])

  const rowCodeValid = effectiveRows.every((r) => /^[A-Za-z0-9_-]{1,10}$/.test(r.rowCode.trim()))
  const distinctRows = new Set(effectiveRows.map((r) => r.rowCode.trim().toUpperCase())).size === effectiveRows.length
  const canPreview = rowCodeValid && distinctRows && !overCapacity && !overBatchLimit && (!autoNumberEnabled || (startFrom !== null && startFrom >= 1))

  const submit = () => {
    wizard.mutate({
      mode,
      expectedLayoutVersion: layoutVersion || null,
      rows: effectiveRows.map((r) => ({ ...r, rowCode: r.rowCode.trim() })),
      autoNumber: autoNumberEnabled
        ? {
            startFrom: startFrom ?? 1,
            width,
            scope,
            order,
            horizontal,
            vertical,
            prefix: prefix.trim() || null,
          }
        : null,
    })
  }

  return (
    <OpModal
      title={step === 'config' ? 'Dựng sơ đồ kệ nuôi cua' : 'Xem trước sơ đồ kệ'}
      sub={step === 'config' ? 'Tạo khung Dãy · Kệ · Tầng · Cột theo đúng trại thật trong một lần' : `Kiểm tra lại trước khi tạo ${totalNew.toLocaleString('vi-VN')} ô`}
      onClose={onClose}
      wide
    >
      {step === 'config' ? (
        <div className="op-stack">
          {hasExisting && (
            <div className="op-field">
              <span className="op-label">Trại hiện đã có {existingSlots.length.toLocaleString('vi-VN')} ô hộp</span>
              <RadioCards<WizardMode>
                value={mode}
                onChange={handleModeChange}
                options={[
                  { value: 'Append', label: 'Thêm kệ / dãy mới', hint: 'Giữ nguyên toàn bộ hộp và cua hiện có' },
                  {
                    value: 'Replace',
                    label: 'Thay thế sơ đồ cũ',
                    hint: hasOccupied ? 'Bị khoá vì đang có hộp nuôi cua' : 'Xoá các ô trống cũ chưa dùng và dựng lại',
                    disabled: hasOccupied,
                  },
                ]}
              />
            </div>
          )}

          {!customPerRow ? (
            <div className="op-form__row">
              <Field label="Số dãy" required hint="Tự đặt tên A, B, C…">
                <NumberInput value={rowCount} max={26} onChange={(v) => setRowCount(v ? Math.max(1, v) : null)} />
              </Field>
              <Field label="Số kệ mỗi dãy" required>
                <NumberInput value={racksPerRow} max={50} onChange={(v) => setRacksPerRow(v ? Math.max(1, v) : null)} />
              </Field>
              <Field label="Số tầng mỗi kệ" required>
                <NumberInput value={tiersPerRack} max={30} onChange={(v) => setTiersPerRack(v ? Math.max(1, v) : null)} />
              </Field>
              <Field label="Số cột mỗi tầng" required>
                <NumberInput value={columnsPerTier} max={50} onChange={(v) => setColumnsPerTier(v ? Math.max(1, v) : null)} />
              </Field>
            </div>
          ) : (
            <div className="op-stack">
              <div className="op-inline" style={{ justifyContent: 'space-between' }}>
                <span className="op-label">Cấu hình riêng từng dãy</span>
                <OpBtn
                  type="button"
                  sm
                  variant="ghost"
                  onClick={() => {
                    const nextChar = String.fromCharCode(Math.min(90, 65 + customRows.length))
                    setCustomRows((prev) => [...prev, { rowCode: nextChar, rackCount: 3, startRackNo: 1, tiersPerRack: 5, columnsPerTier: 5 }])
                  }}
                >
                  + Thêm dãy
                </OpBtn>
              </div>
              {customRows.map((row, idx) => (
                <div key={idx} className="op-form__row" style={{ alignItems: 'end' }}>
                  <Field label="Tên dãy">
                    <Input value={row.rowCode} maxLength={10} onChange={(e) => updateCustomRow(idx, { rowCode: e.target.value })} />
                  </Field>
                  <Field label="Số kệ">
                    <NumberInput value={row.rackCount} max={50} onChange={(v) => updateCustomRow(idx, { rackCount: Math.max(1, v ?? 1) })} />
                  </Field>
                  <Field label="Kệ bắt đầu">
                    <NumberInput value={row.startRackNo} max={500} onChange={(v) => updateCustomRow(idx, { startRackNo: Math.max(1, v ?? 1) })} />
                  </Field>
                  <Field label="Số tầng">
                    <NumberInput value={row.tiersPerRack} max={30} onChange={(v) => updateCustomRow(idx, { tiersPerRack: Math.max(1, v ?? 1) })} />
                  </Field>
                  <Field label="Số cột">
                    <NumberInput value={row.columnsPerTier} max={50} onChange={(v) => updateCustomRow(idx, { columnsPerTier: Math.max(1, v ?? 1) })} />
                  </Field>
                  {customRows.length > 1 && (
                    <OpBtn type="button" sm variant="ghost" onClick={() => setCustomRows((prev) => prev.filter((_, i) => i !== idx))}>
                      Bỏ
                    </OpBtn>
                  )}
                </div>
              ))}
            </div>
          )}

          <label className="op-check">
            <input type="checkbox" checked={customPerRow} onChange={(e) => toggleCustomPerRow(e.target.checked)} />
            <span>Các dãy có số kệ hoặc kích thước khác nhau (tuỳ chỉnh từng dãy)</span>
          </label>

          <div className="op-wizard-summary">
            <div>
              <strong>Tổng số ô sẽ tạo: {totalNew.toLocaleString('vi-VN')} hộp</strong>
              {approvedCapacity < 1_000_000 && (
                <small> · Sau khi tạo: {projectedTotal.toLocaleString('vi-VN')} / {approvedCapacity.toLocaleString('vi-VN')} sức chứa được duyệt</small>
              )}
            </div>
            <span className="op-wizard-chips">
              {effectiveRows.map((r) => (
                <span key={r.rowCode} className="op-badge op-badge--info">
                  Dãy {r.rowCode}: {r.rackCount} kệ ({r.tiersPerRack}×{r.columnsPerTier})
                </span>
              ))}
            </span>
          </div>

          {!distinctRows && <OpNote tone="danger">Tên các dãy không được trùng nhau.</OpNote>}
          {overCapacity && (
            <OpNote tone="danger">
              Tổng số hộp ({projectedTotal.toLocaleString('vi-VN')}) vượt sức chứa đã duyệt ({approvedCapacity.toLocaleString('vi-VN')}). Hãy giảm số kệ hoặc cột.
            </OpNote>
          )}
          {overBatchLimit && <OpNote tone="danger">Mỗi lần dựng kệ tạo từ 1 đến 5.000 ô.</OpNote>}

          <div className="op-form__group">
            <label className="op-check">
              <input type="checkbox" checked={autoNumberEnabled} onChange={(e) => setAutoNumberEnabled(e.target.checked)} />
              <span><b>Đánh số hộp tự động luôn</b> (giúp có thể Tạo Lô P ngay; bỏ chọn nếu muốn tự kéo chọn đánh số trên sơ đồ 2D)</span>
            </label>

            {autoNumberEnabled && (
              <div className="op-stack" style={{ paddingLeft: 28 }}>
                <div className="op-form__row">
                  <Field label="Bắt đầu từ số">
                    <NumberInput value={startFrom} max={1_000_000} onChange={setStartFrom} />
                  </Field>
                  <Field label="Định dạng số">
                    <Select value={String(width)} onChange={(e) => setWidth(Number(e.target.value))}>
                      <option value="1">Số tự nhiên (1, 2, 3…)</option>
                      <option value="3">3 chữ số (001, 002…)</option>
                      <option value="4">4 chữ số (0001, 0002…)</option>
                    </Select>
                  </Field>
                  <Field label="Phạm vi đánh số">
                    <Select value={scope} onChange={(e) => setScope(e.target.value as NumberScope)}>
                      <option value="Farm">Liên tiếp toàn trại (1 → {totalNew})</option>
                      <option value="Row">Theo từng dãy (A-1, B-1…)</option>
                      <option value="Rack">Theo từng kệ (A1-1, A2-1…)</option>
                    </Select>
                  </Field>
                </div>
                <div className="op-form__row">
                  <Field label="Hướng ngang">
                    <Select value={horizontal} onChange={(e) => setHorizontal(e.target.value as HorizontalDir)}>
                      <option value="LeftToRight">Trái → Phải</option>
                      <option value="RightToLeft">Phải → Trái (như kệ ghép nối tiếp)</option>
                    </Select>
                  </Field>
                  <Field label="Hướng tầng">
                    <Select value={vertical} onChange={(e) => setVertical(e.target.value as VerticalDir)}>
                      <option value="TopToBottom">Từ tầng trên xuống tầng 1</option>
                      <option value="BottomToTop">Từ tầng 1 lên tầng trên</option>
                    </Select>
                  </Field>
                  <Field label="Thứ tự điền">
                    <Select value={order} onChange={(e) => setOrder(e.target.value as NumberOrder)}>
                      <option value="RowFirst">Hết hàng ngang rồi đổi tầng</option>
                      <option value="ColFirst">Hết cột dọc rồi sang cột kế</option>
                    </Select>
                  </Field>
                  <Field label="Tiền tố (tuỳ chọn)">
                    <Input value={prefix} maxLength={10} onChange={(e) => setPrefix(e.target.value)} placeholder="VD: T1-" />
                  </Field>
                </div>
              </div>
            )}
          </div>

          <div className="op-modal__foot">
            <OpBtn type="button" variant="ghost" onClick={onClose}>Huỷ</OpBtn>
            <OpBtn type="button" disabled={!canPreview} onClick={() => setStep('preview')}>
              Xem trước lưới <ArrowRight size={16} />
            </OpBtn>
          </div>
        </div>
      ) : (
        <div className="op-stack">
          <OpNote tone={autoNumberEnabled ? 'info' : ''}>
            {autoNumberEnabled
              ? `Xem trước mặt trước Dãy ${previewData?.rowCode} (${previewData?.racks.map((r) => `Kệ ${previewData.rowCode}${r}`).join(' · ')}${(previewData?.totalRacksInRow ?? 0) > 2 ? ` … +${(previewData?.totalRacksInRow ?? 0) - 2} kệ nữa` : ''}).`
              : 'Các ô sẽ được tạo ở trạng thái "Chưa gán số" để bạn kéo chọn và đánh số trực tiếp trên sơ đồ 2D.'}
          </OpNote>

          {previewData && (
            <div className="op-wizard-preview">
              {previewData.racks.map((rackNo) => (
                <div key={rackNo} className="op-wizard-rack">
                  <div className="op-wizard-rack__head">
                    <Layers size={14} /> Kệ {previewData.rowCode}{rackNo}
                  </div>
                  <div
                    className="op-wizard-rack__grid"
                    style={{ gridTemplateColumns: `repeat(${previewData.cols.length}, minmax(36px, 1fr))` }}
                  >
                    {previewData.tiers.map((tierNo) =>
                      previewData.cols.map((colNo) => {
                        const code = previewData.sampleCodes.get(`${rackNo}-${tierNo}-${colNo}`)
                        return (
                          <div key={`${tierNo}-${colNo}`} className={`op-wizard-cell ${code ? '' : 'is-unnumbered'}`}>
                            <span>{code ?? `T${tierNo}·C${colNo}`}</span>
                          </div>
                        )
                      }),
                    )}
                  </div>
                </div>
              ))}
            </div>
          )}

          {Boolean(wizard.error) && <OpNote tone="danger">{errorMessage(wizard.error)}</OpNote>}

          <div className="op-modal__foot">
            <OpBtn type="button" variant="ghost" onClick={() => setStep('config')} disabled={wizard.isPending}>
              <ArrowLeft size={16} /> Quay lại sửa
            </OpBtn>
            <OpBtn type="button" onClick={submit} disabled={wizard.isPending}>
              {wizard.isPending ? 'Đang tạo kệ…' : (
                <>
                  {autoNumberEnabled ? <Sparkles size={16} /> : <Grid3x3 size={16} />}
                  <Check size={16} /> Xác nhận tạo {totalNew.toLocaleString('vi-VN')} ô
                </>
              )}
            </OpBtn>
          </div>
        </div>
      )}
    </OpModal>
  )
}
