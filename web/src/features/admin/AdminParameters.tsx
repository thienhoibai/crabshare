/* /admin/parameters — Tham số nền tảng (BR-217, BR-218): giá trị đang hiệu lực, giá trị đã hẹn ngày, giá trị cũ.
   GET /api/admin/parameters?history=true (lấy cả giá trị cũ, trang tự tách); POST /api/admin/parameters (ParameterChangeRequest).
   Mỗi lần đặt là một dòng mới có ngày hiệu lực; giá trị cũ giữ nguyên. Lô đang chạy giữ giá trị lúc Lô mở gọi vốn.
   Tham số chia nhóm theo tab; lời giải thích của từng tham số hiện trong hộp đặt giá trị. */
import { useState } from 'react'
import { PencilLine } from '../../shared/ui/icons'
import type { ParameterChangeRequest, ParameterValueResponse } from '../../shared/api/api.gen'
import {
  Checkbox, DecimalInput, Field, Input, MoneyInput, OpBadge, OpBtn, OpConfirm, OpHeading, OpMore, OpPanel, OpTable, OpTabs, QueryView, TextArea,
  formatDate, formatDateTime, useGet, useSend,
} from '../../shared/ui/console'
import { formatNumber, localToIso, toLocalInput } from './adminPartA'
import { PARAMETER_GROUPS, PARAMETER_META, formatParameter } from './parameterMeta'

interface KeyState { key: string; label: string; current: ParameterValueResponse | null; scheduled: ParameterValueResponse[]; old: ParameterValueResponse[] }

const OTHER = 'Khác'
const groupOf = (key: string) => PARAMETER_META[key]?.group ?? OTHER
const nameOf = (s: { key: string; label: string }) => PARAMETER_META[s.key]?.name ?? s.label

const metaOrder = new Map(Object.keys(PARAMETER_META).map((k, i) => [k, i]))

/** Gom các dòng theo khoá: giá trị đang hiệu lực, các giá trị đã hẹn, các giá trị cũ. */
function byKey(rows: ParameterValueResponse[]): KeyState[] {
  const now = Date.now()
  const map = new Map<string, ParameterValueResponse[]>()
  for (const row of rows) map.set(row.key, [...(map.get(row.key) ?? []), row])
  return [...map.entries()]
    .sort(([a], [b]) => (metaOrder.get(a) ?? 999) - (metaOrder.get(b) ?? 999))
    .map(([key, list]) => {
      const sorted = [...list].sort((a, b) => Date.parse(b.effectiveFrom) - Date.parse(a.effectiveFrom))
      const past = sorted.filter((r) => Date.parse(r.effectiveFrom) <= now)
      return { key, label: list[0].label, current: past[0] ?? null, scheduled: sorted.filter((r) => Date.parse(r.effectiveFrom) > now).reverse(), old: past.slice(1) }
    })
}

const SURVIVAL_KEYS = ['SurvivalVotePct1', 'SurvivalVotePct2', 'SurvivalVotePct3']

/** Ba mốc tỷ lệ sống phải giảm dần tại ngày hiệu lực và ở mọi ngày đã hẹn đổi sau đó, đúng như máy chủ kiểm tra. */
function survivalOutOfOrder(states: KeyState[], key: string, value: number, from: string): boolean {
  if (!SURVIVAL_KEYS.includes(key)) return false
  const at = Date.parse(from)
  const rows = SURVIVAL_KEYS.map((k) => {
    const s = states.find((x) => x.key === k)
    const all = s ? [...(s.current ? [s.current] : []), ...s.scheduled, ...s.old] : []
    return all.map((r) => ({ value: r.value, from: Date.parse(r.effectiveFrom) })).sort((a, b) => b.from - a.from)
  })
  const moments = [at, ...rows.flat().map((r) => r.from).filter((t) => t > at)]
  return moments.some((moment) => {
    const [first, second, third] = SURVIVAL_KEYS.map((k, i) => {
      // Giá trị mới giữ hiệu lực tới lần đổi kế tiếp của chính khoá đó.
      const replaced = rows[i].some((r) => r.from > at && r.from <= moment)
      return k === key && !replaced ? value : rows[i].find((r) => r.from <= moment)?.value
    })
    return first !== undefined && second !== undefined && third !== undefined && !(first > second && second > third)
  })
}

export default function AdminParameters() {
  const list = useGet<ParameterValueResponse[]>('/api/admin/parameters', { history: true })
  const [group, setGroup] = useState(PARAMETER_GROUPS[0])
  const [editing, setEditing] = useState<KeyState | null>(null)

  return (
    <>
      <OpHeading eyebrow="Hệ thống" title="Tham số nền tảng" description="Giá trị mới có ngày hiệu lực, giá trị cũ được giữ lại." />

      <QueryView query={list}>
        {(rows) => {
          const states = byKey(rows)
          const groups = [...PARAMETER_GROUPS, OTHER].filter((g) => states.some((s) => groupOf(s.key) === g))
          const shown = groups.includes(group) ? group : groups[0]
          const items = states.filter((s) => groupOf(s.key) === shown)
          const old = items.flatMap((s) => s.old)
          return (
            <>
              <OpTabs items={groups.map((g) => ({ key: g, label: g }))} value={shown} onChange={setGroup} label="Nhóm tham số" />
              <OpPanel>
                <OpTable
                  rows={items}
                  rowKey={(s) => s.key}
                  empty="Chưa có tham số nào"
                  columns={[
                    { key: 'name', header: 'Tham số', cell: (s) => <b>{nameOf(s)}</b> },
                    {
                      key: 'value', header: 'Đang hiệu lực', num: true,
                      cell: (s) => (s.current ? <b className="rd-num">{formatParameter(s.key, s.current.value)}</b> : <span className="op-warn">Chưa có</span>),
                    },
                    {
                      key: 'next', header: 'Đã hẹn',
                      cell: (s) => (s.scheduled.length
                        ? s.scheduled.map((r) => <div key={r.effectiveFrom}><OpBadge tone="info">{formatParameter(s.key, r.value)}</OpBadge> <small className="rd-muted">từ {formatDate(r.effectiveFrom)}</small></div>)
                        : '—'),
                    },
                    { key: 'act', header: '', cell: (s) => <OpBtn sm variant="ghost" onClick={() => setEditing(s)}><PencilLine size={15} /> Đổi</OpBtn> },
                  ]}
                />
                {old.length > 0 && (
                  <OpMore label="Giá trị cũ" count={old.length}>
                    <OpTable
                      rows={old}
                      rowKey={(r) => `${r.key}-${r.effectiveFrom}`}
                      columns={[
                        { key: 'name', header: 'Tham số', cell: (r) => nameOf(r) },
                        { key: 'value', header: 'Giá trị', num: true, cell: (r) => formatParameter(r.key, r.value) },
                        { key: 'from', header: 'Hiệu lực từ', cell: (r) => <>{formatDateTime(r.effectiveFrom)}{r.note ? <><br /><small className="rd-muted">{r.note}</small></> : null}</> },
                      ]}
                    />
                  </OpMore>
                )}
              </OpPanel>
            </>
          )
        }}
      </QueryView>

      {editing && <ParameterDialog state={editing} states={byKey(list.data ?? [])} onClose={() => setEditing(null)} />}
    </>
  )
}

function ParameterDialog({ state, states, onClose }: { state: KeyState; states: KeyState[]; onClose: () => void }) {
  const meta = PARAMETER_META[state.key]
  const [value, setValue] = useState<number | null>(state.current?.value ?? null)
  const [immediately, setImmediately] = useState(true)
  const [effectiveFrom, setEffectiveFrom] = useState(() => toLocalInput(new Date(Date.now() + 86_400_000)))
  const [note, setNote] = useState('')
  const save = useSend<ParameterValueResponse, ParameterChangeRequest>('post', '/api/admin/parameters', {
    success: 'Đã đặt giá trị mới.', quietError: true, onSuccess: onClose,
  })

  const outOfRange = value !== null && meta !== undefined && (value < meta.min || value > meta.max)
  const invalidInteger = value !== null && !!meta?.integer && !Number.isInteger(value)
  const when = immediately ? new Date().toISOString() : localToIso(effectiveFrom)
  const range = meta ? `Từ ${formatNumber(meta.min)} đến ${formatNumber(meta.max)}${meta.unit ? ` ${meta.unit}` : ''}${meta.integer ? ' (số nguyên)' : ''}` : undefined
  const outOfOrder = value !== null && !!when && survivalOutOfOrder(states, state.key, value, when)
  const valueError = invalidInteger
    ? 'Chỉ nhận số nguyên.'
    : outOfRange
      ? meta?.outOfRange?.(formatNumber(value)) ?? `Ngoài khoảng cho phép. ${range ?? ''}`
      : outOfOrder
        ? 'Ba mốc tỷ lệ sống phải giảm dần: mốc 1 > mốc 2 > mốc 3.'
        : undefined

  return (
    <OpConfirm
      title={nameOf(state)}
      sub={meta?.help ?? state.label}
      confirmLabel="Lưu giá trị mới"
      pending={save.isPending}
      error={save.error}
      disabled={value === null || outOfRange || invalidInteger || outOfOrder || !when}
      onConfirm={() => { if (value !== null && when) save.mutate({ key: state.key, value, effectiveFrom: when, note: note.trim() || null }) }}
      onClose={onClose}
    >
      {state.current && (
        <p className="rd-muted" style={{ fontSize: 13 }}>
          Đang là {formatParameter(state.key, state.current.value)} từ {formatDate(state.current.effectiveFrom)}{state.current.note ? ` · ${state.current.note}` : ''}
        </p>
      )}
      <Field name="value" label="Giá trị mới" required hint={range} error={valueError}>
        {meta?.unit === 'đ'
          ? <MoneyInput value={value} onChange={setValue} autoFocus />
          : <DecimalInput value={value} onChange={setValue} unit={meta?.unit || undefined} autoFocus />}
      </Field>
      <Checkbox checked={immediately} onChange={setImmediately}>Có hiệu lực ngay khi lưu</Checkbox>
      {!immediately && (
        <Field name="effectiveFrom" label="Có hiệu lực từ" required>
          <Input type="datetime-local" value={effectiveFrom} min={toLocalInput(new Date())} onChange={(e) => setEffectiveFrom(e.target.value)} />
        </Field>
      )}
      <Field name="note" label="Ghi chú">
        <TextArea rows={2} value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}
