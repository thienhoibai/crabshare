/* Bộ icon tập trung của CrabShare dựng từ SVG chuẩn của Phosphor Icons (sinh sẵn ở iconPaths.gen.ts).
   Không kéo runtime @phosphor-icons/react (~7 MB ở Vite dev), tự động gắn aria-hidden="true" khi không có
   aria-label/alt, và giữ nguyên 4 weight ('regular' | 'bold' | 'fill' | 'duotone') + Rollup tree-shaking. */
import { forwardRef, type SVGAttributes } from 'react'
import {
  type IconPaths,
  ArrowBendUpLeftPaths,
  ArrowClockwisePaths,
  ArrowCounterClockwisePaths,
  ArrowDownPaths,
  ArrowLeftPaths,
  ArrowRightPaths,
  ArrowsClockwisePaths,
  ArrowsLeftRightPaths,
  ArrowSquareOutPaths,
  ArrowUpRightPaths,
  BankPaths,
  BellPaths,
  BellRingingPaths,
  BookOpenPaths,
  BroadcastPaths,
  BuildingPaths,
  BuildingsPaths,
  CalculatorPaths,
  CalendarBlankPaths,
  CalendarCheckPaths,
  CalendarDotsPaths,
  CameraPaths,
  CaretDownPaths,
  CaretLeftPaths,
  CaretRightPaths,
  CaretUpDownPaths,
  CaretUpPaths,
  ChatCenteredTextPaths,
  ChatCircleDotsPaths,
  ChatsPaths,
  CheckCirclePaths,
  CheckPaths,
  ChecksPaths,
  CheckSquareOffsetPaths,
  CheckSquarePaths,
  CircleNotchPaths,
  ClipboardTextPaths,
  ClockPaths,
  CopyPaths,
  CopySimplePaths,
  CornersOutPaths,
  CpuPaths,
  CreditCardPaths,
  CropPaths,
  CrosshairPaths,
  CubeFocusPaths,
  CubePaths,
  CursorClickPaths,
  DeviceMobilePaths,
  DotsThreeVerticalPaths,
  DownloadSimplePaths,
  DropPaths,
  EraserPaths,
  EyePaths,
  EyeSlashPaths,
  FileArrowUpPaths,
  FilePlusPaths,
  FileTextPaths,
  FlagBannerPaths,
  FlagPaths,
  FlaskPaths,
  FloppyDiskPaths,
  GavelPaths,
  GearPaths,
  GlobePaths,
  GridNinePaths,
  HandCoinsPaths,
  HandshakePaths,
  HourglassMediumPaths,
  HousePaths,
  IdentificationCardPaths,
  ImageBrokenPaths,
  ImagePaths,
  InfoPaths,
  KeyPaths,
  LightningPaths,
  ListBulletsPaths,
  ListChecksPaths,
  ListPaths,
  LockKeyPaths,
  LockOpenPaths,
  LockPaths,
  MagnifyingGlassMinusPaths,
  MagnifyingGlassPaths,
  MagnifyingGlassPlusPaths,
  MapPinPaths,
  MegaphonePaths,
  MinusPaths,
  NotePencilPaths,
  PackagePaths,
  PaperPlaneRightPaths,
  PauseCirclePaths,
  PausePaths,
  PencilSimpleLinePaths,
  PencilSimplePaths,
  PlantPaths,
  PlayPaths,
  PlugsConnectedPaths,
  PlusPaths,
  PlusSquarePaths,
  PrinterPaths,
  ProhibitPaths,
  QrCodePaths,
  QuestionPaths,
  ReceiptPaths,
  RulerPaths,
  ScalesPaths,
  ScanPaths,
  ScrollPaths,
  SealCheckPaths,
  ShieldCheckPaths,
  ShieldPaths,
  ShoppingBagPaths,
  ShufflePaths,
  SignaturePaths,
  SignInPaths,
  SignOutPaths,
  SparklePaths,
  SpiralPaths,
  SquaresFourPaths,
  StackPaths,
  StarPaths,
  StorefrontPaths,
  SunPaths,
  ThumbsDownPaths,
  ThumbsUpPaths,
  TimerPaths,
  TrashPaths,
  TrayPaths,
  TruckPaths,
  UploadSimplePaths,
  UserCheckPaths,
  UserCirclePaths,
  UsersPaths,
  UserSwitchPaths,
  WalletPaths,
  WarningCirclePaths,
  WarningDiamondPaths,
  WarningPaths,
  WifiHighPaths,
  WifiSlashPaths,
  WrenchPaths,
  XCirclePaths,
  XPaths,
} from './iconPaths.gen'

export type AppIconWeight = 'regular' | 'bold' | 'fill' | 'duotone'

export interface AppIconProps extends Omit<SVGAttributes<SVGSVGElement>, 'color' | 'dangerouslySetInnerHTML'> {
  size?: number | string
  color?: string
  weight?: AppIconWeight
  mirrored?: boolean
  alt?: string
  /** Tương thích ngược: strokeWidth >= 2.5 tự nâng lên weight="bold" nếu chưa truyền weight. */
  strokeWidth?: number | string
}

const escapeXml = (s: string) => s.replace(/[<>&]/g, (c) => (c === '<' ? '&lt;' : c === '>' ? '&gt;' : '&amp;'))

function createIcon(name: string, paths: IconPaths, defaultWeight: AppIconWeight = 'regular') {
  const Wrapped = forwardRef<SVGSVGElement, AppIconProps>(
    (
      {
        size = '1em',
        color = 'currentColor',
        weight,
        strokeWidth,
        mirrored = false,
        alt,
        'aria-label': ariaLabel,
        'aria-hidden': ariaHidden,
        focusable = 'false',
        ...rest
      },
      ref,
    ) => {
      const resolvedWeight: AppIconWeight =
        weight ?? (strokeWidth !== undefined && Number(strokeWidth) >= 2.5 ? 'bold' : defaultWeight)
      const labelled = Boolean(ariaLabel || alt)
      const inner = paths[resolvedWeight] ?? paths.regular
      const html = alt ? `<title>${escapeXml(alt)}</title>${inner}` : inner
      return (
        <svg
          ref={ref}
          xmlns="http://www.w3.org/2000/svg"
          width={size}
          height={size}
          fill={color}
          viewBox="0 0 256 256"
          transform={mirrored ? 'scale(-1, 1)' : undefined}
          aria-label={ariaLabel}
          aria-hidden={labelled ? ariaHidden : (ariaHidden ?? true)}
          focusable={focusable}
          dangerouslySetInnerHTML={{ __html: html }}
          {...rest}
        />
      )
    },
  )
  Wrapped.displayName = name
  return Wrapped
}

export type AppIcon = ReturnType<typeof createIcon>
/** Bí danh tương thích cho các khai báo kiểu cũ. */
export type LucideIcon = AppIcon

export const AlertCircle = /* @__PURE__ */ createIcon('AlertCircle', WarningCirclePaths)
export const AlertTriangle = /* @__PURE__ */ createIcon('AlertTriangle', WarningPaths)
export const ArrowDown = /* @__PURE__ */ createIcon('ArrowDown', ArrowDownPaths)
export const ArrowLeft = /* @__PURE__ */ createIcon('ArrowLeft', ArrowLeftPaths)
export const ArrowLeftRight = /* @__PURE__ */ createIcon('ArrowLeftRight', ArrowsLeftRightPaths)
export const ArrowRight = /* @__PURE__ */ createIcon('ArrowRight', ArrowRightPaths)
export const ArrowRightLeft = /* @__PURE__ */ createIcon('ArrowRightLeft', ArrowsLeftRightPaths)
export const ArrowUpRight = /* @__PURE__ */ createIcon('ArrowUpRight', ArrowUpRightPaths)
export const BadgeCheck = /* @__PURE__ */ createIcon('BadgeCheck', SealCheckPaths)
export const Ban = /* @__PURE__ */ createIcon('Ban', ProhibitPaths)
export const Bell = /* @__PURE__ */ createIcon('Bell', BellPaths)
export const BellRing = /* @__PURE__ */ createIcon('BellRing', BellRingingPaths)
export const BookOpen = /* @__PURE__ */ createIcon('BookOpen', BookOpenPaths)
export const Box = /* @__PURE__ */ createIcon('Box', CubePaths)
export const Boxes = /* @__PURE__ */ createIcon('Boxes', StackPaths)
export const Building = /* @__PURE__ */ createIcon('Building', BuildingPaths)
export const Building2 = /* @__PURE__ */ createIcon('Building2', BuildingsPaths)
export const Cable = /* @__PURE__ */ createIcon('Cable', PlugsConnectedPaths)
export const Calculator = /* @__PURE__ */ createIcon('Calculator', CalculatorPaths)
export const Calendar = /* @__PURE__ */ createIcon('Calendar', CalendarBlankPaths)
export const CalendarClock = /* @__PURE__ */ createIcon('CalendarClock', CalendarCheckPaths)
export const CalendarDays = /* @__PURE__ */ createIcon('CalendarDays', CalendarDotsPaths)
export const Camera = /* @__PURE__ */ createIcon('Camera', CameraPaths)
export const CaretUpDown = /* @__PURE__ */ createIcon('CaretUpDown', CaretUpDownPaths)
export const Check = /* @__PURE__ */ createIcon('Check', CheckPaths)
export const CheckCheck = /* @__PURE__ */ createIcon('CheckCheck', ChecksPaths)
export const CheckCircle = /* @__PURE__ */ createIcon('CheckCircle', CheckCirclePaths)
export const CheckCircle2 = /* @__PURE__ */ createIcon('CheckCircle2', CheckCirclePaths)
export const CheckSquare = /* @__PURE__ */ createIcon('CheckSquare', CheckSquarePaths)
export const ChevronDown = /* @__PURE__ */ createIcon('ChevronDown', CaretDownPaths)
export const ChevronLeft = /* @__PURE__ */ createIcon('ChevronLeft', CaretLeftPaths)
export const ChevronRight = /* @__PURE__ */ createIcon('ChevronRight', CaretRightPaths)
export const ChevronUp = /* @__PURE__ */ createIcon('ChevronUp', CaretUpPaths)
export const ChevronsUpDown = /* @__PURE__ */ createIcon('ChevronsUpDown', CaretUpDownPaths)
export const CircleCheck = /* @__PURE__ */ createIcon('CircleCheck', CheckCirclePaths)
export const CircleX = /* @__PURE__ */ createIcon('CircleX', XCirclePaths)
export const ClipboardCheck = /* @__PURE__ */ createIcon('ClipboardCheck', ListChecksPaths)
export const ClipboardList = /* @__PURE__ */ createIcon('ClipboardList', ClipboardTextPaths)
export const Clock = /* @__PURE__ */ createIcon('Clock', ClockPaths)
export const ContactRound = /* @__PURE__ */ createIcon('ContactRound', IdentificationCardPaths)
export const Copy = /* @__PURE__ */ createIcon('Copy', CopyPaths)
export const CopyPlus = /* @__PURE__ */ createIcon('CopyPlus', CopySimplePaths)
export const Cpu = /* @__PURE__ */ createIcon('Cpu', CpuPaths)
export const CreditCard = /* @__PURE__ */ createIcon('CreditCard', CreditCardPaths)
export const Crop = /* @__PURE__ */ createIcon('Crop', CropPaths)
export const DeviceMobile = /* @__PURE__ */ createIcon('DeviceMobile', DeviceMobilePaths)
export const DotsThreeVertical = /* @__PURE__ */ createIcon('DotsThreeVertical', DotsThreeVerticalPaths)
export const Download = /* @__PURE__ */ createIcon('Download', DownloadSimplePaths)
export const Droplets = /* @__PURE__ */ createIcon('Droplets', DropPaths)
export const Eraser = /* @__PURE__ */ createIcon('Eraser', EraserPaths)
export const ExternalLink = /* @__PURE__ */ createIcon('ExternalLink', ArrowSquareOutPaths)
export const Eye = /* @__PURE__ */ createIcon('Eye', EyePaths)
export const EyeOff = /* @__PURE__ */ createIcon('EyeOff', EyeSlashPaths)
export const FilePlus2 = /* @__PURE__ */ createIcon('FilePlus2', FilePlusPaths)
export const FileSignature = /* @__PURE__ */ createIcon('FileSignature', SignaturePaths)
export const FileText = /* @__PURE__ */ createIcon('FileText', FileTextPaths)
export const FileUp = /* @__PURE__ */ createIcon('FileUp', FileArrowUpPaths)
export const Flag = /* @__PURE__ */ createIcon('Flag', FlagPaths)
export const FlaskConical = /* @__PURE__ */ createIcon('FlaskConical', FlaskPaths)
export const Gavel = /* @__PURE__ */ createIcon('Gavel', GavelPaths)
export const Globe = /* @__PURE__ */ createIcon('Globe', GlobePaths)
export const Grid3x3 = /* @__PURE__ */ createIcon('Grid3x3', GridNinePaths)
export const HandCoins = /* @__PURE__ */ createIcon('HandCoins', HandCoinsPaths)
export const Handshake = /* @__PURE__ */ createIcon('Handshake', HandshakePaths)
export const HelpCircle = /* @__PURE__ */ createIcon('HelpCircle', QuestionPaths)
export const Home = /* @__PURE__ */ createIcon('Home', HousePaths)
export const Hourglass = /* @__PURE__ */ createIcon('Hourglass', HourglassMediumPaths)
export const Image = /* @__PURE__ */ createIcon('Image', ImagePaths)
export const ImageIcon = /* @__PURE__ */ createIcon('ImageIcon', ImagePaths)
export const ImageOff = /* @__PURE__ */ createIcon('ImageOff', ImageBrokenPaths)
export const Inbox = /* @__PURE__ */ createIcon('Inbox', TrayPaths)
export const Info = /* @__PURE__ */ createIcon('Info', InfoPaths)
export const KeyRound = /* @__PURE__ */ createIcon('KeyRound', KeyPaths)
export const Landmark = /* @__PURE__ */ createIcon('Landmark', BankPaths)
export const Layers = /* @__PURE__ */ createIcon('Layers', StackPaths)
export const LayoutGrid = /* @__PURE__ */ createIcon('LayoutGrid', SquaresFourPaths)
export const List = /* @__PURE__ */ createIcon('List', ListBulletsPaths)
export const LoaderCircle = /* @__PURE__ */ createIcon('LoaderCircle', CircleNotchPaths, 'bold')
export const LocateFixed = /* @__PURE__ */ createIcon('LocateFixed', CrosshairPaths)
export const Lock = /* @__PURE__ */ createIcon('Lock', LockPaths)
export const LockKeyhole = /* @__PURE__ */ createIcon('LockKeyhole', LockKeyPaths)
export const LockOpen = /* @__PURE__ */ createIcon('LockOpen', LockOpenPaths)
export const LogIn = /* @__PURE__ */ createIcon('LogIn', SignInPaths)
export const LogOut = /* @__PURE__ */ createIcon('LogOut', SignOutPaths)
export const MapPin = /* @__PURE__ */ createIcon('MapPin', MapPinPaths)
export const Maximize2 = /* @__PURE__ */ createIcon('Maximize2', CornersOutPaths)
export const Megaphone = /* @__PURE__ */ createIcon('Megaphone', MegaphonePaths)
export const Menu = /* @__PURE__ */ createIcon('Menu', ListPaths)
export const MessageCircleQuestion = /* @__PURE__ */ createIcon('MessageCircleQuestion', ChatCircleDotsPaths)
export const MessageSquarePlus = /* @__PURE__ */ createIcon('MessageSquarePlus', ChatCenteredTextPaths)
export const MessageSquareWarning = /* @__PURE__ */ createIcon('MessageSquareWarning', WarningDiamondPaths)
export const MessagesSquare = /* @__PURE__ */ createIcon('MessagesSquare', ChatsPaths)
export const Milestone = /* @__PURE__ */ createIcon('Milestone', FlagBannerPaths)
export const Minus = /* @__PURE__ */ createIcon('Minus', MinusPaths)
export const MoreVertical = /* @__PURE__ */ createIcon('MoreVertical', DotsThreeVerticalPaths)
export const MousePointerClick = /* @__PURE__ */ createIcon('MousePointerClick', CursorClickPaths)
export const NotebookPen = /* @__PURE__ */ createIcon('NotebookPen', NotePencilPaths)
export const Package = /* @__PURE__ */ createIcon('Package', PackagePaths)
export const PackageCheck = /* @__PURE__ */ createIcon('PackageCheck', CubeFocusPaths)
export const PackagePlus = /* @__PURE__ */ createIcon('PackagePlus', PlusSquarePaths)
export const Pause = /* @__PURE__ */ createIcon('Pause', PausePaths)
export const PauseCircle = /* @__PURE__ */ createIcon('PauseCircle', PauseCirclePaths)
export const Pencil = /* @__PURE__ */ createIcon('Pencil', PencilSimplePaths)
export const PencilLine = /* @__PURE__ */ createIcon('PencilLine', PencilSimpleLinePaths)
export const Play = /* @__PURE__ */ createIcon('Play', PlayPaths)
export const Plus = /* @__PURE__ */ createIcon('Plus', PlusPaths)
export const Printer = /* @__PURE__ */ createIcon('Printer', PrinterPaths)
export const QrCode = /* @__PURE__ */ createIcon('QrCode', QrCodePaths)
export const Question = /* @__PURE__ */ createIcon('Question', QuestionPaths)
export const Radio = /* @__PURE__ */ createIcon('Radio', BroadcastPaths)
export const Receipt = /* @__PURE__ */ createIcon('Receipt', ReceiptPaths)
export const ReceiptText = /* @__PURE__ */ createIcon('ReceiptText', ReceiptPaths)
export const Redo2 = /* @__PURE__ */ createIcon('Redo2', ArrowClockwisePaths)
export const RefreshCw = /* @__PURE__ */ createIcon('RefreshCw', ArrowsClockwisePaths)
export const Reply = /* @__PURE__ */ createIcon('Reply', ArrowBendUpLeftPaths)
export const RotateCcw = /* @__PURE__ */ createIcon('RotateCcw', ArrowCounterClockwisePaths)
export const Ruler = /* @__PURE__ */ createIcon('Ruler', RulerPaths)
export const Save = /* @__PURE__ */ createIcon('Save', FloppyDiskPaths)
export const Scale = /* @__PURE__ */ createIcon('Scale', ScalesPaths)
export const ScanEye = /* @__PURE__ */ createIcon('ScanEye', ScanPaths)
export const ScanLine = /* @__PURE__ */ createIcon('ScanLine', ScanPaths)
export const ScrollText = /* @__PURE__ */ createIcon('ScrollText', ScrollPaths)
export const Search = /* @__PURE__ */ createIcon('Search', MagnifyingGlassPaths)
export const Send = /* @__PURE__ */ createIcon('Send', PaperPlaneRightPaths)
export const Settings = /* @__PURE__ */ createIcon('Settings', GearPaths)
export const Shell = /* @__PURE__ */ createIcon('Shell', SpiralPaths)
export const Shield = /* @__PURE__ */ createIcon('Shield', ShieldPaths)
export const ShieldCheck = /* @__PURE__ */ createIcon('ShieldCheck', ShieldCheckPaths)
export const ShoppingBag = /* @__PURE__ */ createIcon('ShoppingBag', ShoppingBagPaths)
export const Shuffle = /* @__PURE__ */ createIcon('Shuffle', ShufflePaths)
export const SignIn = /* @__PURE__ */ createIcon('SignIn', SignInPaths)
export const Smartphone = /* @__PURE__ */ createIcon('Smartphone', DeviceMobilePaths)
export const Sparkles = /* @__PURE__ */ createIcon('Sparkles', SparklePaths)
export const Sprout = /* @__PURE__ */ createIcon('Sprout', PlantPaths)
export const Star = /* @__PURE__ */ createIcon('Star', StarPaths)
export const Store = /* @__PURE__ */ createIcon('Store', StorefrontPaths)
export const Sun = /* @__PURE__ */ createIcon('Sun', SunPaths)
export const ThumbsDown = /* @__PURE__ */ createIcon('ThumbsDown', ThumbsDownPaths)
export const ThumbsUp = /* @__PURE__ */ createIcon('ThumbsUp', ThumbsUpPaths)
export const TimerOff = /* @__PURE__ */ createIcon('TimerOff', TimerPaths)
export const Trash2 = /* @__PURE__ */ createIcon('Trash2', TrashPaths)
export const TriangleAlert = /* @__PURE__ */ createIcon('TriangleAlert', WarningPaths)
export const Truck = /* @__PURE__ */ createIcon('Truck', TruckPaths)
export const Undo2 = /* @__PURE__ */ createIcon('Undo2', ArrowCounterClockwisePaths)
export const Upload = /* @__PURE__ */ createIcon('Upload', UploadSimplePaths)
export const UserCheck = /* @__PURE__ */ createIcon('UserCheck', UserCheckPaths)
export const UserRound = /* @__PURE__ */ createIcon('UserRound', UserCirclePaths)
export const Users = /* @__PURE__ */ createIcon('Users', UsersPaths)
export const UserSwitch = /* @__PURE__ */ createIcon('UserSwitch', UserSwitchPaths)
export const Vote = /* @__PURE__ */ createIcon('Vote', CheckSquareOffsetPaths)
export const Wallet = /* @__PURE__ */ createIcon('Wallet', WalletPaths)
export const Warning = /* @__PURE__ */ createIcon('Warning', WarningPaths)
export const Wifi = /* @__PURE__ */ createIcon('Wifi', WifiHighPaths)
export const WifiOff = /* @__PURE__ */ createIcon('WifiOff', WifiSlashPaths)
export const Wrench = /* @__PURE__ */ createIcon('Wrench', WrenchPaths)
export const X = /* @__PURE__ */ createIcon('X', XPaths)
export const XCircle = /* @__PURE__ */ createIcon('XCircle', XCirclePaths)
export const Zap = /* @__PURE__ */ createIcon('Zap', LightningPaths)
export const ZoomIn = /* @__PURE__ */ createIcon('ZoomIn', MagnifyingGlassPlusPaths)
export const ZoomOut = /* @__PURE__ */ createIcon('ZoomOut', MagnifyingGlassMinusPaths)
