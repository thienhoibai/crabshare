import type { ReactNode } from 'react'
import { AlertTriangle, FileText, Image as ImageIcon, Layers } from '../../../shared/ui/icons'
import { OpLoading, OpMore, OpPanel } from '../../../shared/ui/console'

export type TaskKind = 'urgent' | 'log' | 'evidence' | 'info'

export type DashboardTask = {
  key: string
  title: string
  detail: string
  action: string
  relatedHref?: string
  relatedLabel?: string
  critical?: boolean
  kind?: TaskKind
  badge?: string
} & ({ href: string; onClick?: never } | { href?: never; onClick: () => void })

const KIND_META: Record<TaskKind, { label: string; icon: typeof AlertTriangle }> = {
  urgent: { label: 'Khẩn', icon: AlertTriangle },
  log: { label: 'Nhật ký', icon: FileText },
  evidence: { label: 'Giải trình', icon: ImageIcon },
  info: { label: 'Vận hành', icon: Layers },
}

function resolveKind(task: DashboardTask): TaskKind {
  if (task.kind) return task.kind
  if (task.critical) return 'urgent'
  if (task.relatedHref) return 'evidence'
  return 'log'
}

function Rows({ tasks, highlight = false }: { tasks: DashboardTask[]; highlight?: boolean }) {
  return (
    <ul className="farm-tasks">
      {tasks.map((task, index) => {
        const { key, title, detail, action, href, onClick, relatedHref, relatedLabel, critical, badge } = task
        const kind = resolveKind(task)
        const meta = KIND_META[kind]
        const Icon = meta.icon
        const tagText = badge ?? (critical ? 'Khẩn' : meta.label)
        const className = `rd-btn rd-btn--sm ${highlight && index === 0 ? 'rd-btn--primary' : 'rd-btn--ghost'}`
        return (
          <li key={key} className={`farm-task${critical ? ' farm-task--critical' : ''}`}>
            <div className="farm-task__top">
              <span className={`farm-task__icon farm-task__icon--${kind}`} aria-hidden="true">
                <Icon size={16} />
              </span>
              <div className="farm-task__body">
                <div className="farm-task__head">
                  <span className={`farm-task__tag farm-task__tag--${kind}`}>{tagText}</span>
                  <strong className="farm-task__title">{title}</strong>
                </div>
                <p>{detail}</p>
              </div>
            </div>
            <div className="farm-actions farm-task__actions">
              {href ? <a className={className} href={href}>{action}</a> :
                <button className={className} type="button" onClick={onClick}>{action}</button>}
              {relatedHref && <a className="rd-btn rd-btn--sm rd-btn--ghost" href={relatedHref}>{relatedLabel ?? 'Giải trình ảnh'}</a>}
            </div>
          </li>
        )
      })}
    </ul>
  )
}

export default function TaskList({ title, tasks, loading, incomplete, priority = false, action }: {
  title: string
  tasks: DashboardTask[]
  loading: boolean
  incomplete: boolean
  priority?: boolean
  action?: ReactNode
}) {
  return (
    <OpPanel title={title} action={action} className="farm-task-panel">
      {tasks.length > 0 && <Rows tasks={priority ? tasks.slice(0, 4) : tasks} highlight={priority} />}
      {priority && tasks.length > 4 && <OpMore label={`Xem thêm ${tasks.length - 4} việc khác`}><Rows tasks={tasks.slice(4)} /></OpMore>}
      {loading && <OpLoading label="Đang tải công việc…" />}
      {incomplete && <p className="rd-muted" role="status">Có nguồn dữ liệu công việc chưa tải được.</p>}
      {!tasks.length && !loading && !incomplete && <p className="rd-muted">Không có việc đang chờ.</p>}
    </OpPanel>
  )
}
