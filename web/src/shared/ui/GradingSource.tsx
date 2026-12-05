import { useId, useState } from 'react'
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
    description: 'Cỡ M, L hoặc XL dựa vào khối lượng và loại cua. Mỗi loại có ngưỡng riêng theo bộ quy tắc của lô.',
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
    description: 'Hệ thống đề xuất hạng theo số đo và bộ quy tắc của lô. QC kiểm cảm quan và duyệt hạng cuối.',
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
  return <a className="grading-formula-link" href={conditionStandard} target="_blank" rel="noopener noreferrer"
    title="Mở công thức (3) trong T/SCFA 0014-2024, mục 7.5.3">{conditionFormula}</a>
}

export function GradingSource({ topic, alignEnd = false }: { topic: keyof typeof topics; alignEnd?: boolean }) {
  const { name, description, links } = topics[topic]
  const id = useId()
  const [open, setOpen] = useState(false)
  const [pinned, setPinned] = useState(false)
  const close = () => { setPinned(false); setOpen(false) }

  return <span className={`grading-source${alignEnd ? ' grading-source--end' : ''}`}
    onPointerEnter={event => { if (event.pointerType === 'mouse') setOpen(true) }}
    onPointerLeave={event => {
      if (!pinned && !event.currentTarget.contains(document.activeElement)) setOpen(false)
    }}
    onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget)) close() }}
    onKeyDown={event => {
      if (event.key === 'Escape' && open) {
        event.stopPropagation()
        event.currentTarget.querySelector('button')?.focus()
        close()
      }
    }}>
    <button type="button" aria-label={`Nguồn · ${name}`} aria-expanded={open} aria-controls={id}
      onFocus={() => setOpen(true)}
      onClick={() => { if (pinned) close(); else { setOpen(true); setPinned(true) } }}>?</button>
    <span id={id} className="grading-source__panel" hidden={!open}>
      <span className="grading-source__body">
        <span>{description}</span>
        {links.map(([label, href]) => <a key={href} href={href} target="_blank" rel="noopener noreferrer">{label}</a>)}
      </span>
    </span>
  </span>
}
