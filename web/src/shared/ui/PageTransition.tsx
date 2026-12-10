import type { ReactNode } from 'react'

/** Hiệu ứng chuyển trang mượt (opacity + translateY nhẹ, GPU-composited, không chặn thao tác chuột). */
export function PageTransition({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <div className={className ? `cs-page-enter ${className}` : 'cs-page-enter'}>{children}</div>
}
