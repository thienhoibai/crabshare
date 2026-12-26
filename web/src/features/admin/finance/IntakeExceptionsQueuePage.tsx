/* /admin/intake-exceptions — Hàng đợi xét duyệt ngoại lệ cua chết trước khi có ảnh thả hộp (Mốc 1 giải ngân). */
import { useState } from 'react'
import { CheckCircle2, XCircle } from '../../../shared/ui/icons'
import type { IntakeExceptionResponse, PagedResultOfIntakeExceptionResponse, ReviewIntakeExceptionRequest } from '../../../shared/api/api.gen'
import {
  AuthImage, DateRange, Field, OpBadge, OpBtn, OpConfirm, OpDl, OpHeading, OpPanel, OpTable, Pager, QueryView, SearchBox, TextArea, formatDateTime,
  useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { exceptionStatusLabel } from '../../operator/opA'
import { Cell } from '../quality/shared'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

function ReviewExceptionDialog({ item, decision, onClose }: {
  item: IntakeExceptionResponse
  decision: 'Approve' | 'Reject'
  onClose: () => void
}) {
  const [note, setNote] = useState('')
  const send = useSend<IntakeExceptionResponse, ReviewIntakeExceptionRequest>(
    'post',
    `/api/admin/intake-exceptions/${item.exceptionId}/review`,
    {
      quietError: true,
      success: decision === 'Approve' ? 'Đã duyệt ngoại lệ cua chết trước thả.' : 'Đã từ chối hồ sơ ngoại lệ.',
      onSuccess: onClose,
    },
  )
  const needsNote = decision === 'Reject'
  return (
    <OpConfirm
      title={decision === 'Approve' ? 'Duyệt ngoại lệ cua chết' : 'Từ chối ngoại lệ cua chết'}
      sub={<>Hồ sơ {shortCode(item.exceptionNo)} · Con {shortCode(item.crabCode)} · <LotName code={item.batchCode} /></>}
      confirmLabel={decision === 'Approve' ? 'Duyệt ngoại lệ' : 'Từ chối'}
      variant={decision === 'Approve' ? 'primary' : 'danger'}
      pending={send.isPending}
      error={send.error}
      disabled={needsNote && note.trim().length < 5}
      onClose={onClose}
      onConfirm={() => send.mutate({ decision, note: note.trim() || null, rowVersion: item.rowVersion })}
    >
      <OpDl items={[
        { label: 'Phiếu nhận / Thời điểm nhận', value: `${shortCode(item.receiptNo)} · ${formatDateTime(item.receivedAt)}` },
        { label: 'Thời điểm báo chết', value: formatDateTime(item.diedAt) },
        { label: 'Người gửi & Lý do', value: `${item.submittedByName}: ${item.reason}` },
      ]} />
      <AuthImage path={`/api/operators/me/evidence/${item.evidenceId}/image`} alt={`Ảnh ngoại lệ ${shortCode(item.crabCode)}`} square />
      <Field name="note" label={needsNote ? 'Lý do từ chối' : 'Ghi chú duyệt'} required={needsNote} hint={needsNote ? 'Ít nhất 5 ký tự' : undefined}>
        <TextArea rows={2} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export default function IntakeExceptionsQueuePage() {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || from || to)
  const status = filters.get('status') || 'PendingReview'
  const setStatus = (value: string) => filters.set({ status: value === 'PendingReview' ? null : value })
  const [target, setTarget] = useState<{ item: IntakeExceptionResponse; decision: 'Approve' | 'Reject' } | null>(null)
  const list = useGet<PagedResultOfIntakeExceptionResponse>('/api/admin/intake-exceptions', { q, status, from, to, page: filters.page, pageSize: 20 })

  return (
    <>
      <OpHeading
        eyebrow="Tiền"
        title="Ngoại lệ cua chết trước ảnh thả"
        description="Xét các ca cua chết sau kiểm đầu vào, trước khi kịp chụp ảnh xác nhận Mốc 1."
      />
      <div className="op-toolbar">
        <SearchBox label="Tìm hồ sơ ngoại lệ" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
        <OpBtn sm variant={status === 'PendingReview' ? 'selected' : 'outline'} onClick={() => setStatus('PendingReview')}>Chờ duyệt</OpBtn>
        <OpBtn sm variant={status === 'Approved' ? 'selected' : 'outline'} onClick={() => setStatus('Approved')}>Đã duyệt</OpBtn>
        <OpBtn sm variant={status === 'Rejected' ? 'selected' : 'outline'} onClick={() => setStatus('Rejected')}>Từ chối</OpBtn>
        <OpBtn sm variant={status === 'All' ? 'selected' : 'outline'} onClick={() => setStatus('All')}>Tất cả</OpBtn>
        <DateRange label="Ngày gửi" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
      </div>
      <QueryView query={list}>
        {(page) => (
          <OpPanel>
            <OpTable
              rows={page.items}
              rowKey={(r) => r.exceptionId}
              empty={filtered ? 'Không có hồ sơ nào khớp' : 'Không có hồ sơ ngoại lệ nào'}
              columns={[
                { key: 'ex', header: 'Hồ sơ & Lô', cell: (r) => <Cell main={<>Hồ sơ <b className="op-mono">{shortCode(r.exceptionNo)}</b> · <LotName code={r.batchCode} /></>} sub={`Mã cua ${shortCode(r.crabCode)} · ${shortCode(r.receiptNo)}`} /> },
                { key: 'reason', header: 'Lý do', cell: (r) => <Cell main={r.reason} sub={`Gửi bởi ${r.submittedByName}`} /> },
                { key: 'at', header: 'Nhận / Chết', cell: (r) => <Cell main={formatDateTime(r.receivedAt)} sub={`Chết ${formatDateTime(r.diedAt)}`} /> },
                { key: 'st', header: 'Trạng thái', cell: (r) => <OpBadge tone={r.reviewStatus === 'Approved' ? 'ok' : r.reviewStatus === 'Rejected' ? 'danger' : 'warn'}>{exceptionStatusLabel(r.reviewStatus)}</OpBadge> },
                {
                  key: 'act',
                  header: '',
                  cell: (r) => r.reviewStatus === 'PendingReview' ? (
                    <span className="op-inline">
                      <OpBtn sm onClick={() => setTarget({ item: r, decision: 'Approve' })}><CheckCircle2 size={14} /> Duyệt</OpBtn>
                      <OpBtn sm variant="danger" onClick={() => setTarget({ item: r, decision: 'Reject' })}><XCircle size={14} /> Từ chối</OpBtn>
                    </span>
                  ) : (
                    r.reviewNote ? <small className="rd-muted">{r.reviewNote}</small> : null
                  ),
                },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
          </OpPanel>
        )}
      </QueryView>
      {target && <ReviewExceptionDialog item={target.item} decision={target.decision} onClose={() => setTarget(null)} />}
    </>
  )
}
