import { useId, type CSSProperties } from 'react'

export const CRAB_IMAGE = '/auth/crab-mascot.png'
const WIDTH = 640
const HEIGHT = 498

// Các vùng ảnh và điểm xoay tính theo tọa độ của hình cua gốc.
const LEGS = [
  {
    knee: '138px 348px', ankle: '107px 405px', phase: 1,
    outline: 'M82 333 H126 Q139 336 146 356 L145 367 L132 398 L126 424 V470 H82 Z',
    foot: 'M83 392 Q103 395 125 409 L128 469 H83 Z',
  },
  {
    knee: '179px 366px', ankle: '150px 423px', phase: -1,
    outline: 'M158 352 Q177 351 196 374 L199 396 L177 488 H128 V415 L137 385 Z',
    foot: 'M128 413 Q150 414 176 427 L174 489 H128 Z',
  },
  {
    knee: '250px 376px', ankle: '246px 398px', phase: 1,
    outline: 'M222 371 Q246 379 268 368 L274 446 H221 Z',
    foot: 'M223 392 Q246 400 269 391 L274 447 H222 Z',
  },
  {
    knee: '606px 360px', ankle: '616px 415px', phase: -1,
    outline: 'M605 343 H640 V472 H598 L593 418 L594 397 Z',
    foot: 'M595 413 Q614 414 638 404 V473 H596 Z',
  },
] as const

const EYES = [
  { cx: 277, cy: 82, rx: 42, ry: 37 },
  { cx: 405, cy: 73, rx: 43, ry: 36 },
] as const

export default function AuthCrabArt() {
  const id = useId()
  const sprite = `#${id}-sprite`
  const url = (part: string) => `url(#${id}-${part})`

  return (
    <svg className="auth-mascot__art auth-crab" width={WIDTH} height={HEIGHT} viewBox={`0 0 ${WIDTH} ${HEIGHT}`} focusable="false">
      <defs>
        <image id={`${id}-sprite`} href={CRAB_IMAGE} width={WIDTH} height={HEIGHT} />
        <mask id={`${id}-body`} maskUnits="userSpaceOnUse" x="0" y="0" width={WIDTH} height={HEIGHT}>
          <rect width={WIDTH} height={HEIGHT} fill="white" />
          {LEGS.map(leg => <path key={leg.knee} d={leg.outline} fill="black" />)}
        </mask>
        {LEGS.map((leg, index) => (
          <g key={leg.knee}>
            <clipPath id={`${id}-leg-${index}`}><path d={leg.outline} /></clipPath>
            <clipPath id={`${id}-foot-${index}`}><path d={leg.foot} /></clipPath>
            <mask id={`${id}-shin-${index}`} maskUnits="userSpaceOnUse" x="0" y="0" width={WIDTH} height={HEIGHT}>
              <rect width={WIDTH} height={HEIGHT} fill="white" />
              <path d={leg.foot} transform="translate(0 5)" fill="black" />
            </mask>
          </g>
        ))}
        <radialGradient id={`${id}-lens`}>
          <stop offset="64%" stopColor="white" />
          <stop offset="100%" stopColor="white" stopOpacity="0" />
        </radialGradient>
        {EYES.map(eye => (
          <mask key={eye.cx} id={`${id}-eye-${eye.cx}`} maskUnits="userSpaceOnUse" x="0" y="0" width={WIDTH} height={HEIGHT}>
            <ellipse {...eye} fill={url('lens')} />
          </mask>
        ))}
      </defs>

      {LEGS.map((leg, index) => (
        <g key={leg.knee} className="auth-crab__joint auth-crab__knee" style={{ transformOrigin: leg.knee, '--auth-leg-phase': leg.phase } as CSSProperties}>
          <g className="auth-crab__joint auth-crab__ankle" style={{ transformOrigin: leg.ankle }}>
            <use href={sprite} clipPath={url(`foot-${index}`)} />
          </g>
          <use href={sprite} clipPath={url(`leg-${index}`)} mask={url(`shin-${index}`)} />
        </g>
      ))}
      <use href={sprite} mask={url('body')} />
      {EYES.map(eye => (
        <g key={eye.cx} mask={url(`eye-${eye.cx}`)}>
          <use className="auth-crab__gaze" href={sprite} />
        </g>
      ))}
    </svg>
  )
}
