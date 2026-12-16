/* Bán kính giao do người nuôi đặt cho từng Lô (BR-048, quyết định 05/12/2026): 50–300 km, không có phụ phí giao.
   Xa hơn LONG_DISTANCE_FROM_KM thì người mua phải xác nhận cam kết giao xa trước khi đặt. */
export const MIN_DELIVERY_KM = 50
export const MAX_DELIVERY_KM = 300
export const DEFAULT_DELIVERY_KM = 100
export const LONG_DISTANCE_FROM_KM = 50

export const deliveryPolicy = `Giá đã gồm giao trong bán kính của Lô, không có phụ phí giao. Xa hơn ${LONG_DISTANCE_FROM_KM} km người mua phải xác nhận cua có thể yếu đi khi vận chuyển.`

export const radiusHint = `Từ ${MIN_DELIVERY_KM} đến ${MAX_DELIVERY_KM} km. Khách xa hơn ${LONG_DISTANCE_FROM_KM} km phải xác nhận cam kết cua có thể yếu khi giao xa.`

export const radiusError = (km: number | null) =>
  km == null
    ? undefined
    : km < MIN_DELIVERY_KM
      ? `Bán kính giao tối thiểu ${MIN_DELIVERY_KM} km (tối đa ${MAX_DELIVERY_KM} km).`
      : km > MAX_DELIVERY_KM
        ? `Bán kính giao tối đa ${MAX_DELIVERY_KM} km (tối thiểu ${MIN_DELIVERY_KM} km).`
        : undefined
