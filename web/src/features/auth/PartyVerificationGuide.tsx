import { Building2, CheckCircle2, Crop, ScanLine, ShieldCheck, Store, Sun } from '../../shared/ui/icons'

export type OperatorGuideType = 'Household' | 'Company'

export const organizationGuides: Record<OperatorGuideType, {
  label: string
  icon: typeof Store
  sample: string
  document: string
  example: string
  checklist: string[]
}> = {
  Household: {
    label: 'Hộ kinh doanh',
    icon: Store,
    sample: 'household.jpg',
    document: 'Giấy chứng nhận đăng ký hộ kinh doanh',
    example: 'Hộ nuôi cua đứng tên hộ kinh doanh gia đình. Dùng số CCCD 12 chữ số của chủ hộ làm mã số thuế (Luật 108/2025/QH15 & Thông tư 90/2026/TT-BTC).',
    checklist: [
      'Điền đúng tên Hộ kinh doanh, số CCCD 12 chữ số của chủ hộ và số Giấy chứng nhận ĐKHKD.',
      'Tên chủ tài khoản ngân hàng nhận giải ngân phải khớp tên Hộ kinh doanh (Thông tư 25/2025/TT-NHNN).',
    ],
  },
  Company: {
    label: 'Doanh nghiệp',
    icon: Building2,
    sample: 'company.jpg',
    document: 'Giấy chứng nhận đăng ký doanh nghiệp',
    example: 'Công ty / doanh nghiệp thủy sản đăng ký kinh doanh hợp pháp. Dùng mã số thuế 10 chữ số (trùng với mã số doanh nghiệp).',
    checklist: [
      'Điền đúng tên Doanh nghiệp và mã số thuế 10 chữ số (trùng mã số doanh nghiệp — không cần nhập lặp lại).',
      'Tên chủ tài khoản ngân hàng nhận giải ngân phải khớp tên Doanh nghiệp (Thông tư 25/2025/TT-NHNN).',
    ],
  },
}

const GUIDE_ORDER: OperatorGuideType[] = ['Household', 'Company']

export interface PartyVerificationGuideProps {
  mode?: 'operator'
  activeType?: OperatorGuideType
  /** Giữ tương thích với các màn gọi cũ chỉ truyền `type` ('Household' | 'Company'). */
  type?: string
  investor?: boolean
}

export default function PartyVerificationGuide({
  mode = 'operator',
  activeType,
  type,
}: PartyVerificationGuideProps) {
  const selectedType: OperatorGuideType | undefined =
    activeType ?? (type === 'Company' ? 'Company' : type === 'Household' ? 'Household' : undefined)
  const activeGuide = selectedType ? organizationGuides[selectedType] : organizationGuides.Household

  return (
    <aside className="op-doc-guide" data-mode={mode} aria-label="Hướng dẫn giấy tờ pháp lý hộ nuôi">
      <div className="op-doc-guide__head">
        <ShieldCheck size={20} aria-hidden="true" />
        <div>
          <h3>Mẫu giấy chứng nhận đăng ký kinh doanh</h3>
          <p>
            Chỉ áp dụng cho 2 loại hình hộ nuôi trên CrabShare: <b>Hộ kinh doanh</b> và <b>Doanh nghiệp</b>.
          </p>
        </div>
      </div>

      <div className="op-doc-guide__grid">
        {GUIDE_ORDER.map((key) => {
          const item = organizationGuides[key]
          const Icon = item.icon
          const isSelected = selectedType === key
          return (
            <article
              key={key}
              className={`op-doc-guide__card ${isSelected ? 'is-active' : ''}`}
              aria-current={isSelected ? 'true' : undefined}
            >
              <div className="op-doc-guide__card-head">
                <span className="op-doc-guide__title">
                  <Icon size={17} aria-hidden="true" />
                  <span>{item.label}</span>
                </span>
                {isSelected && (
                  <span className="op-doc-guide__badge">
                    <CheckCircle2 size={13} aria-hidden="true" /> Đang chọn
                  </span>
                )}
              </div>

              <figure className="op-doc-guide__figure">
                <img
                  className="op-doc-guide__img setup-guide-certificate"
                  src={`/profile-samples/${item.sample}`}
                  alt={`${item.document}, ảnh mẫu`}
                />
                <figcaption>{item.document} (ảnh mẫu)</figcaption>
              </figure>

              <p className="op-doc-guide__desc">{item.example}</p>
            </article>
          )
        })}
      </div>

      <div className="setup-guide-photo-tips op-doc-guide__tips" aria-label="Lưu ý chất lượng ảnh chụp">
        <span><Crop size={16} aria-hidden="true" /> Đủ bốn góc</span>
        <span><ScanLine size={16} aria-hidden="true" /> Rõ chữ</span>
        <span><Sun size={16} aria-hidden="true" /> Tránh lóa</span>
      </div>

      <ul className="op-doc-guide__list">
        {activeGuide.checklist.map((line) => (
          <li key={line}>{line}</li>
        ))}
        <li>Chụp hoặc quét rõ đủ các trang. Hỗ trợ tệp JPG, PNG, WebP hoặc PDF, tối đa 5 MB mỗi tệp.</li>
        <li>Giấy tờ được lưu trữ bảo mật nội bộ, chỉ Quản trị viên xét duyệt được xem.</li>
      </ul>
    </aside>
  )
}
