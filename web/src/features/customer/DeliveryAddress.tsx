/* Chọn địa chỉ nhận khi mua cua: ghim trên bản đồ, khoảng cách tới trại và cam kết giao xa. Dùng chung cho mua sỉ và gói bán lại. */
import { lazy, Suspense, useState } from 'react'
import { MapPin } from '../../shared/ui/icons'
import type { DeliveryAreaResponse, PartySiteResponse } from '../../shared/api/api.gen'
import { OpBtn, OpLoading, OpModal, OpNote, useGet } from '../../shared/ui/console'
import { SiteForm } from './SiteForm'
import { fmtKm } from './customerData'
import '../../shared/party/address-pin-picker.css'
import './resale.css'

const DeliveryMap = lazy(() => import('../../shared/party/LeafletLocationMap'))

export function useDeliveryAddress({ id, batchCode, sites, enabled }: { id: string; batchCode: string; sites: PartySiteResponse[]; enabled: boolean }) {
  const [siteId, setSiteId] = useState(sites.find(s => s.isDefault)?.siteId ?? sites[0]?.siteId)
  const [risk, setRisk] = useState(false)
  const [adding, setAdding] = useState(false)
  const site = sites.find(s => s.siteId === siteId)
  const area = useGet<DeliveryAreaResponse>(site && enabled ? '/api/batches/' + encodeURIComponent(batchCode) + '/delivery-area' : null, { siteId })
  const position = site?.deliveryPinConfirmed && site.latitude != null && site.longitude != null
    ? { latitude: site.latitude, longitude: site.longitude } : null
  const allowed = !!(position && site?.contactPhone && area.data?.hasCoordinates && !area.data.exceedsDeliveryLimit && (!area.data.longDistance || risk))
  const element = <>
    <div className="resale-address__heading">
      <label htmlFor={'site-' + id}><MapPin size={16} aria-hidden="true" /> Địa chỉ nhận hàng</label>
      <OpBtn type="button" variant="ghost" sm onClick={() => setAdding(true)}>Thêm địa chỉ mới</OpBtn>
    </div>
    <select className="op-select" id={'site-' + id} value={siteId ?? ''} aria-describedby={site ? 'address-' + id : undefined}
      onChange={e => { setSiteId(Number(e.target.value)); setRisk(false) }}>
      {!sites.length && <option value="">Chưa có địa chỉ nhận</option>}
      {sites.map(s => <option key={s.siteId} value={s.siteId}>{s.name}{s.isDefault ? ' (mặc định)' : ''}
        {sites.some(other => other.siteId !== s.siteId && other.name === s.name) ? ' — ' + s.fullAddress : ''}</option>)}
    </select>
    {adding && <OpModal title="Thêm địa chỉ nhận hàng" onClose={() => setAdding(false)} wide>
      <SiteForm onCancel={() => setAdding(false)} onDone={added => { setSiteId(added.siteId); setRisk(false); setAdding(false) }} />
    </OpModal>}
    {site && <p id={'address-' + id}>{site.fullAddress}</p>}
    {position && <div className="resale-address__map">
      <Suspense fallback={<OpLoading label="Đang tải bản đồ điểm nhận…" />}>
        <DeliveryMap label="Bản đồ điểm nhận" readOnly hideNationwide returnLabel="Về điểm nhận" height={245}
          center={position} position={position} initialZoom={15} wardView={false} focusPoint={null} />
      </Suspense>
    </div>}
    {site && (!position || area.data?.hasCoordinates === false) ? <p>Cần xác nhận ghim địa chỉ.</p> :
      area.data && <p>{area.data.exceedsDeliveryLimit ? 'Địa chỉ ngoài bán kính giao.' :
        area.data.distanceKm != null && `Cách trại ${fmtKm(area.data.distanceKm)} · Miễn phí giao hàng`}</p>}
    {area.isError && <div role="alert"><OpNote tone="danger">Chưa kiểm tra được địa chỉ nhận.</OpNote></div>}
    {site && !site.contactPhone && <p>Hãy bổ sung số điện thoại cho địa chỉ nhận.</p>}
    {area.data?.longDistance && !area.data.exceedsDeliveryLimit && <label><input type="checkbox" checked={risk} onChange={e => setRisk(e.target.checked)} /> Tôi xác nhận cua có thể yếu hoặc hao hụt khi giao xa.</label>}
  </>
  return { siteId, risk, allowed, element }
}
