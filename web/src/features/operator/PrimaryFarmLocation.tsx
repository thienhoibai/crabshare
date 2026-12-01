import { useState } from 'react'
import type { OperatorResponse, PartySiteResponse, SiteRequest } from '../../shared/api/api.gen'
import { OpBtn, OpConfirm, OpPanel, QueryView, useGet, useSend } from '../../shared/ui/console'
import { geocodeNominatim } from '../../shared/party/VnAddressPicker'
import { getBrowserPosition } from './opA'

function ConfirmLocation({ application, site, onClose }: {
  application: OperatorResponse
  site?: PartySiteResponse
  onClose: () => void
}) {
  const [position, setPosition] = useState<{ latitude: number; longitude: number } | null>(null)
  const [locating, setLocating] = useState(false)
  const [message, setMessage] = useState('')
  const save = useSend<PartySiteResponse, SiteRequest>(
    site ? 'put' : 'post', site ? `/api/me/sites/${site.siteId}` : '/api/me/sites',
    { success: 'Đã lưu vị trí trại chính.', onSuccess: onClose, quietError: true },
  )

  const locate = async (source: 'device' | 'address') => {
    setLocating(true)
    setPosition(null)
    setMessage('')
    try {
      const result = source === 'device'
        ? await getBrowserPosition({ enableHighAccuracy: true, timeout: 8_000, maximumAge: 0 })
        : await geocodeNominatim(application.farmAddress)
      if (result) setPosition(result)
      else setMessage('Chưa tìm được địa chỉ trên bản đồ. Bạn có thể dùng vị trí hiện tại khi đang ở trại.')
    } catch {
      setMessage('Thiết bị chưa chia sẻ được vị trí. Bạn có thể tìm theo địa chỉ hoặc thử lại khi đang ở trại.')
    } finally {
      setLocating(false)
    }
  }

  return (
    <OpConfirm title="Xác nhận vị trí trại chính" confirmLabel="Lưu vị trí" cancelLabel="Để sau" disabled={!position || locating}
      pending={save.isPending} error={save.error} onClose={onClose}
      onConfirm={() => {
        if (!position || locating) return
        save.mutate({
          siteCode: site?.siteCode ?? 'TRAI-CHINH',
          siteType: 'Farm',
          name: site?.name ?? 'Trại chính (Trại 1)',
          addressLine: site?.addressLine ?? application.farmAddress,
          province: site?.province ?? null,
          latitude: position.latitude,
          longitude: position.longitude,
          contactName: site?.contactName ?? null,
          contactPhone: site?.contactPhone ?? null,
          isDefault: site?.isDefault ?? true,
        })
      }}
    >
      <p>{application.farmAddress}</p>
      <p className="rd-muted">Nếu đang ở trại, dùng vị trí hiện tại. Bạn cũng có thể tìm trên bản đồ bằng địa chỉ đã khai.</p>
      <div className="op-inline">
        {'geolocation' in navigator && (
          <OpBtn type="button" variant="ghost" disabled={locating || save.isPending} onClick={() => void locate('device')}>
            Dùng vị trí hiện tại
          </OpBtn>
        )}
        <OpBtn type="button" variant="ghost" disabled={locating || save.isPending} onClick={() => void locate('address')}>
          Tìm theo địa chỉ
        </OpBtn>
      </div>
      {locating && <p role="status">Đang tìm vị trí…</p>}
      {message && <p role="status">{message}</p>}
      {position && (
        <p role="status">
          <a className="op-link" href={`https://www.google.com/maps/search/?api=1&query=${encodeURIComponent([position.latitude, position.longitude].join(','))}`} target="_blank" rel="noreferrer">Kiểm tra trên bản đồ</a>
          {' '}và chỉ lưu nếu điểm đánh dấu đúng vị trí trại.
        </p>
      )}
    </OpConfirm>
  )
}

export default function PrimaryFarmLocation({ application }: { application: OperatorResponse }) {
  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const [confirming, setConfirming] = useState(false)

  return (
    <QueryView query={sites}>
      {(rows) => {
        const address = application.farmAddress.trim().toLocaleLowerCase('vi')
        const matches = rows.filter((site) => site.siteType === 'Farm' && site.status === 'Active' && (
          site.addressLine.trim().toLocaleLowerCase('vi') === address ||
          [site.addressLine.trim(), site.province?.trim()].filter(Boolean).join(', ').toLocaleLowerCase('vi') === address
        ))
        const site = matches.find((farm) => farm.siteCode === 'TRAI-01') ?? matches.find((farm) => farm.isDefault) ?? matches[0]
        if (site?.latitude != null && site.longitude != null) return null

        return (
          <section id="vi-tri-trai-chinh">
            <OpPanel title="Vị trí trại chính">
              <p className="rd-muted">Bạn có thể bổ sung vị trí trại sau khi đăng ký. Hệ thống dùng vị trí này để tính khoảng cách giao hàng.</p>
              <OpBtn onClick={() => setConfirming(true)}>Xác nhận vị trí trại chính</OpBtn>
              {confirming && <ConfirmLocation application={application} site={site} onClose={() => setConfirming(false)} />}
            </OpPanel>
          </section>
        )
      }}
    </QueryView>
  )
}
