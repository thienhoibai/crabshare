import { useEffect, useMemo, useState } from 'react'
import { Check, ChevronDown, ChevronRight, RefreshCw, Sparkles } from '../../../shared/ui/icons'
import {
  ErrorNote, FormErrors, Field, Input, NumberInput, OpBtn, OpModal, OpNote, Select, errorMessage, useSend,
} from '../../../shared/ui/console'
import type {
  BoxLayoutItem, HorizontalDir, NumberOrder, ResizeRackRequest, VerticalDir,
  WizardAutoNumberRequest, WizardBoxesRequest, WizardBoxesResponse, WizardRowRequest,
} from './boxTypes'
import { MAX_RACK_COLUMNS as MAX_COLUMNS, MAX_RACK_TIERS as MAX_TIERS } from './boxTypes'
import {
  findWizardDuplicates, generateWizardCells, suggestNextRackNo, suggestNextSlotNumber,
} from './numberingEngine'
import WizardLivePreview from './WizardLivePreview'

const MAX_CELLS = 2000

export interface EditRackTarget {
  rowCode: string
  rackNo: number
  rackName: string
  columns: number
  tiers: number
}

interface Props {
  existingSlots: readonly BoxLayoutItem[]
  approvedCapacity: number
  layoutVersion: string
  editRack?: EditRackTarget | null
  onCreated: (res: WizardBoxesResponse) => void
  onRefreshLayout?: () => void
  onClose: () => void
}

function extractSuggestedStart(err: unknown): number | null {
  const msg = errorMessage(err)
  const m = /bắt đầu từ số\s+(\d+)/i.exec(msg)
  return m ? Number(m[1]) : null
}

export default function RackWizardModal({
  existingSlots,
  approvedCapacity,
  layoutVersion,
  editRack = null,
  onCreated,
  onRefreshLayout,
  onClose,
}: Props) {
  const isEdit = Boolean(editRack)
  const hasExisting = existingSlots.length > 0
  const nextRackNo = useMemo(
    () => (editRack ? editRack.rackNo : suggestNextRackNo(existingSlots, 'A')),
    [editRack, existingSlots],
  )
  const targetRowCode = editRack?.rowCode ?? 'A'

  const [rackName, setRackName] = useState(() => editRack?.rackName ?? `Kệ ${nextRackNo}`)
  const [columns, setColumns] = useState<number | null>(() => editRack?.columns ?? 10)
  const [tiers, setTiers] = useState<number | null>(() => editRack?.tiers ?? 5)
  const [prefix, setPrefix] = useState('')
  const [startFrom, setStartFrom] = useState<number | null>(() => suggestNextSlotNumber(existingSlots))
  const [startManuallyEdited, setStartManuallyEdited] = useState(false)

  const [advancedOpen, setAdvancedOpen] = useState(false)
  const [autoNumberEnabled, setAutoNumberEnabled] = useState(true)
  const [width, setWidth] = useState<number>(1)
  const [order, setOrder] = useState<NumberOrder>('RowFirst')
  const [horizontal, setHorizontal] = useState<HorizontalDir>('LeftToRight')
  const [vertical, setVertical] = useState<VerticalDir>('TopToBottom')

  const [touched, setTouched] = useState<{ columns?: boolean; tiers?: boolean; start?: boolean; submitted?: boolean }>({})

  // Khi người dùng đổi tiền tố mà chưa tự sửa số bắt đầu, tự tính lại max + 1 theo tiền tố đó.
  useEffect(() => {
    if (!startManuallyEdited) {
      setStartFrom(suggestNextSlotNumber(existingSlots, prefix))
    }
  }, [prefix, existingSlots, startManuallyEdited])

  // Debounce ~150ms cho cấu hình preview để gõ nhanh không bị giật và tự bỏ kết quả cũ.
  const [debounced, setDebounced] = useState({
    columns: editRack?.columns ?? 10,
    tiers: editRack?.tiers ?? 5,
    startFrom: suggestNextSlotNumber(existingSlots),
    width: 1,
    order: 'RowFirst' as NumberOrder,
    horizontal: 'LeftToRight' as HorizontalDir,
    vertical: 'TopToBottom' as VerticalDir,
    prefix: '',
    autoNumberEnabled: true,
    isIncomplete: false,
  })

  useEffect(() => {
    const timer = window.setTimeout(() => {
      const incomplete =
        !columns || columns < 1 || columns > MAX_COLUMNS ||
        !tiers || tiers < 1 || tiers > MAX_TIERS ||
        (autoNumberEnabled && (!startFrom || startFrom < 1))
      setDebounced({
        columns: columns ?? 0,
        tiers: tiers ?? 0,
        startFrom: startFrom ?? 1,
        width,
        order,
        horizontal,
        vertical,
        prefix,
        autoNumberEnabled,
        isIncomplete: incomplete,
      })
    }, 150)
    return () => window.clearTimeout(timer)
  }, [columns, tiers, startFrom, width, order, horizontal, vertical, prefix, autoNumberEnabled])

  const createRack = useSend<WizardBoxesResponse, WizardBoxesRequest>('post', '/api/boxes/wizard', {
    success: (r) => `Đã dựng xong ${r.created.toLocaleString('vi-VN')} hộp (tổng ${r.total.toLocaleString('vi-VN')} hộp).`,
    onSuccess: (r) => {
      onCreated(r)
      onClose()
    },
    quietError: true,
  })

  const resizeRack = useSend<WizardBoxesResponse, ResizeRackRequest>('post', '/api/boxes/racks/resize', {
    success: (r) => `Đã cập nhật kích thước kệ (tổng ${r.total.toLocaleString('vi-VN')} hộp toàn trại).`,
    onSuccess: (r) => {
      onCreated(r)
      onClose()
    },
    quietError: true,
  })

  const activeMutation = isEdit ? resizeRack : createRack
  const colsOutOfRange = columns !== null && (columns < 1 || columns > MAX_COLUMNS)
  const tiersOutOfRange = tiers !== null && (tiers < 1 || tiers > MAX_TIERS)
  const safeCols = columns && columns >= 1 && columns <= MAX_COLUMNS ? columns : 0
  const safeTiers = tiers && tiers >= 1 && tiers <= MAX_TIERS ? tiers : 0
  const rawTotalCells = (columns && columns >= 1 ? columns : 0) * (tiers && tiers >= 1 ? tiers : 0)
  const totalCells = safeCols * safeTiers
  const overCellLimit = rawTotalCells > MAX_CELLS
  const isIncompleteNow =
    !columns || columns < 1 || columns > MAX_COLUMNS ||
    !tiers || tiers < 1 || tiers > MAX_TIERS ||
    (autoNumberEnabled && (!startFrom || startFrom < 1))

  const currentAutoConfig = useMemo<WizardAutoNumberRequest | null>(() => {
    if (!autoNumberEnabled) return null
    return {
      startFrom: startFrom ?? 1,
      width,
      scope: 'Farm',
      order,
      horizontal,
      vertical,
      prefix: prefix.trim() || null,
    }
  }, [autoNumberEnabled, startFrom, width, order, horizontal, vertical, prefix])

  const currentRow = useMemo<WizardRowRequest>(() => ({
    rowCode: targetRowCode,
    rackCount: 1,
    startRackNo: nextRackNo,
    tiersPerRack: safeTiers,
    columnsPerTier: safeCols,
    rackName: rackName.trim() || `Kệ ${nextRackNo}`,
  }), [targetRowCode, nextRackNo, safeTiers, safeCols, rackName])

  // Danh sách ô dự kiến tức thì để kiểm tra trùng số chính xác trước khi bấm Xác nhận.
  const exactPlanned = useMemo(() => {
    if (isIncompleteNow || overCellLimit) return []
    return generateWizardCells([currentRow], currentAutoConfig)
  }, [isIncompleteNow, overCellLimit, currentRow, currentAutoConfig])

  // Danh sách ô debounced dùng cho khung vẽ Preview 2D/3D để không giật khi gõ.
  const previewPlanned = useMemo(() => {
    if (debounced.isIncomplete || debounced.columns * debounced.tiers > MAX_CELLS) return []
    const row: WizardRowRequest = {
      rowCode: targetRowCode,
      rackCount: 1,
      startRackNo: nextRackNo,
      tiersPerRack: debounced.tiers,
      columnsPerTier: debounced.columns,
      rackName: rackName.trim() || `Kệ ${nextRackNo}`,
    }
    const auto: WizardAutoNumberRequest | null = debounced.autoNumberEnabled
      ? {
          startFrom: debounced.startFrom,
          width: debounced.width,
          scope: 'Farm',
          order: debounced.order,
          horizontal: debounced.horizontal,
          vertical: debounced.vertical,
          prefix: debounced.prefix.trim() || null,
        }
      : null
    return generateWizardCells([row], auto)
  }, [debounced, targetRowCode, nextRackNo, rackName])

  // Trong chế độ sửa kích thước kệ, chỉ kiểm tra trùng với các hộp ngoài kệ đang sửa.
  const slotsToCheckAgainst = useMemo(
    () => (isEdit
      ? existingSlots.filter((s) => !(s.rowCode === targetRowCode && s.rackNo === nextRackNo))
      : existingSlots),
    [isEdit, existingSlots, targetRowCode, nextRackNo],
  )

  const duplicateCodes = useMemo(
    () => (autoNumberEnabled && !isEdit ? findWizardDuplicates(exactPlanned, slotsToCheckAgainst) : []),
    [autoNumberEnabled, isEdit, exactPlanned, slotsToCheckAgainst],
  )
  const duplicateSet = useMemo(
    () => new Set(duplicateCodes.map((c) => c.toLowerCase())),
    [duplicateCodes],
  )

  const projectedTotal = isEdit
    ? slotsToCheckAgainst.length + totalCells
    : existingSlots.length + totalCells
  const overCapacity = projectedTotal > approvedCapacity

  const showColsError = colsOutOfRange || ((touched.columns || touched.submitted) && (!columns || columns < 1))
  const showTiersError = tiersOutOfRange || ((touched.tiers || touched.submitted) && (!tiers || tiers < 1))
  const showStartError = autoNumberEnabled && (touched.start || touched.submitted) && (!startFrom || startFrom < 1)

  const canSubmit = !isIncompleteNow && !overCellLimit && !overCapacity && duplicateCodes.length === 0 && !activeMutation.isPending
  const suggestedFromError = activeMutation.error ? extractSuggestedStart(activeMutation.error) : null

  const handleSubmit = () => {
    setTouched({ columns: true, tiers: true, start: true, submitted: true })
    if (!canSubmit) return

    if (isEdit && editRack) {
      resizeRack.mutate({
        rowCode: editRack.rowCode,
        rackNo: editRack.rackNo,
        tiersPerRack: safeTiers,
        columnsPerTier: safeCols,
        rackName: rackName.trim() || `Kệ ${editRack.rackNo}`,
        autoNumber: currentAutoConfig,
        expectedLayoutVersion: layoutVersion || null,
      })
      return
    }

    createRack.mutate({
      mode: hasExisting ? 'Append' : 'Create',
      expectedLayoutVersion: layoutVersion || null,
      rows: [currentRow],
      autoNumber: currentAutoConfig,
    })
  }

  return (
    <OpModal
      title={isEdit ? `Sửa kích thước ${editRack?.rackName}` : hasExisting ? 'Thêm kệ nuôi cua' : 'Dựng sơ đồ kệ nuôi cua'}
      sub={isEdit ? 'Chỉ áp dụng khi kệ chưa có hộp nào đang nuôi cua' : 'Nhập chiều ngang và số tầng của kệ — số hộp sẽ tự nối tiếp từ kệ trước'}
      onClose={onClose}
      wide
    >
      <div className="op-wiz-split">
        <div className="op-wiz-form">
          <FormErrors error={activeMutation.error}>
          <Field name={isEdit ? 'rackName' : 'rows[0].rackName'} label="Tên kệ" hint={`Mặc định "Kệ ${nextRackNo}", có thể đổi theo tên gọi ngoài trại`}>
            <Input
              value={rackName}
              maxLength={60}
              onChange={(e) => setRackName(e.target.value)}
              placeholder={`VD: Kệ ${nextRackNo}`}
            />
          </Field>

          <div className="op-form__row">
            <Field name={isEdit ? 'columnsPerTier' : 'rows[0].columnsPerTier'}
              label="Số hộp theo chiều ngang"
              required
              hint={`Tối đa ${MAX_COLUMNS} hộp/tầng`}
              error={showColsError ? `Nhập số nguyên từ 1 đến ${MAX_COLUMNS}.` : undefined}
            >
              <NumberInput
                value={columns}
                max={MAX_COLUMNS}
                onChange={(v) => setColumns(v)}
                onBlur={() => setTouched((t) => ({ ...t, columns: true }))}
                placeholder="VD: 10"
              />
            </Field>
            <Field name={isEdit ? 'tiersPerRack' : 'rows[0].tiersPerRack'}
              label="Số tầng (chiều cao)"
              required
              hint={`Tối đa ${MAX_TIERS} tầng/kệ`}
              error={showTiersError ? `Nhập số nguyên từ 1 đến ${MAX_TIERS}.` : undefined}
            >
              <NumberInput
                value={tiers}
                max={MAX_TIERS}
                onChange={(v) => setTiers(v)}
                onBlur={() => setTouched((t) => ({ ...t, tiers: true }))}
                placeholder="VD: 5"
              />
            </Field>
          </div>

          <div className="op-wizard-summary">
            <div>
              <strong>
                {safeCols > 0 && safeTiers > 0
                  ? `${safeCols} × ${safeTiers} = ${totalCells.toLocaleString('vi-VN')} hộp`
                  : 'Nhập chiều ngang và số tầng để tính tổng số hộp'}
              </strong>
              {!isIncompleteNow && !overCellLimit && autoNumberEnabled && exactPlanned.length > 0 && !isEdit && (
                <small>
                  {' · '}Số hộp: <b>{exactPlanned[0].slotCode}</b> → <b>{exactPlanned[exactPlanned.length - 1].slotCode}</b>
                </small>
              )}
            </div>
            {approvedCapacity < 1_000_000 && (
              <small>
                Sau khi lưu: {projectedTotal.toLocaleString('vi-VN')} / {approvedCapacity.toLocaleString('vi-VN')} hộp được duyệt
              </small>
            )}
          </div>

          {!isEdit && autoNumberEnabled && (
            <Field name="startFrom"
              label="Bắt đầu từ số"
              hint={hasExisting ? 'Tự nối tiếp từ số lớn nhất trong trại + 1' : 'Trại trống bắt đầu từ số 1'}
              error={showStartError ? 'Nhập số bắt đầu từ 1 trở lên.' : undefined}
            >
              <NumberInput
                value={startFrom}
                max={1_000_000}
                onChange={(v) => {
                  setStartManuallyEdited(true)
                  setStartFrom(v)
                }}
                onBlur={() => setTouched((t) => ({ ...t, start: true }))}
              />
            </Field>
          )}

          {duplicateCodes.length > 0 && (
            <OpNote tone="danger">
              Dải số dự kiến bị trùng hộp đã có trong trại:{' '}
              <b>
                {duplicateCodes.slice(0, 8).join(', ')}
                {duplicateCodes.length > 8 ? ` và ${duplicateCodes.length - 8} số khác` : ''}
              </b>
              . Hãy đổi "Bắt đầu từ số" sang số khác (gợi ý: <b>{suggestNextSlotNumber(existingSlots, prefix)}</b>).
            </OpNote>
          )}

          {overCellLimit && (
            <OpNote tone="danger">
              Mỗi lần tạo tối đa {MAX_CELLS.toLocaleString('vi-VN')} ô. Kệ hiện tại là {rawTotalCells.toLocaleString('vi-VN')} ô.
            </OpNote>
          )}

          {overCapacity && (
            <OpNote tone="danger">
              Tổng số hộp ({projectedTotal.toLocaleString('vi-VN')}) vượt sức chứa đã duyệt ({approvedCapacity.toLocaleString('vi-VN')}).
            </OpNote>
          )}

          <div className="op-wiz-advanced">
            <button
              type="button"
              className="op-wiz-advanced__toggle"
              aria-expanded={advancedOpen}
              onClick={() => setAdvancedOpen((v) => !v)}
            >
              {advancedOpen ? <ChevronDown size={15} /> : <ChevronRight size={15} />}
              <span>Tùy chọn nâng cao</span>
              <small>Hướng đánh số, định dạng, tiền tố</small>
            </button>

            {advancedOpen && (
              <div className="op-wiz-advanced__body">
                {!isEdit && (
                  <label className="op-check">
                    <input
                      type="checkbox"
                      checked={autoNumberEnabled}
                      onChange={(e) => setAutoNumberEnabled(e.target.checked)}
                    />
                    <span>Đánh số hộp tự động ngay (bỏ chọn nếu chỉ muốn tạo khung trống)</span>
                  </label>
                )}

                {autoNumberEnabled && (
                  <>
                    <div className="op-form__row">
                      <Field name="horizontal" label="Hướng ngang">
                        <Select value={horizontal} onChange={(e) => setHorizontal(e.target.value as HorizontalDir)}>
                          <option value="LeftToRight">Trái → Phải</option>
                          <option value="RightToLeft">Phải → Trái</option>
                        </Select>
                      </Field>
                      <Field name="vertical" label="Hướng tầng">
                        <Select value={vertical} onChange={(e) => setVertical(e.target.value as VerticalDir)}>
                          <option value="TopToBottom">Tầng trên xuống dưới</option>
                          <option value="BottomToTop">Tầng dưới lên trên</option>
                        </Select>
                      </Field>
                    </div>

                    <div className="op-form__row">
                      <Field name="order" label="Thứ tự điền">
                        <Select value={order} onChange={(e) => setOrder(e.target.value as NumberOrder)}>
                          <option value="RowFirst">Hết hàng ngang rồi đổi tầng</option>
                          <option value="ColFirst">Hết cột dọc rồi sang cột kế</option>
                        </Select>
                      </Field>
                      <Field name="width" label="Định dạng số">
                        <Select value={String(width)} onChange={(e) => setWidth(Number(e.target.value))}>
                          <option value="1">Số tự nhiên (1, 2, 3…)</option>
                          <option value="3">3 chữ số (001, 002…)</option>
                          <option value="4">4 chữ số (0001, 0002…)</option>
                        </Select>
                      </Field>
                    </div>

                    <Field name="prefix" label="Tiền tố (tuỳ chọn)" hint="VD: P- sẽ tạo P-001, P-002…">
                      <Input
                        value={prefix}
                        maxLength={10}
                        onChange={(e) => setPrefix(e.target.value)}
                        placeholder="Để trống nếu chỉ dùng số"
                      />
                    </Field>
                  </>
                )}
              </div>
            )}
          </div>

          {Boolean(activeMutation.error) && (
            <ErrorNote error={activeMutation.error}>
              {suggestedFromError && !isEdit && (
                <div style={{ marginTop: 8 }}>
                  <OpBtn
                    type="button"
                    sm
                    variant="ghost"
                    onClick={() => {
                      setStartManuallyEdited(true)
                      setStartFrom(suggestedFromError)
                      onRefreshLayout?.()
                    }}
                  >
                    <RefreshCw size={14} /> Đổi sang bắt đầu từ số {suggestedFromError}
                  </OpBtn>
                </div>
              )}
            </ErrorNote>
          )}
          </FormErrors>
        </div>

        <WizardLivePreview
          rackLabel={rackName.trim() || `Kệ ${nextRackNo}`}
          columns={debounced.columns}
          tiers={debounced.tiers}
          planned={previewPlanned}
          autoNumberEnabled={debounced.autoNumberEnabled}
          horizontal={debounced.horizontal}
          vertical={debounced.vertical}
          order={debounced.order}
          duplicateSet={duplicateSet}
          isIncomplete={debounced.isIncomplete}
          overLimit={overCellLimit}
          maxCells={MAX_CELLS}
        />
      </div>

      <div className="op-modal__foot op-wiz-foot-sticky">
        <OpBtn type="button" variant="ghost" onClick={onClose} disabled={activeMutation.isPending}>
          Huỷ
        </OpBtn>
        <OpBtn type="button" onClick={handleSubmit} disabled={!canSubmit}>
          {activeMutation.isPending ? 'Đang lưu kệ…' : isEdit ? (
            <><Check size={16} /> Lưu kích thước ({totalCells.toLocaleString('vi-VN')} hộp)</>
          ) : (
            <><Sparkles size={16} /> Tạo kệ ({totalCells.toLocaleString('vi-VN')} hộp)</>
          )}
        </OpBtn>
      </div>
    </OpModal>
  )
}
