/* Tab "Hợp đồng" của trang chi tiết Lô P: kho hợp đồng góp vốn của Lô. GET /api/admin/batches/{code}/contracts?q=&page=.
   Xem tệp PDF hiện hành: GET /api/contracts/{id}/file. Đường dự phòng UC15: tải bản đã ký ngoài hệ thống,
   POST /api/contracts/{id}/offline-upload (multipart: file, confirmedBothSigned=true). */
import { useState } from 'react'
import { ClipboardCheck, FileText, Undo2, Upload } from '../../shared/ui/icons'
import { scanPending } from '../../shared/contracts/contractsApi'
import '../../shared/contracts/contracts.css'
import type { ContractResponse, ContractSummary, PagedResultOfContractSummary } from '../../shared/api/api.gen'
import {
  Checkbox, Field, Money, OpBadge, OpBtn, OpConfirm, OpPanel, OpTable, Pager, QueryView, SearchBox, StatusBadge, formatDate, openFile, useGet, useSend, useUrlFilters,
} from '../../shared/ui/console'

const MAX_PDF_BYTES = 10 * 1024 * 1024

export default function AdminBatchContracts({ code }: { code: string }) {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const list = useGet<PagedResultOfContractSummary>(`/api/admin/batches/${encodeURIComponent(code)}/contracts`, { q, page: filters.page, pageSize: 20 })
  const [target, setTarget] = useState<ContractSummary | null>(null)
  const [file, setFile] = useState<File | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const upload = useSend<ContractResponse, { file: File; confirmedBothSigned: boolean }>(
    'post',
    () => `/api/contracts/${target?.contractId}/offline-upload`,
    { form: true, success: 'Đã lưu bản hợp đồng đã ký.', quietError: true, onSuccess: () => setTarget(null) },
  )
  const tooLarge = !!file && file.size > MAX_PDF_BYTES
  /** File hợp đồng đã ký (USB token hoặc ký tay rồi quét) do nhà đầu tư hoặc người nuôi tải lên, Admin đang xem để duyệt hoặc trả lại. */
  const [review, setReview] = useState<ContractSummary | null>(null)
  const [checked, setChecked] = useState(false)
  const approve = useSend<ContractResponse, { confirmedBothSigned: boolean }>(
    'post',
    () => `/api/contracts/${review?.contractId}/scan/approve`,
    { success: 'Đã duyệt. Hợp đồng đủ chữ ký.', quietError: true, onSuccess: () => setReview(null) },
  )
  const reject = useSend<ContractResponse>(
    'delete',
    () => `/api/contracts/${review?.contractId}/scan`,
    { success: 'Đã trả lại file đã ký. Các bên ký số trực tuyến hoặc gửi file khác.', quietError: true, onSuccess: () => setReview(null) },
  )

  return (
    <OpPanel title="Hợp đồng góp vốn" subtitle="Mỗi khoản góp một hợp đồng, hai Bên ký số. Lô mới: nhà đầu tư ký và chuyển tiền trước, người nuôi ký sau cùng. Lô cũ: bên nào ký trước cũng được.">
      <div className="op-toolbar">
        <SearchBox label="Tìm hợp đồng" placeholder="Tên nhà đầu tư hoặc số hợp đồng" value={q} onSearch={(term) => filters.set({ q: term })} />
      </div>
      <QueryView query={list}>
        {(page) => <>
          <OpTable
            rows={page.items}
            rowKey={(c) => c.contractId}
            empty={q ? 'Không có hợp đồng nào khớp' : 'Lô chưa có hợp đồng góp vốn'}
            columns={[
              { key: 'investor', header: 'Nhà đầu tư', cell: (c) => <><b>{c.investorName}</b><br /><small className="op-mono rd-muted">{c.contractNo}</small></> },
              { key: 'amount', header: 'Vốn góp', num: true, cell: (c) => <Money value={c.amount} /> },
              {
                key: 'status', header: 'Hợp đồng',
                cell: (c) => (
                  <>
                    {scanPending(c) ? <OpBadge tone="info">Chờ duyệt file đã ký</OpBadge> : <StatusBadge kind="contract" value={c.status} />}
                    {c.fullySignedAt && <><br /><small className="rd-muted">{formatDate(c.fullySignedAt)}{c.signingMethod === 'OfflineUpload' ? ' · ký ngoài hệ thống' : ''}</small></>}
                  </>
                ),
              },
              { key: 'contribution', header: 'Khoản góp', cell: (c) => <StatusBadge kind="contribution" value={c.contributionStatus} /> },
              {
                key: 'act', header: '',
                cell: (c) => (
                  <span className="op-inline">
                    <OpBtn sm variant="ghost" onClick={() => void openFile(`/api/contracts/${c.contractId}/file`)}><FileText size={15} /> PDF</OpBtn>
                    {scanPending(c) ? (
                      <OpBtn sm onClick={() => { approve.reset(); reject.reset(); setChecked(false); setReview(c) }}><ClipboardCheck size={15} /> Duyệt file đã ký</OpBtn>
                    ) : c.status !== 'FullySigned' && c.status !== 'Void' && (
                      <OpBtn sm variant="ghost" onClick={() => { upload.reset(); setFile(null); setConfirmed(false); setTarget(c) }}><Upload size={15} /> Tải bản đã ký</OpBtn>
                    )}
                  </span>
                ),
              },
            ]}
          />
          <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
        </>}
      </QueryView>

      {target && (
        <OpConfirm
          title="Tải bản đã ký ngoài hệ thống"
          sub={`${target.contractNo} · ${target.investorName}`}
          confirmLabel="Lưu bản đã ký"
          pending={upload.isPending}
          error={upload.error}
          disabled={!file || tooLarge || !confirmed}
          onConfirm={() => { if (file) upload.mutate({ file, confirmedBothSigned: true }) }}
          onClose={() => setTarget(null)}
        >
          <Field label="Tệp PDF đã ký" required hint="Tối đa 10 MB" error={tooLarge ? 'Tệp lớn hơn 10 MB.' : undefined}>
            <input className="op-input" type="file" accept="application/pdf" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          </Field>
          <Checkbox checked={confirmed} onChange={setConfirmed}>Tôi đã đối chiếu, bản này đủ chữ ký hai bên.</Checkbox>
        </OpConfirm>
      )}

      {review && (
        <OpConfirm
          title="Duyệt hợp đồng đã ký"
          sub={`${review.contractNo} · ${review.investorName}`}
          confirmLabel="Duyệt: đủ chữ ký"
          pending={approve.isPending || reject.isPending}
          error={approve.error ?? reject.error}
          disabled={!checked}
          onConfirm={() => approve.mutate({ confirmedBothSigned: true })}
          onClose={() => setReview(null)}
        >
          <ol className="ct-hand__steps">
            <li>Mở file và xem trang chữ ký.</li>
            <li>Đủ chữ ký Bên A (người nuôi) và Bên B (nhà đầu tư), ký số hoặc ký tay, thì duyệt.</li>
            <li>Thiếu hoặc sai chữ ký thì trả lại để các bên ký lại.</li>
          </ol>
          <span className="op-inline">
            <OpBtn sm variant="ghost" onClick={() => void openFile(`/api/contracts/${review.contractId}/file`)}><FileText size={15} /> Mở file đã ký</OpBtn>
            <OpBtn sm variant="ghost" disabled={reject.isPending} onClick={() => reject.mutate(undefined)}><Undo2 size={15} /> Trả lại</OpBtn>
          </span>
          <Checkbox checked={checked} onChange={setChecked}>Tôi đã đối chiếu, file đủ chữ ký hai bên.</Checkbox>
        </OpConfirm>
      )}
    </OpPanel>
  )
}
