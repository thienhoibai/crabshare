/* /operator/contract — Hợp đồng góp vốn của các Lô của hộ nuôi tôi. Hai Bên ký số trên cùng một tệp PDF.
   Lô ký trước trả sau: nhà đầu tư ký rồi chuyển tiền, chủ hộ nuôi ký sau cùng. Lô cũ: bên nào ký trước cũng được.
   Nhà đầu tư đã ký (và đã trả ở Lô mới) thì chỉ còn chữ ký của chủ hộ nuôi (nằm đầu tab Chờ tôi ký). Máy chủ chia nhóm và đếm.
   GET /api/operator/contracts/paged, GET /api/contracts/{id}, tệp /api/contracts/{id}/file, POST /api/contracts/{id}/sign.
   Tải bản ký ngoài hệ thống (offline-upload) là quyền của Admin nên không có ở trang này. */
import { useState, type ReactNode } from 'react'
import { useSearchParams } from 'react-router'
import { ArrowLeft, FileSignature, FileText } from '../../../shared/ui/icons'
import type { ContractPage, ContractResponse, ContractSummary } from '../../../shared/api/api.gen'
import {
  Money, OpBack, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFlow, OpHeading, OpKv, OpMore, OpNote, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, StatusBadge,
  countOf, formatDateTime, formatVnd, openFile, useBlobUrl, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { awaitsMySignature, scanPending } from '../../../shared/contracts/contractsApi'
import './sales.css'
import { LotName } from '../../../shared/lots/lots'

type Tab = 'mine' | 'investor' | 'done' | 'all'

/** Lô ký trước trả sau, chưa tới lượt người nuôi: đang chờ việc gì ở nhà đầu tư. null là trạng thái thường. */
const waitsForInvestor = (c: { status: string; nextSigner: string | null; awaitingPayment: boolean }) =>
  c.awaitingPayment ? 'Chờ nhà đầu tư chuyển tiền'
    : c.status === 'Draft' && c.nextSigner === 'Investor' ? 'Chờ nhà đầu tư ký' : null

function ContractBadge({ c }: { c: ContractSummary | ContractResponse }) {
  const waiting = scanPending(c) ? 'Chờ duyệt' : waitsForInvestor(c)
  return waiting ? <OpBadge tone="info">{waiting}</OpBadge> : <StatusBadge kind="contract" value={c.status} />
}

/** Nhóm hợp đồng gửi máy chủ của từng mục; máy chủ tính "chờ tôi" theo Bên đang đăng nhập. */
const GROUPS: Record<Tab, string> = { mine: 'AwaitingMe', investor: 'AwaitingOther', done: 'Done', all: '' }

export default function ContractsPage() {
  const [params, setParams] = useSearchParams()
  const id = Number(params.get('id') ?? params.get('hd'))
  return id > 0
    ? <ContractDetail id={id} />
    : <ContractList onOpen={(contractId) => setParams({ id: String(contractId) })} />
}

function ContractList({ onOpen }: { onOpen: (id: number) => void }) {
  const filters = useUrlFilters()
  const q = filters.get('q')
  // Mở sẵn mục chờ tôi ký; máy chủ báo mục đó hết việc thì mở mục Tất cả.
  const [idle, setIdle] = useState(false)
  const tab: Tab = filters.get('tab') in GROUPS ? filters.get('tab') as Tab : idle ? 'all' : 'mine'
  const contracts = useGet<ContractPage>('/api/operator/contracts/paged', { group: GROUPS[tab], q, page: filters.page, pageSize: 20 })
  if (!idle && contracts.data?.awaitingMe === 0) setIdle(true)
  return (
    <>
      <OpHeading eyebrow="Tiền" title="Hợp đồng góp vốn" description="Lô mới: nhà đầu tư ký và chuyển tiền trước, bạn ký sau cùng. Lô cũ: ai ký trước cũng được." />
      <QueryView query={contracts}>
        {({ items, awaitingMe, awaitingOther, statuses, page, pageSize, total }) => {
          if (countOf(statuses) === 0) return <OpEmpty title="Chưa có hợp đồng góp vốn nào" />
          return (
            <>
              <OpTabs<Tab>
                items={[
                  { key: 'mine', label: 'Chờ tôi ký', count: awaitingMe },
                  { key: 'investor', label: 'Chờ nhà đầu tư', count: awaitingOther },
                  { key: 'done', label: 'Đủ chữ ký', count: countOf(statuses, 'FullySigned') },
                  { key: 'all', label: 'Tất cả', count: countOf(statuses) },
                ]}
                value={tab}
                onChange={(key) => filters.set({ tab: key })}
                label="Lọc hợp đồng"
              />
              <div className="op-toolbar">
                <SearchBox label="Tìm hợp đồng" placeholder="Tên nhà đầu tư, tên Lô hoặc số hợp đồng" value={q} onSearch={(term) => filters.set({ q: term })} />
              </div>
              <OpPanel>
                <OpTable
                  rows={items}
                  rowKey={(c) => c.contractId}
                  empty={q ? 'Không có hợp đồng nào khớp' : 'Không có hợp đồng nào ở mục này'}
                  onRowClick={(c) => onOpen(c.contractId)}
                  columns={[
                    { key: 'investor', header: 'Nhà đầu tư', cell: (c) => <><b>{c.investorName}</b><span className="os-sub op-mono">{c.contractNo}</span>{c.status === 'InvestorSigned' && awaitsMySignature(c) && <span className="os-sub">Đã ký, chờ bạn ký</span>}</> },
                    { key: 'batch', header: 'Lô', cell: (c) => c.batchTitle },
                    { key: 'amount', header: 'Vốn góp', num: true, cell: (c) => <Money value={c.amount} /> },
                    { key: 'status', header: 'Trạng thái', cell: (c) => <ContractBadge c={c} /> },
                    { key: 'open', header: '', cell: (c) => <OpBtn sm variant="ghost" onClick={(e) => { e.stopPropagation(); onOpen(c.contractId) }}>{awaitsMySignature(c) ? 'Xem và ký' : 'Xem'}</OpBtn> },
                  ]}
                />
                <Pager page={page} pageSize={pageSize} total={total} onChange={(to) => filters.set({ page: to })} />
              </OpPanel>
            </>
          )
        }}
      </QueryView>
    </>
  )
}

function ContractDetail({ id }: { id: number }) {
  const contract = useGet<ContractResponse>(`/api/contracts/${id}`)
  const crumb = <OpBack href="/operator/contract"><ArrowLeft size={16} /> Hợp đồng góp vốn</OpBack>
  return (
    <QueryView query={contract}>
      {(c) => <ContractView c={c} crumb={crumb} />}
    </QueryView>
  )
}

function ContractView({ c, crumb }: { c: ContractResponse; crumb: ReactNode }) {
  const [confirm, setConfirm] = useState(false)
  const filePath = `/api/contracts/${c.contractId}/file`
  // Thêm mã băm vào đường dẫn để tải lại bản xem trước sau mỗi chữ ký.
  const pdf = useBlobUrl(`${filePath}?v=${c.currentHash}`)
  const sign = useSend<ContractResponse, void>('post', `/api/contracts/${c.contractId}/sign`, {
    success: (r) => r.status === 'FullySigned' ? 'Đã ký hợp đồng. Hợp đồng đủ chữ ký hai Bên.' : 'Đã ký hợp đồng. Đã báo nhà đầu tư ký.',
    quietError: true,
    onSuccess: () => setConfirm(false),
  })
  const signed = (role: string) => c.signatures.find((s) => s.role === role)
  const farm = signed('Operator')
  const investor = signed('Investor')
  const live = c.status !== 'Void'
  // Hợp đồng ký số còn mở. Ở Lô ký trước trả sau người nuôi còn phải đợi nhà đầu tư ký và chuyển tiền (waitsForInvestor).
  const open = live && c.status !== 'FullySigned' && c.signingMethod === 'DigitalSignature'

  return (
    <>
      <OpHeading
        crumb={crumb}
        eyebrow={<><LotName code={c.batchCode} /> · {c.contractNo}</>}
        title={`Hợp đồng với ${c.investorName}`}
        action={<ContractBadge c={c} />}
      />
      {/* Câu cảnh báo pháp lý do máy chủ trả về, phải thấy trước khi ký. */}
      <OpNote>{c.legalNotice}</OpNote>

      <OpPanel accent={c.canSign} title={`Vốn góp ${formatVnd(c.amount)}`}>
        {c.awaitingPayment && <OpNote tone="info">Nhà đầu tư chưa chuyển tiền. Bạn ký được khi tiền đã về.</OpNote>}
        {waitsForInvestor(c) && !investor && <OpNote tone="info">Nhà đầu tư chưa ký. Bạn ký sau khi họ ký và chuyển tiền.</OpNote>}
        {investor && !farm && open && !c.awaitingPayment && (
          <OpNote tone="ok">Nhà đầu tư {investor.signerName} đã ký lúc {formatDateTime(investor.signedAt)}. Chỉ còn chữ ký của bạn.</OpNote>
        )}
        {c.status === 'FullySigned' && investor && (
          <OpNote tone="ok">Nhà đầu tư {investor.signerName} đã ký hợp đồng góp {formatVnd(c.amount)}. Hợp đồng đủ chữ ký hai Bên.</OpNote>
        )}
        <OpFlow steps={[
          { title: 'Chủ hộ nuôi ký', sub: farm ? `${farm.signerName} · ${formatDateTime(farm.signedAt)}` : undefined, state: farm ? 'done' : open && !waitsForInvestor(c) ? 'now' : live ? 'todo' : 'bad' },
          { title: 'Nhà đầu tư ký', sub: investor ? `${investor.signerName} · ${formatDateTime(investor.signedAt)}` : undefined, state: investor ? 'done' : open ? 'now' : 'todo' },
        ]} />
        <div className="op-inline">
          {c.canSign && <OpBtn onClick={() => { sign.reset(); setConfirm(true) }}><FileSignature size={17} /> Ký số hợp đồng</OpBtn>}
          <OpBtn variant="ghost" onClick={() => void openFile(filePath)}><FileText size={17} /> Mở tệp PDF</OpBtn>
        </div>
        {!c.canSign && !farm && open && !waitsForInvestor(c) && <small className="rd-muted">Chủ hộ nuôi mới ký được.</small>}
      </OpPanel>

      {pdf.url && <iframe className="os-pdf" title={`Hợp đồng ${c.contractNo}`} src={pdf.url} />}
      {pdf.error && <small className="rd-muted">Không xem trước được tệp PDF của hợp đồng này.</small>}

      <OpMore label="Chi tiết hợp đồng">
        <div className="op-stack">
          <OpKv items={[
            { label: 'Bên A, người nuôi', value: c.operatorName },
            { label: 'Khoản góp', value: <StatusBadge kind="contribution" value={c.contributionStatus} /> },
            { label: 'Mẫu hợp đồng', value: c.templateVersion },
            { label: 'Cách ký', value: c.signingMethod === 'OfflineUpload' ? 'Ký trên giấy' : 'Ký số' },
            { label: 'Lập lúc', value: formatDateTime(c.createdAt) },
            { label: 'Đủ chữ ký lúc', value: formatDateTime(c.fullySignedAt) },
          ]} />
          <p className="os-hash">Mã băm bản đang xem: <code>{c.currentHash}</code></p>
          {c.finalHash && <p className="os-hash">Mã băm bản cuối: <code>{c.finalHash}</code></p>}
        </div>
      </OpMore>

      {confirm && (
        <OpConfirm
          title="Ký số hợp đồng"
          sub={`${c.investorName} · ${c.contractNo}`}
          confirmLabel="Ký hợp đồng"
          pending={sign.isPending}
          error={sign.error}
          onConfirm={() => sign.mutate()}
          onClose={() => setConfirm(false)}
        >
          <p>{investor
            ? 'Nhà đầu tư đã ký. Bạn ký là hợp đồng đủ chữ ký hai Bên. Đã ký thì không rút lại được.'
            : 'Bạn ký phần của người nuôi trên tệp đang xem, hệ thống báo nhà đầu tư ký tiếp. Đã ký thì không rút lại được.'}</p>
        </OpConfirm>
      )}
    </>
  )
}
