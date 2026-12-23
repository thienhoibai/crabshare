import { Crop, ScanLine, ShieldCheck, Sun } from '../../shared/ui/icons'
import { OpMore, ZoomImage } from '../../shared/ui/console'

export type OperatorGuideType = 'Household' | 'Company'

const GUIDES: Record<OperatorGuideType, { sample: string; document: string; checklist: string[] }> = {
  Household: {
    sample: 'household.jpg',
    document: 'Giấy chứng nhận đăng ký hộ kinh doanh',
    checklist: [
      'Tên và số giấy chứng nhận điền ở trên phải khớp với giấy.',
      'Hộ kinh doanh dùng 12 số CCCD của chủ hộ làm mã số thuế (Luật 108/2025/QH15, Thông tư 90/2026/TT-BTC).',
    ],
  },
  Company: {
    sample: 'company.jpg',
    document: 'Giấy chứng nhận đăng ký doanh nghiệp',
    checklist: [
      'Tên và mã số doanh nghiệp điền ở trên phải khớp với giấy.',
      'Mã số doanh nghiệp trùng với mã số thuế 10 số nên không cần nhập lại.',
    ],
  },
}

/** Mẫu giấy chứng nhận và cách chụp, hiện một mẫu theo loại hình đã nhận từ mã số thuế. */
export default function PartyVerificationGuide({ type }: { type: OperatorGuideType }) {
  const guide = GUIDES[type]
  return (
    <aside className="op-doc-guide" aria-label="Hướng dẫn giấy tờ pháp lý hộ nuôi">
      <figure className="op-doc-guide__figure">
        <ZoomImage className="op-doc-guide__img" src={`/profile-samples/${guide.sample}`} alt={`${guide.document}, ảnh mẫu`} />
        <figcaption>Ảnh mẫu</figcaption>
      </figure>
      <div className="op-doc-guide__body">
        <h3><ShieldCheck size={20} aria-hidden="true" /> Cách chụp giấy chứng nhận</h3>
        <div className="op-doc-guide__tips" aria-label="Lưu ý chất lượng ảnh chụp">
          <span><Crop size={16} aria-hidden="true" /> Đủ bốn góc</span>
          <span><ScanLine size={16} aria-hidden="true" /> Rõ chữ</span>
          <span><Sun size={16} aria-hidden="true" /> Tránh lóa</span>
        </div>
        <OpMore label="Xem thêm lưu ý">
          <ul className="op-doc-guide__list">
            {guide.checklist.map((line) => <li key={line}>{line}</li>)}
            <li>Giấy có nhiều trang thì quét thành một tệp PDF.</li>
            <li>Giấy tờ được lưu bảo mật, chỉ Quản trị viên xét duyệt được xem.</li>
          </ul>
        </OpMore>
      </div>
    </aside>
  )
}
