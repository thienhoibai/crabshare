/* Giới thiệu hộ nuôi trên trang chủ: bản đồ vệ tinh có ghim từng trại (rê chuột hoặc chạm vào ghim để xem thông tin)
   và mục thành tích của từng trại. Chỉ dùng hồ sơ trại mà backend công bố (publicFarm, trại đã đồng ý công khai);
   tên pháp nhân không bao giờ bị biến thành tên hay vị trí trại. Thiếu số nào thì ẩn số đó.
   Bản đồ tự dựng từ ô ảnh vệ tinh (không thêm thư viện, không iframe); ô ảnh là ảnh nền nên lỗi mạng chỉ làm mất nền,
   ghim và thông tin vẫn dùng được. Người xem kéo để di chuyển bản đồ, bấm nút hoặc bấm đúp để phóng to, thu nhỏ;
   lăn chuột vẫn cuộn trang như thường. */
import { useEffect, useMemo, useRef, useState, type CSSProperties, type MouseEvent as ReactMouseEvent, type PointerEvent as ReactPointerEvent } from 'react'
import { ArrowRight, LocateFixed, MapPin, Minus, Plus, Sprout, Star } from '../../shared/ui/icons'
import type { LandingBatch, LandingBatchesData, LandingProductionGroup, LandingPublicFarm } from './LandingBatches'
import './farm-profiles.css'

/* ---------- hình đại diện chủ trại ---------- */
/** Chữ cái đầu của hai chữ cuối trong tên, như hình đại diện người dùng trong web (ConsoleLayout). */
const initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(-2).map((w) => w[0]).join('').toUpperCase()
const TONES = ['#4a6440', '#a43514', '#2f6f7a', '#8a5a1f', '#5b4a8a', '#3d7a52']
const toneOf = (seed: string) => TONES[[...seed].reduce((h, c) => (h * 31 + c.charCodeAt(0)) >>> 0, 7) % TONES.length]

/**
 * Ảnh đại diện của chủ trại nếu trại đã công bố; nếu không thì vòng tròn chữ cái đầu của họ tên.
 * Trại chưa công bố chủ trại thì hiện biểu tượng trại, không dựng mặt người.
 */
export function Avatar({ name, photo, size = 'md' }: { name?: string; photo?: string; size?: 'sm' | 'md' | 'lg' }) {
  const [failed, setFailed] = useState(false)
  const cls = `lfp-avatar lfp-avatar--${size}`
  if (photo && !failed) return <img className={cls} src={photo} alt="" loading="lazy" decoding="async" onError={() => setFailed(true)} />
  if (!name) return <span className={`${cls} is-farm`} aria-hidden="true"><Sprout /></span>
  return <span className={cls} style={{ '--tone': toneOf(name) } as CSSProperties} aria-hidden="true">{initials(name)}</span>
}

const fmt = (value: number, digits = 1) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: digits }).format(value)
const href = (code: string) => `/lo/${encodeURIComponent(code)}`
const place = (f: LandingPublicFarm) => [f.commune, f.district, f.province].filter(Boolean).join(', ')
/** Thư mục ảnh minh hoạ của chủ trại mẫu (web/public/landing/chu-trai): không phải ảnh thật của chủ trại, nên trang ghi rõ là ảnh minh hoạ. */
const ILLUSTRATIVE_PHOTOS = '/landing/chu-trai/'
const isIllustrative = (f?: LandingPublicFarm | null) => !!f?.ownerPhotoUrl?.startsWith(ILLUSTRATIVE_PHOTOS)
const ILLUSTRATIVE_NOTE = 'Ảnh chủ trại là ảnh minh hoạ.'
/** Danh sách trại cạnh bản đồ chỉ hiện sẵn chừng này trại; phần còn lại mở bằng nút "Xem thêm". */
const HOME_FARMS = 3
/** Mục thành tích chỉ để chừng này hộ có thành tích, sản lượng cao nhất. */
const TOP_FARMS = 6
/** Khối lượng: từ 1.000 kg trở lên ghi theo tấn. */
const weight = (kg: number) => (kg >= 1000 ? `${fmt(kg / 1000)} tấn` : `${fmt(kg)} kg`)

/** Năm ngôi sao tô theo điểm, cùng điểm số và số lượt. Không ghi dạng "x / 5". */
function Stars({ average, count }: { average: number; count: number }) {
  return (
    <span className="lfp-stars">
      <span className="lfp-stars__icons" aria-hidden="true">
        <span className="lfp-stars__base">{[0, 1, 2, 3, 4].map((i) => <Star key={i} weight="fill" />)}</span>
        <span className="lfp-stars__fill" style={{ width: `${(average / 5) * 100}%` }}>{[0, 1, 2, 3, 4].map((i) => <Star key={i} weight="fill" />)}</span>
      </span>
      <b>{fmt(average)}</b>
      <small>{fmt(count, 0)} lượt đánh giá</small>
    </span>
  )
}

/* ---------- bản đồ ---------- */
const TILE = 256
const MIN_ZOOM = 5
const MAX_ZOOM = 16
const TILE_URL = (z: number, x: number, y: number) =>
  `https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/${z}/${y}/${x}`
/** Toạ độ Mercator chuẩn hoá: mỗi chiều chạy từ 0 đến 1, không phụ thuộc mức phóng. */
function mercator(lat: number, lng: number) {
  const rad = (lat * Math.PI) / 180
  return { x: (lng + 180) / 360, y: (1 - Math.log(Math.tan(rad) + 1 / Math.cos(rad)) / Math.PI) / 2 }
}
const clamp = (value: number, low: number, high: number) => Math.min(high, Math.max(low, value))
/** Khung nhìn của bản đồ: mức phóng và tâm (toạ độ chuẩn hoá). */
type MapView = { z: number; x: number; y: number }
type Located = { farm: LandingPublicFarm & { latitude: number; longitude: number }; batches: LandingBatch[] }
type Region = { key: string; label: string; farms: Located[] }
const pointOf = (f: Located) => mercator(f.farm.latitude, f.farm.longitude)

/** Các trại cách nhau quá xa (hơn 3 độ vĩ) thì tách thành vùng, để mỗi vùng có bản đồ đủ gần mà nhìn rõ từng ghim. */
function regionsOf(farms: Located[]): Region[] {
  const groups: Located[][] = []
  for (const f of [...farms].sort((a, b) => b.farm.latitude - a.farm.latitude)) {
    const last = groups[groups.length - 1]
    if (last && last[last.length - 1].farm.latitude - f.farm.latitude <= 3) last.push(f)
    else groups.push([f])
  }
  return groups.map((group, i) => {
    const mean = group.reduce((sum, f) => sum + f.farm.latitude, 0) / group.length
    const label = mean >= 17 ? 'Miền Bắc' : mean <= 12.5 ? 'Miền Nam' : 'Miền Trung'
    return { key: `${label}-${i}`, label, farms: group }
  })
}

/** Vùng có tâm gần tâm khung nhìn nhất: người xem kéo bản đồ sang miền khác thì nút vùng và danh sách trại đổi theo. */
function nearestRegion(regions: Region[], view: MapView) {
  let best: Region | undefined
  let bestDistance = Infinity
  for (const region of regions) {
    const ps = region.farms.map(pointOf)
    const distance = Math.hypot(ps.reduce((s, p) => s + p.x, 0) / ps.length - view.x, ps.reduce((s, p) => s + p.y, 0) / ps.length - view.y)
    if (distance < bestDistance) { best = region; bestDistance = distance }
  }
  return best
}

/** Khung nhìn mặc định: mức phóng to lớn nhất mà mọi ghim vẫn nằm gọn trong khung. */
function fitView(farms: Located[], width: number, height: number): MapView | null {
  if (!width || !height || !farms.length) return null
  const pad = 70
  // Màn hình hẹp: lề ngang nhỏ hơn để phóng to thêm được một mức, các ghim gần nhau không chồng lên nhau.
  const padX = width < 480 ? 40 : pad
  const ps = farms.map(pointOf)
  const xs = ps.map((p) => p.x)
  const ys = ps.map((p) => p.y)
  const spanX = Math.max(...xs) - Math.min(...xs)
  const spanY = Math.max(...ys) - Math.min(...ys)
  let z = 6
  for (let level = farms.length === 1 ? 11 : 13; level >= 6; level--) {
    const world = TILE * 2 ** level
    if (spanX * world <= width - padX * 2 && spanY * world <= height - pad * 2) { z = level; break }
  }
  return { z, x: (Math.max(...xs) + Math.min(...xs)) / 2, y: (Math.max(...ys) + Math.min(...ys)) / 2 }
}

/** Người xem chỉ kéo được trong vùng quanh Việt Nam (nới ra nếu có trại nằm ngoài), để không lạc khỏi các trại. */
function boundsOf(farms: Located[]) {
  const ps = [mercator(24.5, 100), mercator(6, 112), ...farms.map(pointOf)]
  const xs = ps.map((p) => p.x)
  const ys = ps.map((p) => p.y)
  return { minX: Math.min(...xs), maxX: Math.max(...xs), minY: Math.min(...ys), maxY: Math.max(...ys) }
}
const keepInside = (v: MapView, b: ReturnType<typeof boundsOf>): MapView =>
  ({ z: clamp(v.z, MIN_ZOOM, MAX_ZOOM), x: clamp(v.x, b.minX, b.maxX), y: clamp(v.y, b.minY, b.maxY) })

/** Đổi mức phóng mà giữ nguyên điểm đang nằm cách tâm khung (ax, ay) pixel. */
function zoomAt(v: MapView, delta: number, ax = 0, ay = 0): MapView {
  const z = clamp(v.z + delta, MIN_ZOOM, MAX_ZOOM)
  const before = TILE * 2 ** v.z
  const after = TILE * 2 ** z
  return { z, x: v.x + ax / before - ax / after, y: v.y + ay / before - ay / after }
}

/** Ô ảnh phủ kín khung và vị trí các ghim đang nằm trong khung (ghim ngoài khung không vẽ). */
function layoutOf(view: MapView, farms: Located[], width: number, height: number) {
  const world = TILE * 2 ** view.z
  const left = Math.round(view.x * world - width / 2)
  const top = Math.round(view.y * world - height / 2)
  const tiles: { key: string; url: string; x: number; y: number }[] = []
  const max = 2 ** view.z
  for (let tx = Math.floor(left / TILE); tx <= Math.floor((left + width) / TILE); tx++)
    for (let ty = Math.floor(top / TILE); ty <= Math.floor((top + height) / TILE); ty++)
      if (ty >= 0 && ty < max) tiles.push({ key: `${view.z}/${tx}/${ty}`, url: TILE_URL(view.z, ((tx % max) + max) % max, ty), x: tx * TILE - left, y: ty * TILE - top })
  // Hình ghim nhô lên trên và sang hai bên điểm neo, nên giữ cả ghim vừa ra khỏi mép; lớp ghim tự cắt phần thừa.
  const pins = farms
    .map((f) => { const p = pointOf(f); return { id: f.farm.id, x: p.x * world - left, y: p.y * world - top } })
    .filter((p) => p.x > -36 && p.x < width + 36 && p.y > -18 && p.y < height + 54)
  return { tiles, pins }
}

function FarmPopover({ item, x, y, width, height }: { item: Located; x: number; y: number; width: number; height: number }) {
  const { farm, batches } = item
  // Thẻ mở về phía còn nhiều chỗ; lớp ghim không cắt mép nên thẻ có thể tràn ra ngoài khung bản đồ.
  const below = y < height / 2
  const side = x < 160 ? 'is-left' : x > width - 160 ? 'is-right' : ''
  return (
    <div className={`lfp-pop ${below ? 'is-below' : ''} ${side}`} style={{ left: x, top: y } as CSSProperties} role="group" aria-label={`Thông tin ${farm.name}`}>
      <div className="lfp-pop__head">
        <Avatar name={farm.ownerName} photo={farm.ownerPhotoUrl} />
        <div>
          <b>{farm.name}</b>
          {farm.ownerName && <small>Chủ trại {farm.ownerName}</small>}
        </div>
      </div>
      <div className="lfp-pop__body">
        {place(farm) && <small className="lfp-pop__place"><MapPin aria-hidden="true" />{place(farm)}</small>}
        {farm.ratingAverage !== undefined && farm.ratingCount !== undefined && <Stars average={farm.ratingAverage} count={farm.ratingCount} />}
        <ul>
          {farm.deliveredKg !== undefined && farm.deliveredKg > 0 && <li>Đã giao <b>{weight(farm.deliveredKg)}</b></li>}
          <li>Đang chạy <b>{fmt(batches.length, 0)} lô</b></li>
        </ul>
        {batches[0] && <a href={href(batches[0].batchCode)}>Xem lô của trại <ArrowRight aria-hidden="true" /></a>}
      </div>
    </div>
  )
}

function FarmMap({ farms, fitFarms, view, onView, active, setActive, regions, region, onRegion }: {
  /** Mọi trại có toạ độ; ghim của trại nào đang nằm trong khung thì hiện. */
  farms: Located[]
  /** Các trại mà khung nhìn mặc định phải ôm trọn (trại của vùng đang chọn). */
  fitFarms: Located[]
  /** Khung nhìn sau khi người xem kéo hoặc phóng; null là khung mặc định. */
  view: MapView | null; onView: (view: MapView | null) => void
  active: string | null; setActive: (id: string | null) => void
  regions: Region[]; region: Region | undefined; onRegion: (key: string) => void
}) {
  const box = useRef<HTMLDivElement>(null)
  const [size, setSize] = useState({ w: 0, h: 0 })
  useEffect(() => {
    const el = box.current
    if (!el) return
    const update = () => setSize({ w: el.clientWidth, h: el.clientHeight })
    update()
    const observer = new ResizeObserver(update)
    observer.observe(el)
    return () => observer.disconnect()
  }, [])
  const fit = useMemo(() => fitView(fitFarms, size.w, size.h), [fitFarms, size.w, size.h])
  const bounds = useMemo(() => boundsOf(farms), [farms])
  const current = view ?? fit
  const layout = useMemo(() => (current ? layoutOf(current, farms, size.w, size.h) : null), [current, farms, size.w, size.h])
  const activePin = layout?.pins.find((p) => p.id === active && p.x >= 0 && p.x <= size.w && p.y >= 0 && p.y <= size.h)
  const activeFarm = farms.find((f) => f.farm.id === active)

  // Kéo để di chuyển (chuột hoặc một ngón tay), chụm hay xoè hai ngón để đổi mức phóng.
  // `live` giữ khung nhìn mới nhất trong lúc kéo, vì nhiều lần di chuyển có thể tới trước một lần vẽ lại.
  const live = useRef<MapView | null>(null)
  const pointers = useRef(new Map<number, { x: number; y: number }>())
  const grip = useRef({ x: 0, y: 0, spread: 0, moved: false })
  const [dragging, setDragging] = useState(false)
  const centre = () => {
    const ps = [...pointers.current.values()]
    return {
      x: ps.reduce((s, p) => s + p.x, 0) / ps.length,
      y: ps.reduce((s, p) => s + p.y, 0) / ps.length,
      spread: ps.length > 1 ? Math.hypot(ps[0].x - ps[1].x, ps[0].y - ps[1].y) : 0,
    }
  }
  const onPointerDown = (e: ReactPointerEvent<HTMLElement>) => {
    if (!current || (e.pointerType === 'mouse' && e.button !== 0)) return
    const first = pointers.current.size === 0
    if (first) live.current = current
    pointers.current.set(e.pointerId, { x: e.clientX, y: e.clientY })
    // Giữ con trỏ để kéo ra ngoài khung vẫn nhận được; con trỏ đã nhả trước khi kịp giữ thì bỏ qua.
    try { e.currentTarget.setPointerCapture(e.pointerId) } catch { /* không giữ được cũng không sao */ }
    grip.current = { ...centre(), moved: first ? false : grip.current.moved }
  }
  const onPointerMove = (e: ReactPointerEvent<HTMLElement>) => {
    const from = live.current
    if (!from || !pointers.current.has(e.pointerId)) return
    pointers.current.set(e.pointerId, { x: e.clientX, y: e.clientY })
    const now = centre()
    const dx = now.x - grip.current.x
    const dy = now.y - grip.current.y
    // Nhích dưới 4 px vẫn coi là một lần chạm, không phải kéo.
    if (!grip.current.moved && pointers.current.size === 1 && Math.hypot(dx, dy) < 4) return
    const world = TILE * 2 ** from.z
    let next: MapView = { z: from.z, x: from.x - dx / world, y: from.y - dy / world }
    let spread = grip.current.spread
    if (spread > 0 && now.spread > 0 && (now.spread / spread >= 1.5 || now.spread / spread <= 1 / 1.5)) {
      const rect = e.currentTarget.getBoundingClientRect()
      next = zoomAt(next, now.spread > spread ? 1 : -1, now.x - rect.left - rect.width / 2, now.y - rect.top - rect.height / 2)
      spread = now.spread
    }
    grip.current = { x: now.x, y: now.y, spread, moved: true }
    live.current = keepInside(next, bounds)
    setDragging(true)
    onView(live.current)
  }
  const onPointerUp = (e: ReactPointerEvent<HTMLElement>) => {
    if (!pointers.current.delete(e.pointerId)) return
    if (pointers.current.size) { grip.current = { ...centre(), moved: true }; return }
    setDragging(false)
    // Chạm vào nền bản đồ mà không kéo: đóng thẻ thông tin đang mở.
    if (!grip.current.moved) setActive(null)
  }
  const zoom = (delta: number, ax = 0, ay = 0) => { if (current) onView(keepInside(zoomAt(current, delta, ax, ay), bounds)) }
  const onDoubleClick = (e: ReactMouseEvent<HTMLElement>) => {
    const rect = e.currentTarget.getBoundingClientRect()
    zoom(1, e.clientX - rect.left - rect.width / 2, e.clientY - rect.top - rect.height / 2)
  }

  return (
    <div className={`lfp-map${regions.length > 1 ? ' has-regions' : ''}${dragging ? ' is-dragging' : ''}`} ref={box} onMouseLeave={() => setActive(null)}>
      <span className="lfp-map__tiles" aria-hidden="true"
        onPointerDown={onPointerDown} onPointerMove={onPointerMove} onPointerUp={onPointerUp} onPointerCancel={onPointerUp} onDoubleClick={onDoubleClick}>
        {layout?.tiles.map((t) => (
          <span key={t.key} className="lfp-map__tile" style={{ left: t.x, top: t.y, backgroundImage: `url("${t.url}")` }} />
        ))}
      </span>
      <div className="lfp-map__pins">
        {layout?.pins.map((p) => {
          const item = farms.find((f) => f.farm.id === p.id)!
          return (
            <button
              key={p.id}
              type="button"
              className={`lfp-pin${active === p.id ? ' is-active' : ''}`}
              style={{ left: p.x, top: p.y }}
              aria-label={`${item.farm.name}${place(item.farm) ? `, ${place(item.farm)}` : ''}`}
              aria-expanded={active === p.id}
              onMouseEnter={() => setActive(p.id)}
              onFocus={() => setActive(p.id)}
              // Bấm hay chạm vào ghim luôn mở thẻ (trên điện thoại một lần chạm sinh cả rê chuột lẫn bấm); chạm vào nền bản đồ để đóng.
              onClick={() => setActive(p.id)}
            >
              <MapPin aria-hidden="true" />
            </button>
          )
        })}
      </div>
      {activePin && activeFarm && <FarmPopover item={activeFarm} x={activePin.x} y={activePin.y} width={size.w} height={size.h} />}
      {current && (
        <div className="lfp-map__zoom" role="group" aria-label="Phóng to, thu nhỏ bản đồ">
          <button type="button" aria-label="Phóng to" disabled={current.z >= MAX_ZOOM} onClick={() => zoom(1)}><Plus aria-hidden="true" /></button>
          <button type="button" aria-label="Thu nhỏ" disabled={current.z <= MIN_ZOOM} onClick={() => zoom(-1)}><Minus aria-hidden="true" /></button>
          {view && <button type="button" aria-label="Về vị trí các trại" onClick={() => onView(null)}><LocateFixed aria-hidden="true" /></button>}
        </div>
      )}
      {regions.length > 1 && (
        <div className="lfp-map__regions" role="group" aria-label="Chọn vùng nuôi">
          {regions.map((r) => (
            <button key={r.key} type="button" className={r.key === region?.key ? 'is-on' : ''} aria-pressed={r.key === region?.key} onClick={() => onRegion(r.key)}>
              {r.label} <small>{fmt(r.farms.length, 0)}</small>
            </button>
          ))}
        </div>
      )}
      <span className="lfp-map__hint" aria-hidden="true">Kéo để di chuyển, chạm vào ghim để xem trại</span>
      <span className="lfp-map__credit">Ảnh vệ tinh: Esri, Maxar, Earthstar Geographics</span>
    </div>
  )
}

/** Mục "Hộ nuôi": bản đồ và danh sách trại đã công bố. */
function FarmsSection({ data }: { data: LandingBatchesData }) {
  const [active, setActive] = useState<string | null>(null)
  const located = useMemo(
    () => data.farms.filter((f): f is Located => f.farm.latitude !== undefined && f.farm.longitude !== undefined),
    [data.farms],
  )
  const regions = useMemo(() => regionsOf(located), [located])
  const [regionKey, setRegionKey] = useState<string | null>(null)
  const [view, setView] = useState<MapView | null>(null)
  const [showAll, setShowAll] = useState(false)
  if (!data.farms.length) return null
  // Chưa chọn vùng thì mở vùng có nhiều trại nhất. Chỉ có một vùng thì bản đồ và danh sách hiện mọi trại như trước.
  const region = regions.find((r) => r.key === regionKey) ?? [...regions].sort((a, b) => b.farms.length - a.farms.length)[0]
  const inRegion = regions.length > 1 && region ? new Set(region.farms.map((f) => f.farm.id)) : null
  const mapFarms = inRegion && region ? region.farms : located
  const listed = inRegion ? data.farms.filter(({ farm }) => inRegion.has(farm.id) || farm.latitude === undefined || farm.longitude === undefined) : data.farms
  // Danh sách chỉ hiện sẵn vài trại cho gọn; bản đồ vẫn có ghim của mọi trại.
  const shown = showAll ? listed : listed.slice(0, HOME_FARMS)
  // Người xem kéo bản đồ sang miền khác thì nút vùng và danh sách trại đổi theo miền đang xem.
  const moveView = (next: MapView | null) => {
    setView(next)
    const near = next && regions.length > 1 ? nearestRegion(regions, next) : undefined
    if (near && near.key !== region?.key) setRegionKey(near.key)
  }
  return (
    <section className="lfp-farms" id="trai-nuoi" aria-labelledby="lfp-farms-title">
      <div className="ld-wrap">
        <header className="lfp-head">
          <p className="lfp-kicker">Hộ nuôi</p>
          <h2 id="lfp-farms-title">Những trại nuôi <em>đứng sau mỗi lô.</em></h2>
        </header>
        <div className={`lfp-farms__grid${located.length ? '' : ' is-list-only'}`}>
          {located.length > 0 && (
            <FarmMap farms={located} fitFarms={mapFarms} view={view} onView={moveView} active={active} setActive={setActive} regions={regions} region={region}
              onRegion={(key) => { setActive(null); setView(null); setRegionKey(key) }} />
          )}
          <div className="lfp-side">
            <ul className="lfp-list">
              {shown.map(({ farm }) => (
                <li
                  key={farm.id}
                  className={active === farm.id ? 'is-active' : ''}
                  onMouseEnter={() => setActive(farm.id)}
                  onMouseLeave={() => setActive(null)}
                >
                  <Avatar name={farm.ownerName} photo={farm.ownerPhotoUrl} />
                  <div>
                    <b>{farm.name}</b>
                    {farm.ownerName && <small>Chủ trại {farm.ownerName}</small>}
                    {place(farm) && <small>{place(farm)}</small>}
                    {farm.ratingAverage !== undefined && farm.ratingCount !== undefined && <Stars average={farm.ratingAverage} count={farm.ratingCount} />}
                  </div>
                  {farm.deliveredKg !== undefined && farm.deliveredKg > 0 && (
                    <span className="lfp-list__kg"><b>{weight(farm.deliveredKg)}</b><small>đã giao</small></span>
                  )}
                </li>
              ))}
            </ul>
            {listed.length > HOME_FARMS && (
              <button type="button" className="lfp-more" aria-expanded={showAll} onClick={() => setShowAll((v) => !v)}>
                {showAll ? 'Thu gọn' : `Xem thêm ${fmt(listed.length - HOME_FARMS, 0)} trại`}
              </button>
            )}
          </div>
        </div>
        {shown.some(({ farm }) => isIllustrative(farm)) && <p className="lfp-note">{ILLUSTRATIVE_NOTE}</p>}
      </div>
    </section>
  )
}

/* ---------- thành tích ---------- */
function groupTitle(group: LandingProductionGroup) {
  return group.farm?.name ?? group.operatorName ?? group.batches[0]?.title ?? ''
}

function AchievementCard({ group }: { group: LandingProductionGroup }) {
  const { farm, batches, plannedQuantity, projectedKg, liveCrabCount } = group
  const title = groupTitle(group)
  const named = !!(farm || group.operatorName)
  const live = liveCrabCount ?? farm?.liveCrabCount
  return (
    <article className="lfp-card" aria-label={title}>
      {farm?.photoUrl && <div className="lfp-card__photo"><img src={farm.photoUrl} alt={`Trại ${farm.name}`} loading="lazy" decoding="async" /></div>}
      <div className="lfp-card__body">
        <div className="lfp-card__who">
          <Avatar name={farm?.ownerName} photo={farm?.ownerPhotoUrl} size="lg" />
          <div>
            <h3>{title}</h3>
            {farm?.ownerName && <p className="lfp-card__owner">Chủ trại {farm.ownerName}</p>}
            {farm && place(farm) && <p className="lfp-card__place"><MapPin aria-hidden="true" />{place(farm)}</p>}
          </div>
        </div>
        {farm && farm.deliveredKg !== undefined && farm.deliveredKg > 0 && (
          <p className="lfp-card__delivered"><small>Đã giao cho khách</small><b>{weight(farm.deliveredKg)}</b></p>
        )}
        {farm?.ratingAverage !== undefined && farm.ratingCount !== undefined && (
          <div className="lfp-card__rating"><small>Khách mua đánh giá</small><Stars average={farm.ratingAverage} count={farm.ratingCount} /></div>
        )}
        <dl className="lfp-card__facts">
          {projectedKg !== null && projectedKg > 0 && <div><dt>Sản lượng dự kiến</dt><dd>{weight(projectedKg)}</dd></div>}
          {live !== undefined && live !== null && live > 0 && <div><dt>Cua đang nuôi</dt><dd>{fmt(live, 0)} con</dd></div>}
          {plannedQuantity !== null && plannedQuantity > 0 && <div><dt>Cua theo kế hoạch</dt><dd>{fmt(plannedQuantity, 0)} con</dd></div>}
          {farm?.boxCount !== undefined && farm.boxCount > 0 && <div><dt>Hộp nuôi</dt><dd>{fmt(farm.boxCount, 0)}{farm.rackCount ? ` · ${fmt(farm.rackCount, 0)} dàn` : ''}</dd></div>}
          {farm?.completedBatchCount !== undefined && farm.completedBatchCount > 0 && <div><dt>Lô đã hoàn thành</dt><dd>{fmt(farm.completedBatchCount, 0)}</dd></div>}
        </dl>
        {named ? (
          <details className="lfp-card__lots">
            <summary>{fmt(batches.length, 0)} lô đang nuôi và thu hoạch</summary>
            <ul>{batches.map((b) => <li key={b.batchCode}><a href={href(b.batchCode)}>{b.title} <ArrowRight aria-hidden="true" /></a></li>)}</ul>
          </details>
        ) : (
          <a className="lfp-card__go" href={href(batches[0].batchCode)}>Xem tiến độ lô <ArrowRight aria-hidden="true" /></a>
        )}
      </div>
    </article>
  )
}

/**
 * Thứ hạng của một hộ ở mục thành tích, so lần lượt: kg đã giao cho khách, số cua theo kế hoạch,
 * sản lượng dự kiến (kg), số cua đang nuôi. Số nào chưa công bố thì tính là 0; bằng nhau hết thì giữ thứ tự cũ.
 */
function rankOf(g: LandingProductionGroup) {
  return [g.farm?.deliveredKg ?? 0, g.plannedQuantity ?? 0, g.projectedKg ?? 0, g.liveCrabCount ?? g.farm?.liveCrabCount ?? 0]
}
function byRank(a: LandingProductionGroup, b: LandingProductionGroup) {
  const x = rankOf(a), y = rankOf(b)
  for (let i = 0; i < x.length; i++) if (x[i] !== y[i]) return y[i] - x[i]
  return 0
}

function AchievementsSection({ data }: { data: LandingBatchesData }) {
  const groups = data.productionGroups
  // Mục này chỉ để những hộ cao nhất; các ô số tổng phía trên vẫn tính trên mọi trại.
  const cards = useMemo(() => [...groups].sort(byRank).slice(0, TOP_FARMS), [groups])
  if (!groups.length) return null
  // Số tổng chỉ tính khi đủ dữ liệu: trại nào chưa công bố số kg đã giao hay điểm thì không cộng.
  const farms = data.farms.map((f) => f.farm)
  const delivered = farms.length && farms.every((f) => f.deliveredKg !== undefined) ? farms.reduce((s, f) => s + f.deliveredKg!, 0) : null
  const rated = farms.filter((f) => f.ratingAverage !== undefined && f.ratingCount)
  const ratingCount = rated.reduce((s, f) => s + f.ratingCount!, 0)
  const ratingAverage = ratingCount ? rated.reduce((s, f) => s + f.ratingAverage! * f.ratingCount!, 0) / ratingCount : null
  return (
    <section className="lfp-achieve" id="san-luong" aria-labelledby="lfp-achieve-title">
      <div className="ld-wrap">
        <header className="lfp-head">
          <p className="lfp-kicker">Thành tích</p>
          <h2 id="lfp-achieve-title">Trại nuôi <em>và sản lượng.</em></h2>
        </header>
        <dl className="lfp-tiles">
          {delivered !== null && delivered > 0 && <div className="is-main"><dt>Khách đã nhận</dt><dd>{weight(delivered)}</dd></div>}
          {data.productionProjectionKg !== null && data.productionProjectionKg > 0 && <div><dt>Đang nuôi theo kế hoạch</dt><dd>{weight(data.productionProjectionKg)}</dd></div>}
          {data.productionLiveCount !== null && data.productionLiveCount > 0 && <div><dt>Cua đang nuôi</dt><dd>{fmt(data.productionLiveCount, 0)}<small> con</small></dd></div>}
          {ratingAverage !== null && <div><dt>Khách mua đánh giá</dt><dd>{fmt(ratingAverage)}<small> sao · {fmt(ratingCount, 0)} lượt</small></dd></div>}
        </dl>
        <div className="lfp-cards">{cards.map((g) => <AchievementCard key={g.key} group={g} />)}</div>
        <p className="lfp-note">{groups.length > TOP_FARMS && `Hiện ${TOP_FARMS} hộ cao nhất. `}Sản lượng dự kiến tính từ số con trong kế hoạch nhân khối lượng bình quân mỗi con. Điểm đánh giá lấy từ khách đã nhận hàng.{cards.some((g) => isIllustrative(g.farm)) && ` ${ILLUSTRATIVE_NOTE}`}</p>
      </div>
    </section>
  )
}

export function LandingFarmProfiles({ data }: { data: LandingBatchesData }) {
  return (
    <>
      <FarmsSection data={data} />
      <AchievementsSection data={data} />
    </>
  )
}
