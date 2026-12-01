import { lazy, Suspense, useState } from 'react'
import type { OperatorResponse, PartySiteResponse, SiteRequest } from '../../shared/api/api.gen'
import { OpBtn, OpConfirm, OpPanel, QueryView, useGet, useSend } from '../../shared/ui/console'
import { findVnProvince, parseVnAddress, useVnProvinces } from '../../shared/party/VnAddressPicker'
import { getBrowserPosition } from './opA'
import type { FarmPosition } from './FarmLocationMap'

const FarmLocationMap = lazy(() => import('./FarmLocationMap'))

function ConfirmLocation({ application, site, onClose }: {
  application: OperatorResponse
  site?: PartySiteResponse
  onClose: () => void
}) {
  const provinces = useVnProvinces()
  const address = parseVnAddress(provinces, application.farmAddress)
  const province = findVnProvince(provinces, address.provinceName)
  const center = province ? { latitude: province.lat, longitude: province.lng } : { latitude: 16.05, longitude: 108.2 }
  const [position, setPosition] = useState<FarmPosition | null>(null)
  const [devicePosition, setDevicePosition] = useState<FarmPosition | null>(null)
  const [locating, setLocating] = useState(false)
  const [message, setMessage] = useState('')
  const locationStatus = locating
    ? 'Đang lấy vị trí thiết bị…'
    : message || (position ? 'Kiểm tra ghim nằm đúng chỗ trước khi lưu.' : '')
  const save = useSend<PartySiteResponse, SiteRequest>(
    site ? 'put' : 'post', site ? `/api/me/sites/${site.siteId}` : '/api/me/sites',
    { success: 'Đã lưu vị trí trại chính.', onSuccess: onClose, quietError: true },
  )

  const locate = async () => {
    setLocating(true)
    setMessage('')
    try {
      const result = await getBrowserPosition({ enableHighAccuracy: true, timeout: 8_000, maximumAge: 0 })
      setDevicePosition(result)
      setPosition(result)
    } catch {
      setMessage('Thiết bị chưa chia sẻ được vị trí. Bạn vẫn có thể đặt ghim trên bản đồ.')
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
      <p className="rd-muted">Chạm bản đồ để đặt hoặc chỉnh ghim. Nếu đang ở trại, bạn có thể dùng vị trí hiện tại.</p>
      {'geolocation' in navigator && (
        <OpBtn type="button" variant="ghost" disabled={locating || save.isPending} onClick={() => void locate()}>
          Dùng vị trí hiện tại
        </OpBtn>
      )}
      <Suspense fallback={<p role="status">Đang tải bản đồ…</p>}>
        <FarmLocationMap center={center} initialZoom={province ? 10 : 6} devicePosition={devicePosition} position={position} onSelect={setPosition} />
      </Suspense>
      {locationStatus && <p role="status">{locationStatus}</p>}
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
