import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { ArrowRight, ArrowUpRight, BookOpen, ChevronDown, HandCoins, MapPin, ScanLine, Search, Sprout, Store } from '../../shared/ui/icons'
import PublicHeader from '../../shared/layout/PublicHeader'
import { LandingBatchSections, useLandingBatches } from './LandingBatches'
import { HeroSection, TechnologySection } from './LandingMedia'
import { TwinSection } from './LandingTwin'
import { LANDING_MEDIA, type LandingMediaContent } from './landingMediaContent'
import './landing.css'
import './landing-parts.css'
import '../../shared/layout/public-scroll.css'
import '../../shared/ui/responsive.css'

/** Mục Công nghệ có mô hình 3D (LandingTwin.tsx) đang tạm ẩn theo ý trưởng nhóm ngày 26/11; đổi thành true để bật lại. */
const SHOW_TWIN = false

type RoleKey = 'farmer' | 'investor' | 'buyer'
const roles: { key: RoleKey; icon: ReactNode; name: string; description: string; action: string; href: string }[] = [
  { key: 'farmer', icon: <Sprout weight="duotone" />, name: 'Người nuôi', description: 'Mở lô, gọi vốn và ghi nhật ký nuôi.', action: 'Đăng ký hộ nuôi', href: '/register-operator' },
  { key: 'investor', icon: <HandCoins weight="duotone" />, name: 'Nhà đầu tư', description: 'Góp vốn vào lô, bao tiêu cua của lô (tuỳ chọn), theo dõi quyết toán.', action: 'Tạo tài khoản', href: '/register' },
  { key: 'buyer', icon: <Store weight="duotone" />, name: 'Khách mua sỉ', description: 'Mua cua đã phân hạng, giao tận nơi.', action: 'Xem cua đang bán', href: '/customer/direct-sales' },
]

function Logo() {
  return <a className="pub-logo" href="#top" aria-label="CrabShare, về đầu trang">
    <img className="pub-logo__img" src="/crabshare-mark.png" width={36} height={30} alt="" />
    <span>CrabShare</span>
  </a>
}

function LandingShortcuts({ hasFarms }: { hasFarms: boolean }) {
  const links = [
    { href: '#gop-von', title: 'Theo dõi vốn góp', detail: 'Giải ngân và quyết toán theo lô', Icon: HandCoins },
    hasFarms
      ? { href: '#trai-nuoi', title: 'Tìm trại nuôi', detail: 'Vị trí và các lô tại từng trại', Icon: MapPin }
      : { href: '#bat-dau', title: 'Tham gia CrabShare', detail: 'Chọn vai trò phù hợp', Icon: Sprout },
    { href: '#truy-xuat', title: 'Truy xuất đơn hàng', detail: 'Tra nguồn gốc bằng mã trên đơn', Icon: ScanLine },
  ]
  return <nav className="ld-shortcuts" aria-label="Khám phá CrabShare"><div className="ld-wrap">
    {links.map(({ href, title, detail, Icon }) => <a key={href} href={href}>
      <Icon className="ld-shortcuts__icon" aria-hidden="true" />
      <span><strong>{title}</strong><small>{detail}</small></span>
      <ArrowUpRight className="ld-shortcuts__arrow" aria-hidden="true" />
    </a>)}
  </div></nav>
}

const howItWorksSteps = [
  'Nhà đầu tư chọn lô và góp vốn, có thể bao tiêu cua của lô đó.',
  'Người nuôi chăm cua, ghi nhật ký; vốn được giải ngân theo từng đợt.',
  'Sau thu hoạch, khách mua sỉ đặt cua, trại giao hàng và lô được quyết toán.',
] as const

/** Sơ đồ vòng tròn phẳng: vốn đi từ nhà đầu tư sang người nuôi, cua sang khách mua sỉ, tiền quay về nhà đầu tư; CrabShare ở giữa. */
function HowDiagram() {
  const cx = 230, cy = 215, ring = 140, nodeR = 56
  const point = (deg: number, r = ring) => [cx + r * Math.cos((deg * Math.PI) / 180), cy + r * Math.sin((deg * Math.PI) / 180)] as const
  const nodes = [
    { deg: -90, title: 'Nhà đầu tư', line: 'Góp vốn, bao tiêu' },
    { deg: 30, title: 'Người nuôi', line: 'Nuôi cua, ghi nhật ký' },
    { deg: 150, title: 'Khách mua sỉ', line: 'Mua cua phân hạng' },
  ]
  const arc = (from: number, to: number) => {
    const [x1, y1] = point(from + 29), [x2, y2] = point(to - 29)
    return `M${x1.toFixed(1)} ${y1.toFixed(1)} A${ring} ${ring} 0 0 1 ${x2.toFixed(1)} ${y2.toFixed(1)}`
  }
  return (
    <svg className="ld-how__svg" viewBox="-20 0 500 410" role="img" aria-label="Sơ đồ vòng tròn: nhà đầu tư góp vốn cho người nuôi, người nuôi giao cua đã phân hạng cho khách mua sỉ, tiền bán cua quay về nhà đầu tư qua quyết toán; CrabShare ở giữa">
      <defs>
        <marker id="ld-arrow" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0 0 10 5 0 10z" fill="#123a2d" /></marker>
      </defs>
      <g fill="none" stroke="#123a2d" strokeWidth="1.6" markerEnd="url(#ld-arrow)">
        <path d={arc(-90, 30)} />
        <path d={arc(30, 150)} />
        <path d={arc(150, 270)} />
      </g>
      <g fontSize="12.5" fill="#3d5a4d">
        <text x="372" y="140">Vốn góp</text>
        <text x="230" y="388" textAnchor="middle">Cua đã phân hạng</text>
        <text x="88" y="130" textAnchor="end">Tiền bán, chia</text>
        <text x="88" y="147" textAnchor="end">khi quyết toán</text>
      </g>
      {nodes.map(({ deg, title, line }) => {
        const [x, y] = point(deg)
        return (
          <g key={title}>
            <circle cx={x} cy={y} r={nodeR} fill="#fff" stroke="#123a2d" strokeWidth="1.5" />
            <text x={x} y={y - 3} textAnchor="middle" fontSize="14.5" fontWeight="700" fill="#123a2d">{title}</text>
            <text x={x} y={y + 15} textAnchor="middle" fontSize="10.5" fill="#3d5a4d">{line}</text>
          </g>
        )
      })}
      <circle cx={cx} cy={cy} r="50" fill="#123a2d" />
      <text x={cx} y={cy - 2} textAnchor="middle" fontSize="15" fontWeight="700" fill="#fff">CrabShare</text>
      <text x={cx} y={cy + 15} textAnchor="middle" fontSize="10" fill="#cfe0d4">quyết toán</text>
    </svg>
  )
}

function HowItWorksSection() {
  return (
    <section className="ld-sec ld-how" id="cach-hoat-dong" aria-labelledby="ld-how-title">
      <div className="ld-wrap ld-how__layout">
        <div className="ld-how__copy">
          <h2 id="ld-how-title">CrabShare hoạt động như thế nào?</h2>
          <p className="ld-how__lead">Nối trại nuôi cua hộp với nhà đầu tư và khách mua sỉ.</p>
          <ol className="ld-how__steps">
            {howItWorksSteps.map((step, index) => (
              <li key={step}>
                <span className="ld-how__num" aria-hidden="true">{index + 1}</span>
                <p>{step}</p>
              </li>
            ))}
          </ol>
          <div className="ld-how__actions">
            <a className="ld-btn ld-btn--lg ld-how__btn-primary" href="/batches?filter=funding">Góp vốn</a>
            <a className="ld-btn ld-btn--lg ld-how__btn-secondary" href="/customer/direct-sales">Mua cua</a>
          </div>
        </div>
        <figure className="ld-how__figure">
          <HowDiagram />
        </figure>
      </div>
    </section>
  )
}

/** Hai nút cẩm nang. Bấm mở vài câu hỏi; sau này trợ lý AI dạy nuôi cua và giải đáp góp vốn, hợp đồng sẽ gắn vào đây. */
function Handbooks({ minimum }: { minimum: string | null }) {
  const books = [
    { key: 'nuoi', title: 'Cẩm nang nuôi cua', faq: [
      ['Một hộp nuôi mấy con cua?', 'Mỗi hộp nuôi một con. Nước chảy qua từng hộp rồi về bể lọc, nên cua không cắn nhau và dễ theo dõi từng con.'],
      ['Cua chết thì sao?', 'Người nuôi ghi nhận vào nhật trình của lô. Cua chết được loại khỏi hàng bán.'],
    ] },
    { key: 'dau-tu', title: 'Cẩm nang đầu tư', faq: [
      ['Góp tối thiểu bao nhiêu?', minimum ?? 'Mỗi lô công bố mức góp tối thiểu trong điều khoản mở lô.'],
      ['Lô bị lỗ thì sao?', 'Lỗ chia theo tỷ lệ vốn góp. Mỗi người chịu lỗ tối đa bằng phần vốn đã góp.'],
    ] },
  ]
  // Liên kết "Cách chia tiền" (/#profit-sharing) ở các trang khác mở sẵn cẩm nang đầu tư.
  const [open, setOpen] = useState<string | null>('dau-tu')
  useEffect(() => {
    const onHash = () => { if (window.location.hash === '#profit-sharing' || window.location.hash === '#chia') setOpen('dau-tu') }
    window.addEventListener('hashchange', onHash)
    return () => window.removeEventListener('hashchange', onHash)
  }, [])
  return (
    <section className="ld-sec ld-books" id="faq" aria-label="Cẩm nang">
      <div className="ld-wrap ld-books__layout">
        <header className="ld-head">
          <h2>Hỏi đáp về nuôi cua và góp vốn</h2>
        </header>
        <div>
          <div className="ld-books__buttons">{books.map((book) => (
            <button key={book.key} type="button" className="ld-book-btn" aria-expanded={open === book.key} aria-controls={`ld-book-${book.key}`}
              onClick={() => setOpen(open === book.key ? null : book.key)}>
              <BookOpen aria-hidden="true" />{book.title}<ChevronDown className="ld-book-btn__chev" aria-hidden="true" />
            </button>
          ))}</div>
          {books.map((book) => (
            <div key={book.key} id={`ld-book-${book.key}`} className="ld-book-panel" role="region" aria-label={book.title} hidden={open !== book.key}>
              {book.faq.map(([question, answer]) => (
                <details key={question} id={question === 'Lô bị lỗ thì sao?' ? 'profit-sharing' : undefined} open={question === 'Lô bị lỗ thì sao?' && (window.location.hash === '#profit-sharing' || window.location.hash === '#chia') ? true : undefined}>
                  <summary>{question}<span aria-hidden="true" /></summary>
                  <p>{answer}</p>
                </details>
              ))}
            </div>
          ))}
        </div>
      </div>
    </section>
  )
}

function Join({ art }: { art: LandingMediaContent['roles'] }) {
  const [failed, setFailed] = useState<RoleKey[]>([])
  return (
    <section className="ld-sec ld-join" id="bat-dau" aria-labelledby="ld-join-title">
      <div className="ld-wrap">
        <div className="ld-head"><h2 id="ld-join-title">Bạn tham gia với vai nào?</h2></div>
        <div className="ld-join__grid">{roles.map((role) => {
          const src = art?.[role.key]
          const picture = src && /^\/(?!\/)[^?#]+$/.test(src) && !failed.includes(role.key) ? src : null
          return <a className={`ld-role ld-role--${role.key}`} key={role.href} href={role.href}>
            <span className={picture ? 'ld-role__stage has-art' : 'ld-role__stage'} aria-hidden="true">
              {picture
                ? <img src={picture} alt="" loading="lazy" decoding="async" onError={() => setFailed((list) => [...list, role.key])} />
                : <span className="ld-role__mascot">{role.icon}</span>}
            </span>
            <div className="ld-role__body">
              <h3>{role.name}</h3>
              <p>{role.description}</p>
              <span className="ld-role__go">{role.action}<ArrowRight aria-hidden="true" /></span>
            </div>
          </a>
        })}</div>
      </div>
    </section>
  )
}

/** Ô tra mã nhỏ ở chân trang. Mã in trên đơn hàng mở thẳng trang truy xuất; trang chủ không hiện QR mẫu. */
function TraceLookup() {
  const navigate = useNavigate()
  const [code, setCode] = useState('')
  const [error, setError] = useState('')
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const trimmed = code.trim()
    if (!trimmed) { setError('Nhập mã in trên đơn hàng để tra cứu.'); return }
    navigate(`/trace/${encodeURIComponent(trimmed)}`)
  }
  return (
    <form className="ld-trace" id="truy-xuat" onSubmit={submit} noValidate>
      <label htmlFor="ld-trace-code">Mã truy xuất</label>
      <div className="ld-trace__row">
        <input id="ld-trace-code" name="traceCode" value={code} onChange={(event) => { setCode(event.target.value); setError('') }}
          placeholder="Mã in trên đơn hàng" autoComplete="off" autoCapitalize="characters" spellCheck={false}
          aria-invalid={!!error} aria-describedby={error ? 'ld-trace-error' : undefined} />
        <button type="submit"><Search aria-hidden="true" />Tra cứu</button>
      </div>
      {error && <p id="ld-trace-error" className="ld-trace__error" role="alert">{error}</p>}
    </form>
  )
}

function Footer() {
  const address = import.meta.env.VITE_TEAM_CONTACT_EMAIL?.trim()
  const contact = address && /^[^\s@<>?&#]+@[^\s@<>?&#]+\.[^\s@<>?&#]+$/.test(address) ? address : null
  return (
    <footer className="ld-foot"><div className="ld-wrap">
      <div className="ld-foot__row">
        <div className="ld-foot__brand">
          <Logo />
          <nav aria-label="Liên kết cuối trang"><a href="/batches">Danh sách lô</a><a href="/grading-standards">Chuẩn phân hạng</a><a href="#faq">Cẩm nang</a><a href="/terms#photo-credits">Nguồn ảnh</a></nav>
        </div>
        <TraceLookup />
      </div>
      {/* Dòng tên đồ án và dòng ghi nguồn ảnh không còn ở cuối trang chủ; nguồn ảnh (bắt buộc theo giấy phép CC BY-SA) nằm ở /terms#photo-credits. */}
      {contact && <div className="ld-foot__bar"><a href={`mailto:${contact}`}>Liên hệ nhóm · {contact}</a></div>}
    </div></footer>
  )
}

export default function Landing() {
  const data = useLandingBatches()
  const initialAnchor = useRef(window.location.hash.slice(1))
  useEffect(() => {
    const previous = document.title
    document.title = 'CrabShare · Góp vốn nuôi cua hộp và đặt mua theo lô'
    return () => { document.title = previous }
  }, [])
  useEffect(() => {
    const id = initialAnchor.current
    if (!id || window.location.hash.slice(1) !== id) return
    const target = document.getElementById(id)
    if (target) {
      target.scrollIntoView({ behavior: 'instant' })
      initialAnchor.current = ''
    }
  }, [data.loading, data.farms.length, data.production.length, data.wholesale.length])

  return (
    <div className="ld public-masthead">
      <a className="ld-skip" href="#noi-dung">Đến nội dung chính</a>
      <PublicHeader />
      <main id="noi-dung">
        <HeroSection />
        <LandingShortcuts hasFarms={data.farms.length > 0} />
        <HowItWorksSection />
        <LandingBatchSections data={data} />
        {SHOW_TWIN && <TwinSection />}
        <TechnologySection />
        <Handbooks minimum={data.minimumContributionFaq} />
        <Join art={LANDING_MEDIA.roles} />
      </main>
      <Footer />
    </div>
  )
}
