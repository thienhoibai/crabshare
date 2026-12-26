/* Khoá và tên gọi của một kệ, dùng chung cho mọi màn chọn kệ. */
import type { BoxLayoutItem, BoxRackSummary, RackRef } from './boxTypes'

/** Mã dãy hiển thị của nhóm hộp chưa xếp kệ. */
export const LOOSE_ROW_CODE = 'Lẻ'

export const rackUnitKey = (row: string, rackNo: number) => `${row}|${rackNo}`
export const rackKeyOf = (rack: RackRef) => rackUnitKey(rack.isLoose ? LOOSE_ROW_CODE : rack.rowCode ?? '', rack.rackNo)

/** Tên kệ: tên chủ trại đặt, chưa đặt thì "Kệ 3", trại nhiều dãy thì "Kệ B3". Hộp lẻ nhiều nhóm thì đánh số nhóm. */
export function rackNamer(racks: readonly BoxRackSummary[]) {
  const multiRow = new Set(racks.filter((r) => !r.isLoose).map((r) => r.rowCode)).size > 1
  const manyLoose = racks.filter((r) => r.isLoose).length > 1
  return (r: BoxRackSummary) => r.isLoose
    ? (manyLoose ? `Hộp lẻ ${r.rackNo}` : 'Hộp lẻ')
    : r.rackName?.trim() || (multiRow ? `Kệ ${r.rowCode}${r.rackNo}` : `Kệ ${r.rackNo}`)
}

/** Hộp trống nhận được cua của Lô: chưa thuộc Lô nào hoặc chính Lô này đang giữ. */
export const isFreeFor = (box: Pick<BoxLayoutItem, 'slotCode' | 'status' | 'batchCode'>, batchCode: string | null) =>
  box.status === 'Available' && !!box.slotCode && (!box.batchCode || box.batchCode === batchCode)
