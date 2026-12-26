/* Danh sách thiết bị của trại và hai thao tác của người nuôi: ra lệnh cho camera chạy dàn (POST /api/devices/{code}/commands)
   và ghi hiệu chuẩn tay vào nhật ký kiểm toán (POST /api/devices/{code}/calibrations, BR-225: cân đạt khi sai số không quá 0,5 g).
   Dùng ở trang Thiết bị và tab Thiết bị của Lô. */
import { useState } from 'react'
import { CalendarClock, Camera, Cpu, Droplets, Plus, Radio, Wrench, X } from '../../shared/ui/icons'
import type { DeviceCommandRequest, DeviceCommandResponse, DeviceResponse, ManualCalibrationRequest, UpdateDeviceScheduleRequest } from '../../shared/api/api.gen'
import {
  DecimalInput, Field, Input, OpBadge, OpBtn, OpConfirm, OpIcon, OpMore, OpNote, OpTable, RadioCards, Select, StatusBadge, TextArea, formatDateTime, label,
  useSend,
} from '../../shared/ui/console'
import { calibrationKinds, scopeTypeLabel } from './opA'

type Command = 'ScanRack' | 'ScanBox' | 'Park' | 'Calibrate'
const COMMANDS: { value: Command; label: string }[] = [
  { value: 'ScanRack', label: 'Quét cả dàn' },
  { value: 'ScanBox', label: 'Quét một hộp' },
  { value: 'Park', label: 'Về chỗ đỗ' },
  { value: 'Calibrate', label: 'Hiệu chuẩn vị trí' },
]

const ICONS: Record<string, typeof Cpu> = { Station: Cpu, RailCamera: Camera, WaterSensor: Droplets, Camera }
/** Loại hiệu chuẩn hợp với từng loại thiết bị, để gợi ý lựa chọn đầu tiên. */
const DEFAULT_KIND: Record<string, string> = { Station: 'scale', RailCamera: 'position', WaterSensor: 'ph', Camera: 'camera' }

function CommandDialog({ device, boxCodes, onCommandSent, onClose }: {
  device: DeviceResponse
  boxCodes?: string[]
  onCommandSent?: (cmd: DeviceCommandResponse) => void
  onClose: () => void
}) {
  const [commandType, setCommandType] = useState<Command>('ScanRack')
  const [boxCode, setBoxCode] = useState('')
  const [reason, setReason] = useState('')
  const send = useSend<DeviceCommandResponse, DeviceCommandRequest>('post', `/api/devices/${encodeURIComponent(device.deviceCode)}/commands`, {
    success: (c) => `Đã gửi lệnh “${label('commandType', c.commandType)}”.`,
    onSuccess: (c) => { onCommandSent?.(c); onClose() },
    quietError: true,
  })
  return (
    <OpConfirm
      title="Ra lệnh cho camera"
      sub={`${device.deviceCode} · dàn ${device.scope}`}
      confirmLabel="Gửi lệnh"
      pending={send.isPending}
      error={send.error}
      disabled={commandType === 'ScanBox' && !boxCode.trim()}
      onClose={onClose}
      onConfirm={() => send.mutate({ commandType, boxCode: commandType === 'ScanBox' ? boxCode.trim() : null, reason: reason.trim() || null })}
    >
      <RadioCards<Command> value={commandType} onChange={setCommandType} options={COMMANDS} />
      {commandType === 'ScanBox' && (
        <Field name="boxCode" label="Hộp cần quét" required>
          {boxCodes?.length ? (
            <Select value={boxCode} onChange={(e) => setBoxCode(e.target.value)}>
              <option value="">Chọn hộp</option>
              {boxCodes.map((c) => <option key={c} value={c}>{c}</option>)}
            </Select>
          ) : <Input value={boxCode} maxLength={30} onChange={(e) => setBoxCode(e.target.value)} placeholder="1703" />}
        </Field>
      )}
      {device.status !== 'Active' && <OpNote tone="danger">Camera đang mất kết nối. Lệnh chờ tới khi camera kết nối lại.</OpNote>}
      <OpMore label="Lý do">
        <Input value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} placeholder="Kiểm tra sau cảnh báo" aria-label="Lý do ra lệnh" />
      </OpMore>
    </OpConfirm>
  )
}

function CalibrationDialog({ device, onClose }: { device: DeviceResponse; onClose: () => void }) {
  const [kind, setKind] = useState(DEFAULT_KIND[device.deviceType] ?? 'scale')
  const [performedAt, setPerformedAt] = useState('')
  const [errorG, setErrorG] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const save = useSend<DeviceResponse, ManualCalibrationRequest>('post', `/api/devices/${encodeURIComponent(device.deviceCode)}/calibrations`, {
    success: 'Đã ghi hiệu chuẩn.', onSuccess: onClose, quietError: true,
  })
  const failing = kind === 'scale' && errorG !== null && errorG > 0.5
  const errorGMsg = errorG !== null && (errorG < 0 || errorG > 100) ? 'Sai số phải từ 0 đến 100 g. Sai số lớn hơn thường do đặt nhầm quả cân.' : undefined
  const nowLocal = new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
  const performedAtMsg = performedAt && performedAt > nowLocal ? 'Thời điểm hiệu chuẩn không được ở tương lai.' : undefined
  return (
    <OpConfirm
      title="Ghi hiệu chuẩn"
      sub={device.deviceCode}
      confirmLabel="Ghi"
      pending={save.isPending}
      error={save.error}
      disabled={(kind === 'scale' ? errorG === null || !!errorGMsg : !note.trim()) || !!performedAtMsg}
      onClose={onClose}
      onConfirm={() => save.mutate({
        kind, performedAt: performedAt ? new Date(performedAt).toISOString() : null, errorG: kind === 'scale' ? errorG : null, note: note.trim() || null,
      })}
    >
      <Field name="kind" label="Hạng mục" required>
        <Select value={kind} onChange={(e) => setKind(e.target.value)}>
          {calibrationKinds.map((k) => <option key={k.value} value={k.value}>{k.label}</option>)}
        </Select>
      </Field>
      {kind === 'scale' && (
        <Field name="errorG" label="Sai số với quả cân chuẩn" required hint="Đạt khi không quá 0,5 g" error={errorGMsg}>
          <DecimalInput unit="g" value={errorG} onChange={setErrorG} maxLength={6} />
        </Field>
      )}
      {failing && <OpNote tone="danger">Sai số quá 0,5 g: lần này được ghi là không đạt.</OpNote>}
      <Field name="note" label="Cách làm và kết quả" required={kind !== 'scale'}>
        <TextArea rows={2} value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </Field>
      <OpMore label="Làm vào lúc khác">
        <Field name="performedAt" label="Thời điểm hiệu chuẩn" error={performedAtMsg}>
          <Input type="datetime-local" value={performedAt} max={nowLocal} onChange={(e) => setPerformedAt(e.target.value)} aria-label="Thời điểm hiệu chuẩn" />
        </Field>
      </OpMore>
    </OpConfirm>
  )
}

const SCHEDULE_MODES: { value: 'off' | 'on'; label: string; hint: string }[] = [
  { value: 'off', label: 'Tắt', hint: 'Chỉ quét khi bấm Ra lệnh' },
  { value: 'on', label: 'Bật theo lịch', hint: 'Tự động gửi lệnh Quét cả dàn mỗi ngày' },
]

function nextMinuteVn(): string {
  const vn = new Date(Date.now() + 7 * 3_600_000 + 60_000)
  return `${String(vn.getUTCHours()).padStart(2, '0')}:${String(vn.getUTCMinutes()).padStart(2, '0')}`
}

function ScheduleDialog({ device, onClose }: { device: DeviceResponse; onClose: () => void }) {
  const [mode, setMode] = useState<'off' | 'on'>(device.autoScanEnabled ? 'on' : 'off')
  const [times, setTimes] = useState<string[]>(() => [...(device.autoScanTimes ?? [])].sort())
  const [draftTime, setDraftTime] = useState('07:00')
  const save = useSend<DeviceResponse, UpdateDeviceScheduleRequest>('put', `/api/devices/${encodeURIComponent(device.deviceCode)}/schedule`, {
    success: (_res, body) => (body.enabled ? `Đã bật lịch quét tự động (${(body.times ?? []).join(', ')}).` : 'Đã tắt lịch quét tự động.'),
    onSuccess: onClose,
    quietError: true,
  })

  const addTime = (t: string) => {
    const clean = t.trim()
    if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(clean) || times.includes(clean) || times.length >= 6) return
    setTimes((prev) => [...prev, clean].sort())
  }
  const removeTime = (t: string) => setTimes((prev) => prev.filter((x) => x !== t))
  const enabled = mode === 'on'

  return (
    <OpConfirm
      title="Lịch quét tự động"
      sub={`${device.deviceCode} · dàn ${device.scope}`}
      confirmLabel="Lưu lịch"
      pending={save.isPending}
      error={save.error}
      disabled={enabled && times.length === 0}
      onClose={onClose}
      onConfirm={() => save.mutate({ enabled, times })}
    >
      <RadioCards<'off' | 'on'> value={mode} onChange={setMode} options={SCHEDULE_MODES} />
      {enabled && (
        <>
          <Field name="times" label="Khung giờ quét hằng ngày (tối đa 6 khung giờ)">
            <span className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
              {times.length === 0 ? (
                <small className="rd-muted">Chưa chọn khung giờ nào.</small>
              ) : times.map((t) => (
                <OpBtn key={t} type="button" variant="ghost" sm onClick={() => removeTime(t)} aria-label={`Xoá khung giờ ${t}`}>
                  <span className="op-mono">{t}</span> <X size={13} />
                </OpBtn>
              ))}
            </span>
          </Field>
          <span className="op-inline" style={{ alignItems: 'flex-end', flexWrap: 'wrap' }}>
            <Field label="Thêm khung giờ">
              <Input type="time" aria-label="Khung giờ quét" value={draftTime} onChange={(e) => setDraftTime(e.target.value)} style={{ width: 132 }} />
            </Field>
            <OpBtn type="button" variant="ghost" sm disabled={times.length >= 6 || !draftTime || times.includes(draftTime)} onClick={() => addTime(draftTime)}>
              <Plus size={14} /> Thêm giờ
            </OpBtn>
            <OpBtn type="button" variant="ghost" sm onClick={() => setTimes(['07:00', '19:00'])}>
              Sáng &amp; tối (07:00, 19:00)
            </OpBtn>
            <OpBtn type="button" variant="ghost" sm disabled={times.length >= 6} onClick={() => addTime(nextMinuteVn())}>
              + Sau 1 phút (thử ngay)
            </OpBtn>
          </span>
          <OpNote>
            Theo giờ Việt Nam (UTC+7). Hệ thống chỉ tự gửi lệnh “Quét cả dàn” khi camera đang hoạt động và chưa có lệnh chờ (tránh chạy dồn khi mất mạng).
          </OpNote>
          {device.autoScanLastTriggeredAt && (
            <small className="rd-muted">Lần tự quét gần nhất: {formatDateTime(device.autoScanLastTriggeredAt)}</small>
          )}
        </>
      )}
    </OpConfirm>
  )
}

export default function DeviceList({ devices, boxCodes, empty = 'Trại chưa có thiết bị nào', onCommandSent }: {
  devices: DeviceResponse[]
  boxCodes?: string[]
  empty?: string
  onCommandSent?: (cmd: DeviceCommandResponse) => void
}) {
  const [commanding, setCommanding] = useState<DeviceResponse | null>(null)
  const [scheduling, setScheduling] = useState<DeviceResponse | null>(null)
  const [calibrating, setCalibrating] = useState<DeviceResponse | null>(null)
  return (
    <>
      <OpTable
        rows={devices}
        rowKey={(d) => d.deviceCode}
        empty={empty}
        columns={[
          {
            key: 'device', header: 'Thiết bị', cell: (d) => {
              const Icon = ICONS[d.deviceType] ?? Cpu
              return (
                <span className="op-inline">
                  <OpIcon tone={d.status === 'Active' ? 'ok' : d.status === 'Offline' ? 'danger' : 'mute'} round><Icon size={18} /></OpIcon>
                  <span>
                    <span className="op-inline">
                      <b>{label('deviceType', d.deviceType)}</b>
                      <OpBadge tone={d.source === 'Real' ? 'info' : 'mute'}>{d.source === 'Real' ? 'Thiết bị thật' : 'Giả lập'}</OpBadge>
                      {d.deviceType === 'RailCamera' && d.autoScanEnabled && !!d.autoScanTimes?.length && (
                        <OpBadge tone="ok">Tự động · {d.autoScanTimes.join(', ')}</OpBadge>
                      )}
                    </span>
                    <small className="rd-muted">{d.deviceCode} · {scopeTypeLabel(d.scopeType)} {d.scope}</small>
                  </span>
                </span>
              )
            },
          },
          {
            key: 'status', header: 'Kết nối', cell: (d) => (
              <>
                <StatusBadge kind="device" value={d.status} /><br />
                <small className="rd-muted">{formatDateTime(d.lastSeenAt) || 'Chưa có tín hiệu'}{d.queueLength ? ` · ${d.queueLength} bản tin chờ gửi` : ''}</small>
              </>
            ),
          },
          {
            key: 'cal', header: 'Hiệu chuẩn', cell: (d) => (
              d.calibrationDue
                ? <OpBadge tone="danger">Quá hạn {d.calibrationPeriodDays} ngày</OpBadge>
                : <>{formatDateTime(d.lastCalibratedAt) || 'Chưa hiệu chuẩn'}<br /><small className="rd-muted">Mỗi {d.calibrationPeriodDays} ngày</small></>
            ),
          },
          {
            key: 'act', header: '', cell: (d) => d.status === 'Removed' ? null : (
              <span className="op-inline">
                {d.deviceType === 'RailCamera' && (
                  <>
                    <OpBtn variant="ghost" sm onClick={() => setCommanding(d)}><Radio size={14} /> Ra lệnh</OpBtn>
                    <OpBtn variant="ghost" sm onClick={() => setScheduling(d)}><CalendarClock size={14} /> Lịch quét</OpBtn>
                  </>
                )}
                <OpBtn variant="ghost" sm onClick={() => setCalibrating(d)}><Wrench size={14} /> Hiệu chuẩn</OpBtn>
              </span>
            ),
          },
        ]}
      />
      {commanding && <CommandDialog device={commanding} boxCodes={boxCodes} onCommandSent={onCommandSent} onClose={() => setCommanding(null)} />}
      {scheduling && <ScheduleDialog device={scheduling} onClose={() => setScheduling(null)} />}
      {calibrating && <CalibrationDialog device={calibrating} onClose={() => setCalibrating(null)} />}
    </>
  )
}
