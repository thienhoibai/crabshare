import { useState } from 'react'
import type { OperatorResponse, PartySiteResponse, SiteRequest } from '../../shared/api/api.gen'
import { DecimalInput, Field, OpBtn, OpConfirm, OpPanel, QueryView, useGet, useSend } from '../../shared/ui/console'

function ConfirmLocation({ application, site, onClose }: {
  application: OperatorResponse
  site?: PartySiteResponse
  onClose: () => void
}) {
  const [latitude, setLatitude] = useState(site?.latitude ?? null)
  const [longitude, setLongitude] = useState(site?.longitude ?? null)
  const save = useSend<PartySiteResponse, SiteRequest>(
    site ? 'put' : 'post', site ? `/api/me/sites/${site.siteId}` : '/api/me/sites',
    { success: 'Đã lưu vị trí trại chính.', onSuccess: onClose, quietError: true },
  )
  const valid = latitude !== null && Math.abs(latitude) <= 90 && longitude !== null && Math.abs(longitude) <= 180
  const mapUrl = `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(application.farmAddress)}`

  return (
    <OpConfirm title="Xác nhận vị trí trại chính" confirmLabel="Lưu tọa độ" disabled={!valid}
      pending={save.isPending} error={save.error} onClose={onClose}
      onConfirm={() => {
        if (!valid) return
        save.mutate({
          siteCode: site?.siteCode ?? 'TRAI-CHINH',
          siteType: 'Farm',
          name: site?.name ?? 'Trại chính (Trại 1)',
          addressLine: site?.addressLine ?? application.farmAddress,
          province: site?.province ?? null,
          latitude,
          longitude,
          contactName: site?.contactName ?? null,
          contactPhone: site?.contactPhone ?? null,
          isDefault: site?.isDefault ?? true,
        })
      }}
    >
      <p>{application.farmAddress}</p>
      <p className="rd-muted">
        <a className="op-link" href={mapUrl} target="_blank" rel="noreferrer">Mở bản đồ</a>
        {' '}và sao chép vĩ độ, kinh độ tại đúng vị trí dàn nuôi.
      </p>
      <div className="op-form__row">
        <Field label="Vĩ độ"><DecimalInput value={latitude} onChange={setLatitude} /></Field>
        <Field label="Kinh độ"><DecimalInput value={longitude} onChange={setLongitude} /></Field>
      </div>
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
              <p className="rd-muted">Xác nhận tọa độ trại để tính khoảng cách giao hàng khi tạo lô.</p>
              <OpBtn onClick={() => setConfirming(true)}>Xác nhận vị trí trại chính</OpBtn>
              {confirming && <ConfirmLocation application={application} site={site} onClose={() => setConfirming(false)} />}
            </OpPanel>
          </section>
        )
      }}
    </QueryView>
  )
}
