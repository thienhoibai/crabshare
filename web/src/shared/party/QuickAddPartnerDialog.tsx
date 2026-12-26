/* Hộp thoại thêm nhanh nhà cung cấp hoặc bên cam kết thu mua ngay trên form tạo Lô.
   Dùng chung cho cả người nuôi (POST /api/parties/external) và Admin (POST /api/admin/parties). */
import { useState } from 'react'
import type { ExternalPartyRequest, PartyResponse } from '../api/api.gen'
import { Field, Input, OpConfirm, OpMore, OpNote, Select, options, useSend } from '../ui/console'

type RoleType = 'Supplier' | 'OfftakeBuyer'

export default function QuickAddPartnerDialog({ endpoint, roleType, title, confirmLabel, note, onClose, onCreated }: {
  endpoint: '/api/parties/external' | '/api/admin/parties'
  roleType: RoleType
  title?: string
  confirmLabel?: string
  note?: string
  onClose: () => void
  onCreated: (party: PartyResponse) => void
}) {
  const [legalName, setLegalName] = useState('')
  const [phone, setPhone] = useState('')
  const [partyType, setPartyType] = useState('Household')
  const [registrationNo, setRegistrationNo] = useState('')
  const [representative, setRepresentative] = useState('')

  const isBuyer = roleType === 'OfftakeBuyer'
  const create = useSend<PartyResponse, ExternalPartyRequest>('post', endpoint, {
    success: (party) => party.verificationStatus !== 'Verified'
      ? (isBuyer ? 'Đã gửi đề nghị bên cam kết thu mua — chờ Admin xác minh.' : 'Đã gửi đề nghị nhà cung cấp — chờ Admin xác minh.')
      : (isBuyer ? 'Đã thêm bên cam kết thu mua.' : 'Đã thêm nhà cung cấp.'),
    onSuccess: (party) => { onCreated(party); onClose() },
    quietError: true,
  })

  return (
    <OpConfirm
      title={title ?? (isBuyer ? 'Thêm bên cam kết thu mua' : 'Thêm nhà cung cấp cua')}
      confirmLabel={confirmLabel ?? 'Thêm'}
      pending={create.isPending}
      error={create.error}
      disabled={!legalName.trim() || phone.trim().length < 8}
      onClose={onClose}
      onConfirm={() => create.mutate({
        legalName: legalName.trim(),
        partyType,
        registrationNo: registrationNo.trim() || null,
        representative: representative.trim() || null,
        phone: phone.trim(),
        roleType,
      })}
    >
      {note && <OpNote tone="info">{note}</OpNote>}
      <Field name="legalName" label="Tên pháp lý" required>
        <Input
          value={legalName}
          maxLength={200}
          autoFocus
          onChange={(e) => setLegalName(e.target.value)}
          placeholder={isBuyer ? 'Vựa thu mua hải sản Minh Hải' : 'Vựa cua giống Rạch Gốc'}
        />
      </Field>
      <Field name="phone" label="Điện thoại" required>
        <Input type="tel" inputMode="tel" value={phone} maxLength={15} onChange={(e) => setPhone(e.target.value)} placeholder="09…" />
      </Field>
      <OpMore label="Tuỳ chọn thêm">
        <div className="op-form__row">
          <Field name="partyType" label="Loại đối tác">
            <Select value={partyType} onChange={(e) => setPartyType(e.target.value)}>
              {options('partyType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
            </Select>
          </Field>
          <Field name="registrationNo" label="Số đăng ký">
            <Input value={registrationNo} maxLength={30} onChange={(e) => setRegistrationNo(e.target.value)} />
          </Field>
        </div>
        <Field name="representative" label="Người đại diện">
          <Input value={representative} maxLength={150} onChange={(e) => setRepresentative(e.target.value)} />
        </Field>
      </OpMore>
    </OpConfirm>
  )
}
