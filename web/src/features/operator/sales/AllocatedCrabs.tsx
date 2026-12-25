/* Danh sách từng con cua đã giữ cho một đợt giao: hộp để lấy cua, mã, cân lúc phân hạng.
   Dùng trong chi tiết đợt giao và trang chuyến giao. GET /api/batches/{code}/allocations. */
import type { AllocationResponse } from '../../../shared/api/api.gen'
import { OpBadge, OpMore, OpTable } from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { fmtNum } from './common'
import { shortCode } from '../../../shared/lib/shortCode'

/** Cua đang giữ hoặc đã xuất cho đúng một đợt giao, xếp theo số hộp để đi lấy lần lượt. */
export const crabsOf = (all: AllocationResponse[] | undefined, orderNo: string, seq: number) =>
  (all ?? []).filter((a) => a.orderNo === orderNo && a.trancheSeq === seq && !a.releasedAt)
    .sort((a, b) => (a.slotCode ?? '~').localeCompare(b.slotCode ?? '~') || a.crabCode.localeCompare(b.crabCode))

export function AllocatedCrabs({ crabs }: { crabs: AllocationResponse[] }) {
  const { specName } = useSpecName()
  if (crabs.length === 0) return null
  const specs = new Set(crabs.map((a) => a.crabSpecCode ?? a.lineSpecCode))
  return (
    <OpMore label="Cua đã phân bổ" count={crabs.length} defaultOpen>
      <OpTable rows={crabs} rowKey={(a) => a.crabCode} columns={[
        { key: 'box', header: 'Hộp', cell: (a) => a.slotCode
          // Cua chưa xuất mà không còn ở hộp (bị trả về, hoặc duyệt trước khi giữ hộp) thì số này chỉ là hộp cũ.
          ? <><b className="op-mono">{a.slotCode}</b>{a.inBox === false && a.status === 'Active' && <><br /><small className="rd-muted">Hộp cũ, cần kiểm</small></>}</>
          : 'Chưa ghi' },
        { key: 'crab', header: 'Mã cua', cell: (a) => <span className="op-mono">{shortCode(a.crabCode)}</span> },
        ...(specs.size > 1 || crabs.some((a) => a.isSubstitution) ? [{
          key: 'spec', header: 'Quy cách', cell: (a: AllocationResponse) => <>{specName(a.crabSpecCode ?? a.lineSpecCode) || '—'}{a.isSubstitution && <> <OpBadge tone="gold">Thay hạng</OpBadge></>}</>,
        }] : []),
        { key: 'weight', header: 'Cân lúc phân hạng', num: true, cell: (a) => a.weightG == null ? '—' : fmtNum(a.weightG, 'g') },
      ]} />
    </OpMore>
  )
}
