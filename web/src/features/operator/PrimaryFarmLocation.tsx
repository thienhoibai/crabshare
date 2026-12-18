import { useState } from 'react'
import type { OperatorResponse, PartySiteResponse, SiteRequest } from '../../shared/api/api.gen'
import { OpBtn, OpConfirm, OpLoading, OpPanel, QueryView, useGet, useSend } from '../../shared/ui/console'
import { findVnProvince, parseVnAddress, useVnProvinceDirectory } from '../../shared/party/VnAddressPicker'
import { AddressPinPicker } from '../../shared/party/AddressPinPicker'
import type { MapPosition } from '../../shared/party/LocationMap'

function ConfirmLocation({ application, site, onClose }: {
  application: OperatorResponse
  site?: PartySiteResponse
  onClose: () => void
}) {
  const { provinces, isPending: provincesPending } = useVnProvinceDirectory()
  const address = parseVnAddress(provinces, application.farmAddress)
  const province = findVnProvince(provinces, address.provinceName)
  const center = province ? { latitude: province.lat, longitude: province.lng } : { latitude: 16.05, longitude: 108.2 }
  const [position, setPosition] = useState<MapPosition | null>(null)
  const save = useSend<PartySiteResponse, SiteRequest>(
    site ? 'put' : 'post', site ? `/api/me/sites/${site.siteId}` : '/api/me/sites',
    { success: 'Đã lưu vị trí trại chính.', onSuccess: onClose, quietError: true },
  )

  return (
    <OpConfirm title="Xác nhận vị trí trại chính" confirmLabel="Lưu vị trí" cancelLabel="Để sau" disabled={!position}
      pending={save.isPending} error={save.error} onClose={onClose}
      onConfirm={() => {
        if (!position) return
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
      {provincesPending ? (
        <OpLoading label="Đang tải danh mục địa chỉ…" />
      ) : (
        <AddressPinPicker kind="farm" streetLine={address.streetLine}
          locality={[address.wardName, address.provinceName].filter(Boolean).join(', ')}
          center={center} initialZoom={province ? 10 : 6} position={position} onSelect={setPosition} disabled={save.isPending} />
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
          <section id="primary-farm-location">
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
