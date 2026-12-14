/* Thông báo nổi ở góc màn hình. Gọi toast('Đã lưu.') ở bất kỳ đâu; <ToastHost /> đặt một lần trong khung gốc. */
import { useSyncExternalStore, type CSSProperties } from 'react'
import { cn } from '../../lib/cn'
import { AlertTriangle, CheckCircle2, Info, X } from '../icons'

export type ToastTone = 'ok' | 'danger' | 'info'

interface ToastItem {
  id: number
  text: string
  tone: ToastTone
  leaving: boolean
  durationMs: number
  remainingMs: number
  startedAt: number
  timer?: number
}

const LEAVE_DURATION_MS = 220

let items: ToastItem[] = []
let nextId = 1
const listeners = new Set<() => void>()
const emit = () => listeners.forEach((l) => l())

function scheduleDismiss(id: number, delayMs: number) {
  const target = items.find((i) => i.id === id)
  if (!target || target.leaving) return
  if (target.timer !== undefined) window.clearTimeout(target.timer)
  const timer = window.setTimeout(() => dismissToast(id), delayMs)
  items = items.map((i) => (i.id === id ? { ...i, startedAt: Date.now(), timer } : i))
}

export function dismissToast(id: number) {
  const target = items.find((i) => i.id === id)
  if (!target || target.leaving) return
  if (target.timer !== undefined) window.clearTimeout(target.timer)
  items = items.map((i) => (i.id === id ? { ...i, leaving: true, timer: undefined } : i))
  emit()
  window.setTimeout(() => {
    items = items.filter((i) => i.id !== id)
    emit()
  }, LEAVE_DURATION_MS)
}

function pauseToast(id: number) {
  const target = items.find((i) => i.id === id)
  if (!target || target.leaving || target.timer === undefined) return
  window.clearTimeout(target.timer)
  const elapsed = Date.now() - target.startedAt
  const remainingMs = Math.max(300, target.remainingMs - elapsed)
  items = items.map((i) => (i.id === id ? { ...i, remainingMs, timer: undefined } : i))
}

function resumeToast(id: number) {
  const target = items.find((i) => i.id === id)
  if (!target || target.leaving || target.timer !== undefined) return
  scheduleDismiss(id, target.remainingMs)
}

export function toast(text: string, tone: ToastTone = 'ok') {
  const id = nextId++
  const durationMs = tone === 'danger' ? 7000 : 4000
  const entry: ToastItem = {
    id,
    text,
    tone,
    leaving: false,
    durationMs,
    remainingMs: durationMs,
    startedAt: Date.now(),
  }
  const active = items.filter((i) => !i.leaving)
  const dropped = active.slice(0, Math.max(0, active.length - 3))
  for (const d of dropped) {
    if (d.timer !== undefined) window.clearTimeout(d.timer)
  }
  const keptIds = new Set(active.slice(-3).map((i) => i.id))
  items = [...items.filter((i) => i.leaving || keptIds.has(i.id)), entry]
  emit()
  scheduleDismiss(id, durationMs)
}

const subscribe = (listener: () => void) => {
  listeners.add(listener)
  return () => { listeners.delete(listener) }
}

export function ToastHost() {
  const list = useSyncExternalStore(subscribe, () => items)
  return (
    <div className="op-toasts" aria-live="polite">
      {list.map((t) => {
        const Icon = t.tone === 'danger' ? AlertTriangle : t.tone === 'info' ? Info : CheckCircle2
        return (
          <div
            key={t.id}
            className={cn('op-toast', t.tone !== 'ok' && `is-${t.tone}`, t.leaving && 'is-leaving')}
            role={t.tone === 'danger' ? 'alert' : 'status'}
            style={{ '--toast-duration': `${t.durationMs}ms` } as CSSProperties}
            onMouseEnter={() => pauseToast(t.id)}
            onMouseLeave={() => resumeToast(t.id)}
            onFocus={() => pauseToast(t.id)}
            onBlur={() => resumeToast(t.id)}
          >
            <Icon size={18} weight="fill" aria-hidden="true" />
            <span className="op-toast__text">{t.text}</span>
            <button
              type="button"
              className="op-toast__close"
              aria-label="Đóng thông báo"
              onClick={() => dismissToast(t.id)}
            >
              <X size={14} aria-hidden="true" />
            </button>
            <span className="op-toast__bar" aria-hidden="true" />
          </div>
        )
      })}
    </div>
  )
}
