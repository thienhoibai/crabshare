import { useEffect, useId, useRef, useState, type MouseEvent } from 'react'
import { OpBtn, OpLoading, Select, useBlobUrl } from '../../../shared/ui/console'
import { inspectionLightCycle, reviewRoeImage, type ImageRegion, type InspectionLight } from './roeImageReview'

type Point = { x: number; y: number }

export function StationRoeReview({ imagePath }: { imagePath?: string }) {
  const { url: stationUrl, loading, error } = useBlobUrl(imagePath)
  const [file, setFile] = useState<File | null>(null)
  const [localUrl, setLocalUrl] = useState<string | null>(null)
  useEffect(() => {
    if (!file) {
      setLocalUrl(null)
      return
    }
    const url = URL.createObjectURL(file)
    setLocalUrl(url)
    return () => URL.revokeObjectURL(url)
  }, [file])
  const url = imagePath ? stationUrl : localUrl

  return <div className="ga-roe-review">
    <p className="ga-roe-cycle">Vòng màu đèn soi · <strong>{inspectionLightCycle.map(light => light.label).join(' → ')}</strong></p>
    <p>Tắt hơn 7 giây rồi bật để về đỏ. Từ đỏ, tắt rồi bật lại trong vòng dưới 3 giây để soi vàng. Chọn màu bạn nhìn thấy khi chụp từng ảnh.</p>
    {!imagePath && <label className="ga-roe-upload">
      <span>Chọn ảnh soi gạch</span>
      <input type="file" accept="image/jpeg,image/png,image/webp" onChange={event => setFile(event.target.files?.[0] ?? null)} />
    </label>}
    {loading && <OpLoading label="Đang tải ảnh soi của lượt cân…" />}
    {error && <p role="alert">Không tải được ảnh soi của lượt cân.</p>}
    {url && <RoePhoto key={url} url={url} />}
  </div>
}

function RoePhoto({ url }: { url: string }) {
  const labelId = useId()
  const image = useRef<HTMLImageElement>(null)
  const [color, setColor] = useState<InspectionLight | ''>('')
  const [size, setSize] = useState<Point | null>(null)
  const [imageError, setImageError] = useState(false)
  const [anchor, setAnchor] = useState<Point | null>(null)
  const [region, setRegion] = useState<ImageRegion | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const [result, setResult] = useState<ReturnType<typeof reviewRoeImage> | null>(null)
  const [analysisError, setAnalysisError] = useState(false)

  const resetRegion = () => {
    setAnchor(null)
    setRegion(null)
    setConfirmed(false)
    setResult(null)
    setAnalysisError(false)
  }

  function selectCorner(event: MouseEvent<SVGSVGElement>) {
    if (!size) return
    const rect = event.currentTarget.getBoundingClientRect()
    const point = {
      x: Math.max(0, Math.min(size.x, Math.round((event.clientX - rect.left) * size.x / rect.width))),
      y: Math.max(0, Math.min(size.y, Math.round((event.clientY - rect.top) * size.y / rect.height))),
    }
    if (!anchor) {
      resetRegion()
      setAnchor(point)
      return
    }
    setRegion({
      x: Math.min(anchor.x, point.x), y: Math.min(anchor.y, point.y),
      width: Math.abs(anchor.x - point.x), height: Math.abs(anchor.y - point.y),
    })
    setAnchor(null)
  }

  const reviewLight = color === 'white' || color === 'yellow' ? color : null
  const activeRegion = confirmed && reviewLight ? region : null
  function analyze() {
    if (!reviewLight || !activeRegion || !size || !image.current || !activeRegion.width || !activeRegion.height) return
    const canvas = document.createElement('canvas')
    canvas.width = activeRegion.width
    canvas.height = activeRegion.height
    const context = canvas.getContext('2d')
    try {
      if (!context) throw new Error('Canvas unavailable')
      context.drawImage(image.current, -activeRegion.x, -activeRegion.y, size.x, size.y)
      setResult(reviewRoeImage(context.getImageData(0, 0, canvas.width, canvas.height), reviewLight))
      setAnalysisError(false)
    } catch {
      setResult(null)
      setAnalysisError(true)
    }
  }

  const patch = activeRegion && result?.kind === 'candidate' ? {
    ...result.region, x: activeRegion.x + result.region.x, y: activeRegion.y + result.region.y,
  } : null
  if (imageError) return <p role="alert">Trình duyệt không đọc được ảnh. Hãy thử ảnh JPG, PNG hoặc WebP.</p>
  return <div className="ga-roe-editor">
    <div className="ga-roe-photo">
      <img ref={image} src={url} alt="Ảnh soi để kiểm tra vùng trong mai"
        onError={() => setImageError(true)}
        onLoad={event => {
          const { naturalWidth, naturalHeight } = event.currentTarget
          const scale = Math.min(1, 640 / Math.max(naturalWidth, naturalHeight))
          setSize({ x: Math.max(1, Math.round(naturalWidth * scale)), y: Math.max(1, Math.round(naturalHeight * scale)) })
        }} />
      {size && reviewLight && <svg viewBox={`0 0 ${size.x} ${size.y}`} aria-hidden="true" onClick={selectCorner}>
        {anchor && <circle cx={anchor.x} cy={anchor.y} r="4" />}
        {region && <rect className="ga-roe-selection" {...region} />}
        {patch && <rect className="ga-roe-candidate" {...patch} />}
      </svg>}
    </div>
    <div className="ga-roe-controls">
      <label htmlFor={labelId}>Màu đèn khi chụp</label>
      <Select id={labelId} value={color} onChange={event => {
        setColor(event.target.value as InspectionLight | '')
        resetRegion()
      }}>
        <option value="">Chưa xác nhận màu</option>
        {inspectionLightCycle.map(light => <option key={light.value} value={light.value}>{light.label}</option>)}
      </Select>
      {reviewLight ? <>
        <p>Chọn hai góc đối diện của một vùng nằm trong mặt mai. Tránh dây buộc, gốc chân và vệt lóa.</p>
        <label className="ga-roe-confirm">
          <input type="checkbox" checked={confirmed} disabled={!region?.width || !region.height}
            onChange={event => {
              setConfirmed(event.target.checked)
              setResult(null)
              setAnalysisError(false)
            }} />
          <span>Ảnh thấy trọn mai và vùng chọn nằm trong mai.</span>
        </label>
        <div className="ga-roe-actions">
          <OpBtn type="button" sm disabled={!size || !activeRegion} onClick={analyze}>Phân tích vùng chọn</OpBtn>
          {(region || anchor) && <OpBtn type="button" sm variant="ghost" onClick={resetRegion}>Chọn lại vùng</OpBtn>}
        </div>
        {!confirmed && <div className="ga-roe-result" role="status">
          <strong>Chưa đủ ảnh để đánh giá</strong>
          <p>Nếu ảnh bị cắt mất viền mai, hãy chụp lại từ trên xuống để thấy trọn mai.</p>
        </div>}
        {analysisError && <p role="alert">Không đọc được dữ liệu ảnh. Hãy chọn lại ảnh.</p>}
        {result && <div className="ga-roe-result" role="status">
          <strong>{result.kind === 'candidate' ? 'Nghi có gạch · Cần QC đối chiếu' :
            result.kind === 'quality' ? 'Chưa đủ ảnh để đánh giá' : 'Chưa thấy dấu hiệu rõ'}</strong>
          <p>{result.kind === 'candidate' ? 'Khung cam đánh dấu vùng có màu cam nổi bật trong mai. Đây là dấu hiệu thị giác thử nghiệm.' :
            result.kind === 'quality' ? result.reason : 'Ảnh này chưa cho thấy vùng cam rõ trong phần đã chọn. Kết quả chưa đủ để loại trừ gạch.'}</p>
        </div>}
      </> : <div className="ga-roe-result" role="status">
        <strong>Chưa đủ ảnh để đánh giá</strong>
        <p>{color ? 'Ảnh này dùng để đối chiếu. Chọn ảnh soi đèn trắng hoặc đèn vàng để phân tích vùng trong mai.' :
          'Xác nhận màu đèn trước. Ảnh cần thấy trọn mặt mai và ít lóa.'}</p>
      </div>}
    </div>
  </div>
}
