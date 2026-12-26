/* Sơ đồ 3D của cả trại hoặc một Lô: chỉ tải và vẽ các kệ của trang đang xem. */
import { useMemo } from 'react'
import { OpError, OpLoading } from '../../../../shared/ui/console'
import type { BoxLayoutItem, BoxRackSummary, BoxSpot } from '../boxTypes'
import { rackKeyOf } from '../racks'
import RackPagerBar, { phaseLabel } from './RackPagerBar'
import Rack3DView, { type Rack3DViewProps } from './Rack3DView'
import { useRackPages } from './useRackPages'

type Props = Omit<Rack3DViewProps, 'items' | 'rackSlots' | 'frame' | 'focusRack' | 'emptyNote' | 'selectedSlotId' | 'onSelectBox'> & {
  racks: readonly BoxRackSummary[]
  batchCode?: string
  selected: BoxSpot | null
  highlighted: BoxSpot | null
  onSelect: (spot: BoxSpot | null) => void
}

export default function Rack3DPaged({ racks, batchCode, filterPhase = '', selected, highlighted, focusToken, onSelect, ...view }: Props) {
  const spot = highlighted ?? selected
  const pages = useRackPages(racks, {
    batchCode,
    filterPhase,
    target: spot && { rackKey: rackKeyOf(spot.rack), token: `${focusToken}:${highlighted?.slotId ?? ''}:${selected?.slotId ?? ''}` },
  })
  // Kệ trả đủ mọi hộp; đang lọc theo Lô thì chỉ vẽ hộp của Lô.
  const drawn = useMemo(() => (batchCode ? pages.items.filter((b) => b.batchCode === batchCode) : pages.items), [pages.items, batchCode])

  return (
    <div className="op-stack">
      <RackPagerBar pages={pages} filterPhase={filterPhase} />
      {pages.query.isPlaceholderData && <span className="op-busy" aria-hidden="true" />}
      {pages.query.isError ? (
        <OpError error={pages.query.error} onRetry={() => void pages.query.refetch()} />
      ) : pages.page && !pages.query.data ? (
        <OpLoading label="Đang tải các kệ…" />
      ) : (
        <Rack3DView
          {...view}
          items={pages.page ? drawn : []}
          rackSlots={pages.items}
          filterPhase={filterPhase}
          frame={pages.frame}
          focusRack={pages.rackFocus}
          emptyNote={pages.page ? undefined : `Không có hộp nào ở trạng thái “${phaseLabel(filterPhase)}”. Hãy chọn “Mọi trạng thái” để xem lại toàn bộ kệ.`}
          focusToken={focusToken}
          selectedSlotId={spot?.slotId ?? null}
          onSelectBox={(box: BoxLayoutItem | null) => onSelect(box && { slotId: box.slotId, rack: pages.rackOf(box), box })}
        />
      )}
    </div>
  )
}
