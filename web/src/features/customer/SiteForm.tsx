/* Form thêm hoặc sửa địa điểm nhận hàng trong sổ địa chỉ và khi đặt trước (POST, PUT /api/me/sites). */
import { useEffect, useState, type FormEvent } from 'react'
import type { PartySiteResponse, SiteRequest } from '../../shared/api/api.gen'
import {
  composeVnAddress, findVnProvince, isVnAddressComplete, parseVnAddress, useVnProvinces, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import { Checkbox, Field, Input, OpBtn, OpMore, OpNote, errorMessage, useSend } from '../../shared/ui/console'
import type { MapPosition } from '../../shared/party/LocationMap'
import { DeliveryPin } from './DeliveryPin'

export function SiteForm({ site, onDone, onCancel }: {
  site?: PartySiteResponse
  onDone: (site: PartySiteResponse) => void
  onCancel: () => void
}) {
  const provinces = useVnProvinces()
  const [name, setName] = useState(site?.name ?? '')
  const [address, setAddress] = useState<VnAddressValue>(() =>
    site ? parseVnAddress(provinces, site.addressLine, site.province) : { provinceName: '', wardName: '', streetLine: '' },
  )
  const [touchedAddress, setTouchedAddress] = useState(false)
  const [contactName, setContactName] = useState(site?.contactName ?? '')
  const [contactPhone, setContactPhone] = useState(site?.contactPhone ?? '')
  const [isDefault, setIsDefault] = useState(site?.isDefault ?? false)
  const [submitted, setSubmitted] = useState(false)
  const previousPoint = site?.latitude != null && site.longitude != null
    ? { latitude: site.latitude, longitude: site.longitude } : null
  const [pin, setPin] = useState<MapPosition | null>(site?.deliveryPinConfirmed ? previousPoint : null)
  const savedAddress = !touchedAddress ? site : undefined
  const province = findVnProvince(provinces, address.provinceName)
  const addressReady = savedAddress ? !!savedAddress.addressLine.trim() : isVnAddressComplete(provinces, address)
  const validation = !name.trim() || !addressReady
    ? 'Nhập tên địa điểm, chọn Tỉnh/Thành phố, Phường/Xã và điền số nhà, tên đường.'
    : !pin ? 'Hãy xác nhận ghim tại điểm nhận hàng trên bản đồ.' : ''
  const addressLine = savedAddress?.addressLine ?? composeVnAddress(address.streetLine, address.wardName)
  const provinceName = savedAddress ? savedAddress.province : (address.provinceName.trim() || null)
  const center = savedAddress && previousPoint ? previousPoint : { latitude: province?.lat ?? 16.05, longitude: province?.lng ?? 108.2 }

  useEffect(() => {
    if (!site || touchedAddress || provinces.length === 0) return
    setAddress(parseVnAddress(provinces, site.addressLine, site.province))
  }, [provinces, site, touchedAddress])

  const save = useSend<PartySiteResponse, SiteRequest>(site ? 'put' : 'post', site ? `/api/me/sites/${site.siteId}` : '/api/me/sites', {
    success: site ? 'Đã lưu địa điểm.' : 'Đã thêm địa điểm nhận hàng.',
    quietError: true,
    onSuccess: onDone,
  })

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    event.stopPropagation()
    setSubmitted(true)
    if (validation || !pin) return
    save.mutate({
      siteType: 'DeliveryAddress', name: name.trim(), addressLine, province: provinceName,
      latitude: Number(pin.latitude.toFixed(6)), longitude: Number(pin.longitude.toFixed(6)), deliveryPinConfirmed: true,
      contactName: contactName.trim() || null, contactPhone: contactPhone.trim() || null, isDefault,
    })
  }

  const message = submitted ? validation : ''
  return (
    <form className="op-form" onSubmit={submit} noValidate onKeyDown={event => {
      if (event.key !== 'Enter' || event.nativeEvent.isComposing || !(event.target instanceof HTMLInputElement)
        || event.target.autocomplete !== 'street-address') return
      event.preventDefault()
      const search = event.currentTarget.elements.namedItem('searchDeliveryAddress')
      if (search instanceof HTMLButtonElement) search.click()
    }}>
      <div className="op-form__row">
        <Field label="Tên địa điểm" required>
          <Input value={name} maxLength={150} placeholder="Nhà hàng, kho…" onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field label="Số điện thoại người nhận">
          <Input type="tel" inputMode="tel" value={contactPhone} maxLength={15} autoComplete="tel" onChange={(e) => setContactPhone(e.target.value)} />
        </Field>
      </div>
      <VnAddressPicker
        searchableWard
        provinces={provinces}
        value={address}
        onChange={(next) => { setTouchedAddress(true); setAddress(next); setPin(null) }}
      />
      {addressReady && <DeliveryPin key={JSON.stringify([addressLine, provinceName])}
        streetLine={address.streetLine} locality={[address.wardName, provinceName].filter(Boolean).join(', ')}
        center={center} initialZoom={savedAddress && previousPoint ? 16 : province ? 10 : 6}
        position={pin} onSelect={setPin} />}
      <OpMore label="Tuỳ chọn thêm">
        <Field label="Tên người nhận">
          <Input value={contactName} maxLength={150} autoComplete="name" onChange={(e) => setContactName(e.target.value)} />
        </Field>
        <Checkbox checked={isDefault} onChange={setIsDefault} disabled={site?.isDefault}>Dùng làm địa điểm mặc định</Checkbox>
      </OpMore>
      {(message || save.isError) && <div role="alert"><OpNote tone="danger">{message || errorMessage(save.error)}</OpNote></div>}
      <div className="op-formfoot">
        <OpBtn type="button" variant="ghost" onClick={onCancel}>Đóng</OpBtn>
        <OpBtn type="submit" disabled={save.isPending}>{save.isPending ? 'Đang lưu…' : site ? 'Lưu địa điểm' : 'Thêm địa điểm'}</OpBtn>
      </div>
    </form>
  )
}
