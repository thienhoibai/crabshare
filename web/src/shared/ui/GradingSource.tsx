import { useRef, useState } from 'react'
import * as Popover from '@radix-ui/react-popover'
import { Question } from './icons'
import './grading-source.css'

const standard = 'https://file2.foodmate.net/wenku2024/TSCFA0014-2024.pdf'
const code = 'https://github.com/thienhoibai/crabshare/blob/5e97bbc48c069a96caf591ef8d1e9d3d819ccd1a'
const rules = code + '/database/migrations/V023__grading_standard_decisions.sql'
const grading = code + '/backend/src/CrabShare.Api/Features/Grading/GradeEngine.cs'
const conditionStandard = standard + '#page=6'
const conditionFormula = 'C = khối lượng (g) / chiều dài mai (cm)³'

const topics = {
  size: {
    name: 'Phân cỡ',
    description: 'Khoảng cân (ví dụ 200–<300 g) chỉ dựa vào khối lượng và loại cua, dùng để chọn nhóm giá. Khoảng cân không quyết định Đạt hay Chưa đạt.',
    links: [
      ['T/SCFA 0014-2024 · Bảng 1', standard + '#page=4'],
      ['Ngưỡng cỡ trong CrabShare', rules + '#L241-L253'],
    ],
  },
  condition: {
    name: 'Chỉ số C',
    description: conditionFormula + '. Đây là chỉ số độ đầy theo hình thái dùng để đề xuất hạng.',
    links: [
      ['T/SCFA 0014-2024 · Mục 7.5.3, công thức (3)', conditionStandard],
      ['Foods 2025 · Nghiên cứu tham khảo về đo hình thái cua', 'https://www.mdpi.com/2304-8158/14/11/1989'],
      ['Ngưỡng C trong CrabShare', rules + '#L254-L260'],
    ],
  },
  grade: {
    name: 'Hạng cua',
    description: 'Hệ thống đề xuất Đạt hoặc Chưa đạt theo số đo và bộ quy tắc của lô, không theo khoảng cân. QC kiểm cảm quan và duyệt hạng cuối.',
    criteria: true,
    links: [
      ['T/SCFA 0014-2024 · Yêu cầu phân hạng', standard + '#page=4'],
      ['Quy trình phân hạng CrabShare', code + '/backend/src/CrabShare.Api/Features/Grading/README.md'],
    ],
  },
  roe: {
    name: 'Đánh giá gạch',
    description: 'GradeAI tìm tín hiệu màu trong vùng mai được soi. QC đối chiếu ảnh và cảm quan để chọn mức gạch. Các nghiên cứu về độ thành thục buồng trứng áp dụng cho cua cái.',
    links: [
      ['Huang và cộng sự · Fishes 2026', 'https://www.mdpi.com/2410-3888/11/7/388'],
      ['MRI · Hình 4, vị trí buồng trứng qua các giai đoạn', 'https://doi.org/10.1186/s40850-026-00274-2'],
      ['Frontiers · Sự phát triển buồng trứng và tinh hoàn', 'https://doi.org/10.3389/fmars.2021.658091'],
      ['Huang và cộng sự · Animals 2026', 'https://www.mdpi.com/2076-2615/16/22/3674'],
      ['T/SCFA 0014-2024 · Bảng 3 về soi gạch', standard + '#page=4'],
      ['Quy tắc đánh giá gạch trong CrabShare', grading + '#L32-L62'],
    ],
  },
}

export function ConditionFormulaLink() {
  return (
    <a
      className="grading-formula-link"
      href={conditionStandard}
      target="_blank"
      rel="noopener noreferrer"
      title="Mở công thức (3) trong T/SCFA 0014-2024, mục 7.5.3"
    >
      {conditionFormula}
    </a>
  )
}

type Topic = { name: string; description: string; links: string[][]; criteria?: boolean }

/** Bảng tiêu chuẩn Đạt / Chưa đạt. Mốc C lấy theo bộ quy tắc của lô khi có, mặc định 0,62 (T/SCFA 0014-2024, Bảng 3.3). */
function Criteria({ passMark }: { passMark: number }) {
  const c = passMark.toLocaleString('vi-VN', { minimumFractionDigits: 2 })
  return (
    <table className="grading-source__criteria">
      <thead><tr><th>Tiêu chí</th><th>Đạt</th><th>Chưa đạt</th></tr></thead>
      <tbody>
        <tr><th>Chắc thịt: chỉ số C = g ÷ mai (cm)³</th><td>C ≥ {c}</td><td>C &lt; {c}</td></tr>
        <tr><th>Cua gạch: soi đỏ</th><td>Gạch nhiều, đầy gạch (Gđ V)</td><td>Gạch ít hoặc không có gạch (Gđ I–IV)</td></tr>
      </tbody>
    </table>
  )
}

export function GradingSource({ topic, alignEnd = false, passMark }: { topic: keyof typeof topics; alignEnd?: boolean; /** Mốc C để Đạt của lô. */ passMark?: number | null }) {
  const { name, description, links, criteria } = topics[topic] as Topic
  const hostRef = useRef<HTMLSpanElement>(null)
  const closedByEscapeRef = useRef(false)
  const suppressFocusOpenRef = useRef(false)
  const [hostEl, setHostEl] = useState<HTMLSpanElement | null>(null)
  const [open, setOpen] = useState(false)
  const [pinned, setPinned] = useState(false)
  const close = () => {
    setPinned(false)
    setOpen(false)
  }

  const portalContainer = (hostEl?.closest('[role="dialog"]') as HTMLElement | null) ?? hostEl ?? undefined

  return (
    <span
      ref={(el) => {
        hostRef.current = el
        setHostEl(el)
      }}
      className={`grading-source${alignEnd ? ' grading-source--end' : ''}`}
      onPointerEnter={(event) => {
        if (event.pointerType === 'mouse') setOpen(true)
      }}
      onPointerLeave={(event) => {
        const next = event.relatedTarget instanceof Element ? event.relatedTarget : null
        if (next?.closest('.grading-source__panel')) return
        if (event.pointerType === 'mouse' && !pinned && !event.currentTarget.contains(document.activeElement)) {
          setOpen(false)
        }
      }}
      onBlur={(event) => {
        const next = event.relatedTarget as Node | null
        if (next instanceof Element && next.closest('.grading-source__panel')) return
        if (!event.currentTarget.contains(next)) close()
      }}
    >
      <Popover.Root
        open={open}
        onOpenChange={(next) => {
          if (!next) close()
        }}
      >
        <Popover.Trigger asChild>
          <button
            type="button"
            className="grading-source__trigger"
            aria-label={`Nguồn · ${name}`}
            aria-expanded={open}
            onFocus={() => {
              if (suppressFocusOpenRef.current) {
                suppressFocusOpenRef.current = false
                return
              }
              setOpen(true)
            }}
            onClick={(event) => {
              event.preventDefault()
              if (pinned) close()
              else {
                setPinned(true)
                setOpen(true)
              }
            }}
          >
            <Question size={13} weight="bold" aria-hidden="true" />
          </button>
        </Popover.Trigger>
        <Popover.Portal container={portalContainer}>
          <Popover.Content
            className="grading-source__panel"
            align={alignEnd ? 'end' : 'start'}
            sideOffset={5}
            collisionPadding={12}
            onPointerLeave={(event) => {
              const next = event.relatedTarget instanceof Element ? event.relatedTarget : null
              if (next && hostRef.current?.contains(next)) return
              if (event.pointerType === 'mouse' && !pinned && !hostRef.current?.contains(document.activeElement)) {
                setOpen(false)
              }
            }}
            onOpenAutoFocus={(event) => event.preventDefault()}
            onEscapeKeyDown={() => {
              closedByEscapeRef.current = true
            }}
            onCloseAutoFocus={(event) => {
              event.preventDefault()
              if (closedByEscapeRef.current) {
                closedByEscapeRef.current = false
                suppressFocusOpenRef.current = true
                hostRef.current?.querySelector('button')?.focus()
                queueMicrotask(() => { suppressFocusOpenRef.current = false })
              }
            }}
          >
            <span className="grading-source__body">
              <span>{description}</span>
              {criteria && <Criteria passMark={passMark ?? 0.62} />}
              {links.map(([label, href]) => (
                <a key={href} href={href} target="_blank" rel="noopener noreferrer">
                  {label}
                </a>
              ))}
            </span>
          </Popover.Content>
        </Popover.Portal>
      </Popover.Root>
    </span>
  )
}
