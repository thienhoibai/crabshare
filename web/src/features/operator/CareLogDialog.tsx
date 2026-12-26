/* Ghi nhật ký chăm sóc cho một Lô (POST /api/batches/{code}/production-logs). Mỗi Lô một bản ghi tay mỗi ngày.
   Có logDate (yyyy-MM-dd) là ghi bù cho ngày đã bị cảnh báo thiếu nhật ký; ghi xong cảnh báo đó tự đóng.
   Tải GET /api/batches/{code}/production-logs/preview để dùng chung logic với server:
   - Chỉ số nước hợp lệ từ cảm biến chỉ đọc, không cho sửa tay.
   - Thức ăn mặc định xác nhận theo định mức ngày ("Plan"); chọn "Thực tế khác định mức" mới mở ô nhập kg (cho phép 0 kg).
   - Khi thiếu dữ liệu cảm biến hoặc thiếu định mức thì chỉ mở đúng ô cần nhập tay. */
import { useState } from 'react'
import type { ProductionLogPreviewResponse, ProductionLogRequest, ProductionLogResponse, WaterMetricPreview } from '../../shared/api/api.gen'
import { DecimalInput, Field, OpBadge, OpConfirm, OpLoading, OpNote, TextArea, formatDate, formatDateTime, useGet, useSend } from '../../shared/ui/console'
import { LotName } from '../../shared/lots/lots'

const fmtNum = (v: number | null | undefined, digits = 1) =>
  v === null || v === undefined ? '—' : v.toLocaleString('vi-VN', { minimumFractionDigits: digits, maximumFractionDigits: digits })

function WaterMetricRow({ name, label, unit, metric, typed, onChange }: {
  name: keyof ProductionLogRequest
  label: string
  unit: string
  metric: WaterMetricPreview
  typed: number | null
  onChange: (value: number | null) => void
}) {
  if (metric.locked) {
    const sourceText = metric.deviceSource === 'Simulated' ? 'Cảm biến giả lập' : 'Cảm biến'
    return (
      <div className="op-kv__item">
        <span className="op-kv__label">{label}</span>
        <span className="op-kv__value">
          <b>{fmtNum(metric.value, 1)}{unit}</b>{' '}
          <OpBadge tone="ok">{sourceText}</OpBadge>
          {metric.measuredAt && <small className="rd-muted" style={{ display: 'block' }}>{metric.deviceCode ? `${metric.deviceCode} · ` : ''}{formatDateTime(metric.measuredAt)}</small>}
        </span>
      </div>
    )
  }
  return (
    <Field name={name} label={`${label} (đo thủ công)`} required hint={metric.missingReason ?? 'Chưa có số đo cảm biến hợp lệ trong ngày.'}>
      <DecimalInput unit={unit.trim() || undefined} value={typed} onChange={onChange} />
    </Field>
  )
}

export default function CareLogDialog({ batchCode, batchTitle, logDate, onClose }: { batchCode: string; batchTitle?: string; logDate?: string; onClose: () => void }) {
  const [useActualFeed, setUseActualFeed] = useState(false)
  const [actualFeedKg, setActualFeedKg] = useState<number | null>(null)
  const [phManual, setPhManual] = useState<number | null>(null)
  const [tempManual, setTempManual] = useState<number | null>(null)
  const [salinityManual, setSalinityManual] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const api = `/api/batches/${encodeURIComponent(batchCode)}`
  const preview = useGet<ProductionLogPreviewResponse>(
    `${api}/production-logs/preview`,
    logDate ? { logDate } : undefined,
    { retry: false },
  )
  const record = useSend<ProductionLogResponse, ProductionLogRequest>('post', `${api}/production-logs`, {
    success: 'Đã xác nhận chăm sóc của Lô.',
    onSuccess: onClose,
    quietError: true,
  })

  const p = preview.data
  const hasPlan = p?.plannedFeedKg !== null && p?.plannedFeedKg !== undefined
  const feedMode: 'Plan' | 'Actual' = hasPlan && !useActualFeed ? 'Plan' : 'Actual'
  const waterReady = !!p
    && (p.ph.locked || phManual !== null)
    && (p.waterTempC.locked || tempManual !== null)
    && (p.salinityPpt.locked || salinityManual !== null)
  const feedReady = feedMode === 'Plan' ? hasPlan : actualFeedKg !== null
  const canSubmit = !!p && !p.alreadyLogged && p.canRecord && waterReady && feedReady

  const submit = () => {
    if (!p || !canSubmit) return
    const body: ProductionLogRequest = {
      feedMode,
      feedKg: feedMode === 'Actual' ? actualFeedKg : undefined,
      ph: p.ph.locked ? undefined : phManual,
      waterTempC: p.waterTempC.locked ? undefined : tempManual,
      salinityPpt: p.salinityPpt.locked ? undefined : salinityManual,
      phReadingId: p.ph.locked ? p.ph.readingId : undefined,
      waterTempReadingId: p.waterTempC.locked ? p.waterTempC.readingId : undefined,
      salinityReadingId: p.salinityPpt.locked ? p.salinityPpt.readingId : undefined,
      note: note.trim() || null,
      logDate,
    }
    record.mutate(body, {
      onError: () => { void preview.refetch() },
    })
  }

  return (
    <OpConfirm
      title={logDate ? `Ghi bù nhật ký ${formatDate(logDate)}` : 'Nhật ký hôm nay'}
      sub={<LotName code={batchCode} title={batchTitle} />}
      confirmLabel="Xác nhận chăm sóc"
      pending={record.isPending}
      error={record.error ?? preview.error}
      disabled={!canSubmit}
      onClose={onClose}
      onConfirm={submit}
    >
      {preview.isPending ? <OpLoading /> : !p ? null : p.alreadyLogged && p.existingLog ? (
        <OpNote tone="info">
          Ngày {formatDate(p.logDate)} đã ghi nhật ký: thức ăn {fmtNum(p.existingLog.feedKg, 3)} kg, pH {fmtNum(p.existingLog.ph, 1)}, nhiệt độ {fmtNum(p.existingLog.waterTempC, 1)} °C, độ mặn {fmtNum(p.existingLog.salinityPpt, 1)} ‰.
        </OpNote>
      ) : (
        <div className="op-stack">
          <div className="op-kv">
            <WaterMetricRow name="ph" label="pH" unit="" metric={p.ph} typed={phManual} onChange={setPhManual} />
            <WaterMetricRow name="waterTempC" label="Nhiệt độ" unit=" °C" metric={p.waterTempC} typed={tempManual} onChange={setTempManual} />
            <WaterMetricRow name="salinityPpt" label="Độ mặn" unit=" ‰" metric={p.salinityPpt} typed={salinityManual} onChange={setSalinityManual} />
          </div>

          {hasPlan ? (
            <div className="op-stack" style={{ gap: 8 }}>
              <div className="op-between">
                <div>
                  <b>Đã cho ăn theo định mức: {fmtNum(p.plannedFeedKg, 3)} kg</b>
                  {p.feedPlanNote && <small className="rd-muted" style={{ display: 'block' }}>{p.feedPlanNote}</small>}
                </div>
              </div>
              <label className="op-inline" style={{ cursor: 'pointer', gap: 8 }}>
                <input
                  type="checkbox"
                  checked={useActualFeed}
                  onChange={(e) => {
                    const checked = e.target.checked
                    setUseActualFeed(checked)
                    if (!checked) setActualFeedKg(null)
                  }}
                />
                <span>Thực tế khác định mức</span>
              </label>
              {useActualFeed && (
                <Field name="feedKg" label="Lượng thức ăn thực tế" required hint="Nhập 0 nếu hôm nay không cho ăn.">
                  <DecimalInput unit="kg" value={actualFeedKg} onChange={setActualFeedKg} autoFocus />
                </Field>
              )}
            </div>
          ) : (
            <Field name="feedKg" label="Lượng thức ăn thực tế" required hint={p.feedPlanNote ?? 'Chưa có định mức — nhập lượng thức ăn thực tế.'}>
              <DecimalInput unit="kg" value={actualFeedKg} onChange={setActualFeedKg} autoFocus />
            </Field>
          )}

          <Field name="note" label="Ghi chú">
            <TextArea rows={2} value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} placeholder="Thay nước, vệ sinh hộp, cua bỏ ăn…" aria-label="Ghi chú chăm sóc" />
          </Field>
        </div>
      )}
    </OpConfirm>
  )
}
