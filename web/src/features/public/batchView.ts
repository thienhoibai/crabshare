/* Phần dùng chung của trang danh sách và trang chi tiết Lô công khai. */
import type { AvailabilityResponse, ExploreBatchResponse } from '../../shared/api/api.gen'

/** Lô P đang nhận góp vốn. */
export const isFunding = (b: Pick<ExploreBatchResponse, 'status' | 'batchMode'>) => b.batchMode === 'P' && b.status === 'Funding'

/** Lô có bảng chào giá và còn trong giai đoạn nhận đặt trước (Lô P mở xuyên suốt Gọi vốn, Mua nguồn và Đang lưu nuôi). */
export const takesPreorders = (b: Pick<ExploreBatchResponse, 'offers' | 'preorderDeadline' | 'status'> & { batchMode?: string }) =>
  b.offers.length > 0 &&
  (b.batchMode === 'P'
    ? ['Funding', 'Sourcing', 'InProduction'].includes(b.status)
    : !['Harvesting', 'Selling', 'Closed', 'Cancelled', 'Settlement', 'Settling', 'AwaitingSettlement', 'Liquidating', 'ClosingNoStock'].includes(b.status) &&
      (!b.preorderDeadline || Date.parse(b.preorderDeadline) > Date.now()))

/** Lô P đang gom vốn nhưng chưa có con cua nào được cấp vốn xác nhận để mở suất đặt cọc (BR-055). */
export const isAwaitingFundingForPreorder = (b: Pick<ExploreBatchResponse, 'status' | 'batchMode'>, sellableCrabs: number) =>
  b.batchMode === 'P' && b.status === 'Funding' && sellableCrabs <= 0

/** Lô P đã mở suất theo phần vốn hiện có nhưng khách đã đặt kín, vẫn còn hạn nhận thêm vốn góp. */
export const isTemporarilyFullPreorder = (
  b: Pick<ExploreBatchResponse, 'status' | 'batchMode' | 'remainingCapital'>,
  sellableCrabs: number,
  remaining: number,
) => b.batchMode === 'P' && b.status === 'Funding' && sellableCrabs > 0 && remaining <= 0 && (b.remainingCapital ?? 0) > 0

/** Số con còn đặt được bị giới hạn bởi tồn của cả lô và tồn theo từng quy cách. */
export const preorderRemaining = (a: AvailabilityResponse) =>
  Math.min(a.remainingCrabs, a.specs.reduce((sum, spec) => sum + spec.remaining, 0))

/** Tình trạng đặt trước theo số lượng còn lại mới nhất, dùng chung cho chi tiết lô và form đặt trước. */
export function preorderUnavailable(
  a: AvailabilityResponse,
  batch?: Pick<ExploreBatchResponse, 'batchMode' | 'status' | 'remainingCapital'>,
): string | null {
  if (!a.acceptingPreorders) return 'Lô này hiện không nhận đặt trước.'
  if (a.specs.length === 0) return 'Lô chưa có bảng chào giá.'
  if (batch && isAwaitingFundingForPreorder(batch, a.sellableCrabs)) {
    return 'Đang gom vốn — sắp mở đặt cọc ngay khi có khoản góp vốn được xác nhận.'
  }
  const remaining = preorderRemaining(a)
  if (batch && isTemporarilyFullPreorder(batch, a.sellableCrabs, remaining)) {
    return 'Tạm kín suất — mở thêm khi có vốn mới.'
  }
  if (remaining <= 0) return 'Lô đã hết số lượng có thể đặt trước.'
  return remaining < a.minOrderCrabs ? `Số lượng còn lại chưa đủ cho đơn tối thiểu ${a.minOrderCrabs} con.` : null
}

/** "380.000 đ – 520.000 đ / kg" từ bảng chào giá. */
export function priceRange(offers: { pricePerKg: number }[]): string | null {
  if (offers.length === 0) return null
  const prices = offers.map((o) => o.pricePerKg)
  const min = Math.min(...prices)
  const max = Math.max(...prices)
  // Khoảng giá ghi gọn "480.000 – 560.000 đ/kg"; khoảng trắng không ngắt giữ "đ/kg" dính với số, chỉ được xuống dòng ở dấu gạch.
  const num = (v: number) => new Intl.NumberFormat('vi-VN').format(Math.round(v))
  return min === max ? `${num(min)} đ / kg` : `${num(min)} – ${num(max)} đ/kg`
}

/** Giải thích ngắn về phương thức của Lô, dùng lời của BR v1.5. */
export const MODE_NOTE: Record<string, string> = {
  P: 'Lô P: nhà đầu tư góp vốn, người nuôi lưu nuôi và bán. Sau khi bán xong, phần còn lại chia theo tỷ lệ vốn góp sau khi trừ chi phí chuẩn, phí nền tảng và thù lao người nuôi.',
  T: 'Lô T: nền tảng bỏ vốn thu mua và bán lại cho khách đặt trước. Không gọi vốn từ nhà đầu tư.',
  A: 'Lô A: nền tảng bán hộ người nuôi và nhận hoa hồng theo hợp đồng đại lý. Không gọi vốn từ nhà đầu tư.',
}
