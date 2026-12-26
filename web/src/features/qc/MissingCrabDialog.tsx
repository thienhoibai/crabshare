/* Báo không tìm thấy cua trong hộp (POST /api/qc/batches/{lô}/harvest-incidents/missing-crab): chụp ảnh hộp trống, ghi chú tuỳ chọn.
   Chỉ khi máy chủ trả về thì sự cố mới được tính; mất mạng thì báo chưa gửi và giữ ảnh để gửi lại. */
import { useState } from 'react'
import type { CrabUnitResponse, HarvestIncidentView } from '../../shared/api/api.gen'
import { Field, OpConfirm, OpNote, OpPhoto, Select, TextArea, useGet, useSend } from '../../shared/ui/console'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

export function MissingCrabDialog({ batchCode, crabCode, slotCode, onClose, onReported }: {
  batchCode: string
  /** Con đang chọn trên thẻ cân; để trống thì chọn trong danh sách cua còn trong hộp. */
  crabCode?: string
  slotCode?: string | null
  onClose: () => void
  onReported?: () => void
}) {
  const [picked, setPicked] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const [note, setNote] = useState('')
  const boxed = useGet<CrabUnitResponse[]>(crabCode ? null : `/api/batches/${encodeURIComponent(batchCode)}/crab-units`, { status: 'Holding' })
  const options = (boxed.data ?? []).filter((c) => c.currentSlotCode)
  const code = crabCode ?? picked
  // Gửi kèm hộp đang thấy: cua đã đổi hộp thì máy chủ từ chối để đối chiếu lại.
  const slot = crabCode ? slotCode : options.find((c) => c.crabCode === picked)?.currentSlotCode
  const report = useSend<HarvestIncidentView, { crabCode: string; slotCode: string; note: string | null; photo: File }>(
    'post', `/api/qc/batches/${encodeURIComponent(batchCode)}/harvest-incidents/missing-crab`,
    { form: true, quietError: true, success: 'Đã ghi nhận. Người nuôi và Quản trị viên được báo.', onSuccess: () => { onReported?.(); onClose() } },
  )
  return (
    <OpConfirm
      title="Báo không tìm thấy cua"
      sub={crabCode ? `${slotCode ? `Hộp ${slotCode} · ` : ''}${shortCode(crabCode)}` : <LotName code={batchCode} />}
      confirmLabel="Gửi báo cáo"
      variant="danger"
      pending={report.isPending}
      error={report.error}
      disabled={!code || !slot || !photo}
      onConfirm={() => report.mutate({ crabCode: code, slotCode: slot!, note: note.trim() || null, photo: photo! })}
      onClose={onClose}
    >
      <OpNote tone="info">Con này tạm khoá riêng để Admin xác minh. Bạn vẫn cân tiếp các con khác.</OpNote>
      {!crabCode && (
        <Field name="crabCode" label="Con cua" required>
          <Select value={picked} onChange={(e) => setPicked(e.target.value)}>
            <option value="">Chọn theo mã hộp</option>
            {options.map((c) => <option key={c.crabCode} value={c.crabCode}>Hộp {c.currentSlotCode} · {shortCode(c.crabCode)}</option>)}
          </Select>
        </Field>
      )}
      <OpPhoto value={photo} onChange={setPhoto} label="Chụp hộp trống, thấy rõ mã hộp" />
      <Field name="note" label="Ghi chú">
        <TextArea rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}
