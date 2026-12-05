export const inspectionLightCycle = [
  { value: 'red', label: 'Đỏ' },
  { value: 'yellow', label: 'Vàng' },
  { value: 'white', label: 'Trắng' },
  { value: 'flashing', label: 'Nhấp nháy 3 màu' },
] as const

export type InspectionLight = typeof inspectionLightCycle[number]['value']

export type ImageRegion = { x: number; y: number; width: number; height: number }

type ReviewResult =
  | { kind: 'quality'; reason: string }
  | { kind: 'no-signal' }
  | { kind: 'candidate'; region: ImageRegion }

// Yellow light suppresses blue even on an empty shell. Measure the excess of red
// over green instead, relative to the background of this particular selection.
// Both modes highlight colour for review; neither estimates a probability of roe.
type ReviewLight = Extract<InspectionLight, 'white' | 'yellow'>
function chroma(red: number, green: number, blue: number, light: ReviewLight) {
  return light === 'yellow' ? (red - green) / Math.max(1, red + green) : (red - blue) / (red + green + blue)
}

export function reviewRoeImage({ data, width, height }: ImageData, light: ReviewLight = 'white'): ReviewResult {
  if (width < 40 || height < 40) {
    return { kind: 'quality', reason: 'Vùng chọn quá nhỏ. Hãy chọn vùng rộng hơn bên trong mai.' }
  }

  const total = width * height
  const chromaBins = new Uint32Array(101)
  let readable = 0
  let clipped = 0
  for (let i = 0; i < data.length; i += 4) {
    const red = data[i], green = data[i + 1], blue = data[i + 2]
    if (green >= 245 || (red >= 253 && green >= 215)) clipped++
    if (red + green + blue < 96 || red >= 250 || green >= 245 || blue >= 250) continue
    readable++
    chromaBins[Math.round((chroma(red, green, blue, light) + 1) * 50)]++
  }
  if (clipped > total * .08 || readable < total * .45) {
    return { kind: 'quality', reason: 'Vùng chọn quá tối hoặc bị lóa. Hãy giảm ánh sáng lọt vào camera và chụp lại.' }
  }

  let medianBin = 0
  let cumulative = chromaBins[0]
  while (cumulative < readable / 2) cumulative += chromaBins[++medianBin]
  const background = medianBin / 50 - 1
  const threshold = light === 'yellow' ? Math.max(.20, background + .14) : Math.max(.13, background + .10)

  const mask = new Uint8Array(total)
  for (let pixel = 0; pixel < total; pixel++) {
    const i = pixel * 4
    const red = data[i], green = data[i + 1], blue = data[i + 2]
    const sum = red + green + blue
    if (sum >= 96 && red < 250 && green < 245 && blue < 250
      && green >= red * .37 && red - green >= 12 && green - blue >= 8
      && chroma(red, green, blue, light) >= threshold) {
      mask[pixel] = 1
    }
  }

  // Use a contiguous patch and ignore light entering through the edge of the selection.
  const queue = new Int32Array(total)
  const margin = Math.max(2, Math.floor(Math.min(width, height) * .03))
  let bestSize = Math.max(24, Math.ceil(total * .012))
  let best: ImageRegion | null = null
  for (let pixel = 0; pixel < total; pixel++) {
    if (!mask[pixel]) continue
    mask[pixel] = 0
    queue[0] = pixel
    let end = 1
    let minX = width, maxX = 0, minY = height, maxY = 0
    for (let cursor = 0; cursor < end; cursor++) {
      const index = queue[cursor]
      const x = index % width
      const y = Math.floor(index / width)
      minX = Math.min(minX, x)
      minY = Math.min(minY, y)
      maxX = Math.max(maxX, x)
      maxY = Math.max(maxY, y)
      for (const neighbor of [x > 0 ? index - 1 : -1, x < width - 1 ? index + 1 : -1, index - width, index + width]) {
        if (!mask[neighbor]) continue
        mask[neighbor] = 0
        queue[end++] = neighbor
      }
    }
    if (end < bestSize || minX < margin || minY < margin || maxX >= width - margin || maxY >= height - margin) continue
    const patchWidth = maxX - minX + 1
    const patchHeight = maxY - minY + 1
    if (patchWidth < 6 || patchHeight < 6 || end < patchWidth * patchHeight * .18) continue
    best = { x: minX, y: minY, width: patchWidth, height: patchHeight }
    bestSize = end
  }

  return best ? { kind: 'candidate', region: best } : { kind: 'no-signal' }
}
