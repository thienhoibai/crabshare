/* Sinh tệp src/shared/ui/iconPaths.gen.ts từ các biểu tượng @phosphor-icons/react mà CrabShare sử dụng.
   Chỉ trích xuất 4 weight dùng thật (regular, bold, fill, duotone) thành chuỗi SVG tĩnh để:
   - Không nạp gói runtime ~7 MB (9.072 cây React element) trong Vite dev/Playwright.
   - Rollup tree-shake từng biểu tượng theo chunk trang trong bản production. */
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { renderToStaticMarkup } from 'react-dom/server'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const webRoot = path.resolve(__dirname, '..')
const defsDir = path.join(webRoot, 'node_modules', '@phosphor-icons', 'react', 'dist', 'defs')
const outFile = path.join(webRoot, 'src', 'shared', 'ui', 'iconPaths.gen.ts')

const WEIGHTS = ['regular', 'bold', 'fill', 'duotone']

const PHOSPHOR_ICONS = [
  'ArrowBendUpLeft', 'ArrowClockwise', 'ArrowCounterClockwise', 'ArrowDown', 'ArrowLeft',
  'ArrowRight', 'ArrowsClockwise', 'ArrowsLeftRight', 'ArrowSquareOut', 'ArrowUpRight',
  'Bank', 'Bell', 'BellRinging', 'BookOpen', 'Broadcast', 'Building', 'Buildings', 'Calculator',
  'CalendarBlank', 'CalendarCheck', 'CalendarDots', 'Camera', 'CaretDown', 'CaretLeft',
  'CaretRight', 'CaretUp', 'CaretUpDown', 'ChatCenteredText', 'ChatCircleDots', 'Chats', 'Check',
  'CheckCircle', 'Checks', 'CheckSquare', 'CheckSquareOffset', 'CircleNotch',
  'ClipboardText', 'Clock', 'Copy', 'CopySimple', 'CornersOut', 'Cpu', 'CreditCard',
  'Crop', 'Crosshair', 'Cube', 'CubeFocus', 'CursorClick', 'DeviceMobile', 'DotsThreeVertical', 'DownloadSimple', 'Drop', 'Eraser',
  'Eye', 'EyeSlash', 'FileArrowUp', 'FilePlus', 'FileText', 'Flag', 'FlagBanner',
  'Flask', 'FloppyDisk', 'Gavel', 'Gear', 'Globe', 'GridNine', 'HandCoins', 'Handshake',
  'HourglassMedium', 'House', 'IdentificationCard', 'Image', 'ImageBroken', 'Info',
  'Key', 'Lightning', 'List', 'ListBullets', 'ListChecks', 'Lock', 'LockKey', 'LockOpen',
  'MagnifyingGlass', 'MagnifyingGlassMinus', 'MagnifyingGlassPlus', 'MapPin',
  'Megaphone', 'Minus', 'NotePencil', 'Package', 'PaperPlaneRight', 'Pause',
  'PauseCircle', 'PencilSimple', 'PencilSimpleLine', 'Plant', 'Play', 'PlugsConnected',
  'Plus', 'PlusSquare', 'Printer', 'Prohibit', 'QrCode', 'Question', 'Receipt', 'Ruler', 'Scales',
  'Scan', 'Scroll', 'SealCheck', 'Shield', 'ShieldCheck', 'ShoppingBag', 'Shuffle', 'Signature',
  'SignIn', 'SignOut', 'Sparkle', 'Spiral', 'SquaresFour', 'Stack', 'Star', 'Storefront', 'Sun',
  'ThumbsDown', 'ThumbsUp', 'Timer', 'Trash', 'Tray', 'Truck', 'UploadSimple',
  'UserCheck', 'UserCircle', 'Users', 'UserSwitch', 'Wallet', 'Warning', 'WarningCircle', 'WarningDiamond',
  'WifiHigh', 'WifiSlash', 'Wrench', 'X', 'XCircle',
]

const lines = [
  '/* Tệp sinh tự động bởi scripts/gen-icons.mjs từ @phosphor-icons/react — không sửa tay. */',
  'export interface IconPaths {',
  '  regular: string',
  '  bold: string',
  '  fill: string',
  '  duotone: string',
  '}',
  '',
]

for (const name of PHOSPHOR_ICONS) {
  const filePath = path.join(defsDir, `${name}.es.js`)
  if (!fs.existsSync(filePath)) {
    throw new Error(`Không tìm thấy Phosphor def: ${filePath}`)
  }
  const mod = await import(pathToFileURL(filePath).href)
  const map = mod.default
  const entry = {}
  for (const w of WEIGHTS) {
    const el = map.get(w)
    if (!el) throw new Error(`Thiếu weight "${w}" cho icon ${name}`)
    const markup = renderToStaticMarkup(el)
    if (!markup) throw new Error(`SVG rỗng cho ${name}/${w}`)
    entry[w] = markup
  }
  lines.push(`export const ${name}Paths: IconPaths = ${JSON.stringify(entry)}`)
}

lines.push('')
fs.writeFileSync(outFile, lines.join('\n'), 'utf8')
const sizeKb = (fs.statSync(outFile).size / 1024).toFixed(1)
console.log(`Generated ${PHOSPHOR_ICONS.length} icons -> ${path.relative(webRoot, outFile)} (${sizeKb} kB)`)
