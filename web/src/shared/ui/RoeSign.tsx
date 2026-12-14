import { OpBadge } from './console'

export function RoeSign({ value }: { value?: boolean | null }) {
  if (value == null) return <small className="op-muted">Chưa có kết quả nhận diện gạch</small>
  return <OpBadge tone={value ? 'warn' : 'info'}>{value ? 'Có dấu hiệu có gạch' : 'Không có dấu hiệu có gạch'}</OpBadge>
}
