/** Số con đặt được: từ mức tối thiểu và không để lại phần lẻ dưới mức đó. Trả câu giải thích, null khi hợp lệ. Máy chủ kiểm tra lại cùng luật. */
export function quantityProblem(crabs: number, available: number, minimum: number): string | null {
  if (crabs > available) return `Lô chỉ còn ${available} con.`
  if (crabs === available) return null
  if (available < minimum) return `Lô chỉ còn ${available} con, bạn cần mua hết.`
  if (crabs < minimum) return `Mỗi đơn tối thiểu ${minimum} con.`
  const left = available - crabs
  if (left >= minimum) return null
  return available < 2 * minimum
    ? `Lô còn ${available} con, mua ${crabs} con sẽ để lại ${left} con lẻ không bán được. Bạn cần mua hết ${available} con.`
    : `Mua ${crabs} con sẽ để lại ${left} con lẻ không bán được. Bạn đặt từ ${minimum} đến ${available - minimum} con, hoặc mua hết ${available} con.`
}
