/* /operator/register — Hồ sơ hộ nuôi (UC04): hồ sơ xét duyệt, địa điểm, hồ sơ đối tác, bên liên quan.
   GET/PUT /api/operators/me, POST /api/operators, POST /api/operators/me/submit, GET/PUT /api/me/party.
   Trang chỉ trả nội dung vì còn được dùng cho tài khoản đã đăng nhập nhưng chưa thuộc hộ nuôi nào. */
import { useEffect, useState, type FormEvent } from 'react'
import { Send } from 'lucide-react'
import type { OperatorProfileRequest, OperatorResponse, PartyResponse, UpdatePartyRequest } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  Field, Input, OpBadge, OpBtn, OpConfirm, OpError, OpHeading, OpLoading, OpMore, OpNote, OpPanel, Select, StatusBadge, errorMessage, label, options, useGet,
  useSend,
} from '../../shared/ui/console'
import { refreshSession } from '../auth/authApi'
import { composeVnAddress, isVnAddressComplete, parseVnAddress, useVnProvinces, VnAddressPicker, type VnAddressValue } from '../../shared/party/VnAddressPicker'
import { PartyDocuments } from '../../shared/party/PartyDocuments'
import { AuthImage } from '../../shared/ui/console'
import PrimaryFarmLocation from './PrimaryFarmLocation'
import { httpStatus } from './opA'
import RelatedParties from './RelatedParties'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'

function ApplicationForm({ app, party }: { app: OperatorResponse | null; party: PartyResponse }) {
  const individual = party.partyType === 'Individual'
  const company = party.partyType === 'Company'
  const [f, setF] = useState({
    legalName: app?.legalName ?? '', taxCode: app?.taxCode ?? '', businessRegNo: app?.businessRegNo ?? '',
  })
  const provinces = useVnProvinces()
  const [editedAddress, setEditedAddress] = useState<VnAddressValue | null>(null)
  const address = editedAddress ?? parseVnAddress(provinces, app?.farmAddress)
  const farmAddress = editedAddress
    ? [composeVnAddress(address.streetLine, address.wardName), address.provinceName].filter(Boolean).join(', ')
    : app?.farmAddress ?? ''
  const addressReady = editedAddress ? isVnAddressComplete(provinces, address) : !!farmAddress.trim()
  const [confirming, setConfirming] = useState(false)
  const save = useSend<OperatorResponse, OperatorProfileRequest>(app ? 'put' : 'post', app ? '/api/operators/me' : '/api/operators', {
    success: app ? 'Đã lưu hồ sơ.' : 'Đã tạo hồ sơ nháp.',
    onSuccess: () => { if (!app) void refreshSession().catch(() => {}) },
    quietError: true,
  })
  const submit = useSend<OperatorResponse, void>('post', '/api/operators/me/submit', { success: 'Đã gửi hồ sơ xét duyệt.', onSuccess: () => setConfirming(false), quietError: true })
  const canEdit = !app || app.canEdit
  const upload = useSend<void, { File: File }>('post', '/api/operators/me/farm-photo', { form: true, quietError: true, success: 'Đã lưu ảnh trại.' })
  const registration = individual ? null : f.businessRegNo.trim()
  const complete = f.legalName.trim() && addressReady && farmAddress.length <= 300 &&
    (company ? /^[0-9]{10}$/ : /^[0-9]{12}$/).test(f.taxCode.trim()) && (individual || registration)
  const dirty = !app || f.legalName !== app.legalName || f.taxCode !== app.taxCode ||
    registration !== (app.businessRegNo ?? null) || farmAddress !== app.farmAddress
  const onSave = (e: FormEvent) => {
    e.preventDefault()
    if (canEdit && complete) save.mutate({ legalName: f.legalName.trim(), taxCode: f.taxCode.trim(), businessRegNo: registration, farmAddress: farmAddress.trim() })
  }
  const set = (key: keyof typeof f) => (e: { target: { value: string } }) => setF((old) => ({ ...old, [key]: e.target.value }))
  // Hồ sơ nháp đã lưu đủ thì nút chính là gửi duyệt; còn lại nút chính là lưu.
  const readyToSubmit = !!app?.canSubmit && !!app.hasFarmPhoto && !upload.isPending && !dirty && !!complete

  return (
    <>
      <form className="op-form" onSubmit={onSave}>
        <Field label="Loại hình đối tác" hint="Đổi loại hình trong phần Hồ sơ đối tác bên dưới.">
          <Input value={label('partyType', party.partyType)} readOnly />
        </Field>
        <div className="op-form__row">
          <Field label="Tên pháp lý" required>
            <Input value={f.legalName} maxLength={200} disabled={!canEdit} onChange={set('legalName')} placeholder="Trại nuôi cua Năm Căn" />
          </Field>
          <Field label={company ? 'Mã số thuế doanh nghiệp' : individual ? 'Số CCCD' : 'Số định danh của chủ hộ'} required
            hint={individual ? 'Nhập 12 chữ số. Cá nhân không cần số đăng ký kinh doanh.' : company ? 'Nhập 10 chữ số.' : 'Nhập 12 chữ số.'}>
            <Input value={f.taxCode} maxLength={company ? 10 : 12} inputMode="numeric" disabled={!canEdit} onChange={set('taxCode')} />
          </Field>
        </div>
        <div className="op-form__row">
          {!individual && <Field label="Số đăng ký kinh doanh" required>
            <Input value={f.businessRegNo} maxLength={30} disabled={!canEdit} onChange={set('businessRegNo')} />
          </Field>}
        </div>
        {canEdit ? (
          <VnAddressPicker value={address} onChange={setEditedAddress} provinces={provinces} streetLabel="Địa chỉ trại chính (Trại 1)" />
        ) : (
          <Field label="Địa chỉ trại chính (Trại 1)"><Input value={farmAddress} readOnly /></Field>
        )}
        <small className="rd-muted">Nếu có trại khác, bạn có thể thêm sau và gửi ảnh xác minh cho từng trại.</small>
        {farmAddress.length > 300 && <OpNote tone="danger">Địa chỉ trại tối đa 300 ký tự.</OpNote>}
        {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
        {app && (
          <Field label="Ảnh dàn nuôi và hộp có số" hint="Chụp rõ dàn nuôi và số trên hộp. JPG, PNG hoặc WebP, tối đa 5 MB.">
            {app.hasFarmPhoto && <AuthImage key={upload.submittedAt} path="/api/operators/me/farm-photo" alt="Ảnh trại đã gửi" />}
            {canEdit && app.memberRole === 'Owner' && <input type="file" accept="image/jpeg,image/png,image/webp"
              capture="environment" disabled={upload.isPending} onChange={(event) => {
                const file = event.currentTarget.files?.[0]
                if (file) upload.mutate({ File: file })
                event.currentTarget.value = ''
              }} />}
            {upload.isError && <OpNote tone="danger">{errorMessage(upload.error)}</OpNote>}
          </Field>
        )}
        {canEdit && (
          <div className="op-formfoot">
            <OpBtn type="submit" variant={readyToSubmit ? 'ghost' : 'primary'} disabled={!complete || !dirty || save.isPending}>
              {save.isPending ? 'Đang lưu…' : app ? 'Lưu' : 'Tạo hồ sơ'}
            </OpBtn>
            {app?.canSubmit && <OpBtn type="button" variant={readyToSubmit ? 'primary' : 'ghost'} disabled={!readyToSubmit} onClick={() => setConfirming(true)}><Send size={16} /> Gửi xét duyệt</OpBtn>}
          </div>
        )}
      </form>
      {/* OpConfirm tự render <form>, phải đặt ngoài <form> của ApplicationForm để tránh nested form. */}
      {confirming && app && (
        <OpConfirm title="Gửi hồ sơ xét duyệt" sub={app.legalName} confirmLabel="Gửi" pending={submit.isPending} error={submit.error}
          onConfirm={() => submit.mutate()} onClose={() => setConfirming(false)}>
          <p className="rd-muted">Hồ sơ khoá lại cho tới khi Admin có kết quả.</p>
        </OpConfirm>
      )}
    </>
  )
}

function PartyForm({ party }: { party: PartyResponse }) {
  const [f, setF] = useState({
    legalName: party.legalName, partyType: party.partyType, registrationNo: party.registrationNo ?? '', representative: party.representative ?? '', phone: party.phone ?? '',
  })
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', { success: 'Đã lưu hồ sơ đối tác.', quietError: true })
  const organisation = f.partyType !== 'Individual'
  const onSave = (e: FormEvent) => {
    e.preventDefault()
    save.mutate({
      legalName: f.legalName.trim(), partyType: f.partyType, registrationNo: organisation ? f.registrationNo.trim() || null : null,
      representative: f.representative.trim() || null, phone: f.phone.trim() || null,
    })
  }
  return (
    <form className="op-form" onSubmit={onSave}>
      <div className="op-inline">
        <OpBadge>{party.partyCode}</OpBadge>
        <StatusBadge kind="verification" value={party.verificationStatus} />
        {party.roles.map((r) => <OpBadge key={r.roleType} tone={r.status === 'Active' ? 'ok' : r.status === 'Pending' ? 'warn' : 'mute'}>{label('roleType', r.roleType)} · {label('partyRole', r.status)}</OpBadge>)}
      </div>
      {party.rejectReason && <OpNote tone="danger">Bị từ chối xác minh: {party.rejectReason}</OpNote>}
      <div className="op-form__row">
        <Field label="Tên pháp lý" required hint="Phải khớp tên chủ tài khoản nhận tiền">
          <Input value={f.legalName} maxLength={200} onChange={(e) => setF({ ...f, legalName: e.target.value })} />
        </Field>
        <Field label="Loại đối tác">
          <Select value={f.partyType} onChange={(e) => setF({ ...f, partyType: e.target.value, registrationNo: '' })}>
            {options('partyType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </Select>
        </Field>
      </div>
      <div className="op-form__row">
        {organisation && <Field label="Số đăng ký đối tác">
          <Input value={f.registrationNo} maxLength={30} onChange={(e) => setF({ ...f, registrationNo: e.target.value })} />
        </Field>}
        <Field label="Người đại diện" required={organisation}>
          <Input value={f.representative} maxLength={150} onChange={(e) => setF({ ...f, representative: e.target.value })} />
        </Field>
        <Field label="Điện thoại">
          <Input type="tel" inputMode="tel" value={f.phone} maxLength={15} onChange={(e) => setF({ ...f, phone: e.target.value })} />
        </Field>
      </div>
      {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
      <div className="op-formfoot">
        <OpBtn type="submit" variant="ghost" disabled={!f.legalName.trim() || (organisation && !f.representative.trim()) || save.isPending}>
          {save.isPending ? 'Đang lưu…' : 'Lưu hồ sơ đối tác'}
        </OpBtn>
      </div>
    </form>
  )
}

export default function OperatorRegistration() {
  const application = useGet<OperatorResponse>('/api/operators/me', undefined, { retry: false })
  const party = useGet<PartyResponse>('/api/me/party', undefined, { retry: false })
  const isMember = useAuthStore((s) => !!s.user?.roles.includes('OperatorMember'))
  const none = application.isError && httpStatus(application.error) === 404
  const app = application.data ?? null

  useEffect(() => {
    if (app && !isMember) void refreshSession().catch(() => {})
  }, [app, isMember])

  return (
    <>
      <OpHeading eyebrow="Hồ sơ" title="Hồ sơ hộ nuôi" />

      <OpPanel
        title="Hồ sơ xét duyệt"
        action={app ? <StatusBadge kind="operator" value={app.status} /> : none ? <OpBadge>Chưa có hồ sơ</OpBadge> : undefined}
      >
        {application.isPending ? <OpLoading /> : application.isError && !none ? <OpError error={application.error} onRetry={() => void application.refetch()} /> : (
          <>
            {app?.status === 'Submitted' ? (
              <OpNote tone="info">Hồ sơ đã gửi và đang chờ Admin xét duyệt. Sau khi được duyệt bạn có thể đánh số hộp và tạo Lô.</OpNote>
            ) : app?.status === 'Approved' ? (
              <OpNote tone="ok">
                Hồ sơ hộ nuôi đã được duyệt.{' '}
                {isMember
                  ? <a className="op-link" href="/operator">Vào cổng người nuôi</a>
                  : <button type="button" className="op-link" onClick={() => void refreshSession()}>Mở cổng người nuôi</button>}
              </OpNote>
            ) : app?.status === 'Rejected' ? (
              <OpNote tone="danger">
                <b>Hồ sơ bị từ chối:</b> {app.rejectionReason ?? party.data?.rejectReason ?? 'Vui lòng đối chiếu lại thông tin pháp lý và liên hệ Admin.'}
              </OpNote>
            ) : app?.status === 'Suspended' ? (
              <SuspendedOperatorBanner operator={app} />
            ) : null}
            {party.data && <ApplicationForm key={`${app?.operatorId ?? 'new'}-${app?.status}-${party.data.partyType}`}
              app={app} party={party.data} />}
            {party.isError && <OpError error={party.error} onRetry={() => void party.refetch()} />}
          </>
        )}
      </OpPanel>

      {app?.status === 'Approved' && app.memberRole === 'Owner' && <PrimaryFarmLocation application={app} />}

      {(party.data || app) && (
        <OpPanel title="Thông tin khác">
          {party.data && (
            <OpMore label="Hồ sơ đối tác">
              <PartyForm key={`${party.data.partyId}-${party.data.verificationStatus}`} party={party.data} />
              <PartyDocuments party={party.data} />
            </OpMore>
          )}
          {app && <RelatedParties />}
        </OpPanel>
      )}
    </>
  )
}
