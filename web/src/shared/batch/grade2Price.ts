/** Giá cua loại 2 = giá cua Đạt cùng khoảng cân trừ tỷ lệ giảm của Lô. Cùng cách làm tròn với máy chủ (Grade2Pricing). */
export const grade2Price = (passPricePerKg: number, discountPct: number) => Math.round((passPricePerKg * (100 - discountPct)) / 100)
