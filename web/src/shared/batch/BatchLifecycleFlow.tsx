/* Thanh tiến trình vòng đời của Lô trước khi vào giai đoạn bán hàng / quyết toán.
   Tránh hiển thị nhầm 6 dấu tích "Đủ điều kiện quyết toán" khi Lô mới đang gọi vốn, mua cua, lưu nuôi hoặc thu hoạch. */
import { OpFlow, type FlowStep } from '../ui/console'

const SETTLEMENT_STAGES = new Set([
  'Selling',
  'ClosingNoStock',
  'Liquidating',
  'AwaitingSettlement',
  'Settling',
  'Settlement',
  'Closed',
])

export function isSettlementStage(status: string | null | undefined): boolean {
  return !!status && SETTLEMENT_STAGES.has(status)
}

interface StageDef {
  key: string
  title: string
  matches: string[]
}

export function BatchLifecycleFlow({
  status,
  batchMode = 'P',
  hasHolding = true,
}: {
  status: string
  batchMode?: string
  hasHolding?: boolean
}) {
  const stages: StageDef[] = [
    ...(batchMode === 'P' ? [{ key: 'funding', title: 'Gọi vốn & nhận đặt cọc', matches: ['Funding'] }] : []),
    { key: 'sourcing', title: 'Mua cua nguồn & kiểm đầu vào', matches: ['Sourcing'] },
    ...(hasHolding ? [{ key: 'holding', title: 'Lưu nuôi tại trại', matches: ['InProduction'] }] : []),
    { key: 'harvest', title: hasHolding ? 'Thu hoạch & phân hạng' : 'Đo & phân hạng', matches: ['Harvesting'] },
    { key: 'selling', title: status === 'ClosingNoStock' ? 'Xử lý đợt giao thiếu cua' : 'Giao đơn & bán hàng', matches: ['Selling', 'ClosingNoStock', 'Liquidating'] },
    { key: 'settlement', title: 'Chốt sổ & quyết toán', matches: ['AwaitingSettlement', 'Settling', 'Settlement', 'Closed'] },
  ]

  const currentIdx = stages.findIndex((s) => s.matches.includes(status))
  const steps: FlowStep[] = stages.map((stage, idx) => ({
    title: stage.title,
    sub: idx === currentIdx ? 'Đang ở bước này' : undefined,
    state: currentIdx > idx ? 'done' : idx === currentIdx ? 'now' : 'todo',
  }))

  return (
    <>
      <OpFlow steps={steps} />
      <p className="rd-muted">Chưa tới kỳ quyết toán. Hệ thống bắt đầu kiểm 6 điều kiện chốt sổ từ giai đoạn giao bán.</p>
    </>
  )
}
