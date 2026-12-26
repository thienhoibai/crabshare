/* /operator/claims — Khiếu nại và trả hàng của các đơn thuộc Lô của tôi; người nuôi phản hồi trong hạn (mặc định 48 giờ).
   GET /api/operators/me/claims/paged, GET /api/claims/{claimNo}, ảnh /api/claims/{claimNo}/photo, POST /api/claims/{claimNo}/respond (BR-172…174). */
import { useState } from 'react'
import { MessageSquareWarning } from '../../../shared/ui/icons'
import type { ClaimPage, ClaimResponse, RespondClaimRequest } from '../../../shared/api/api.gen'
import {
  AuthImage, DateRange, DecimalInput, Field, Money, OpAside, OpBadge, OpBtn, OpConfirm, OpDl, OpEmpty, OpHeading, OpIcon, OpPanel, OpRow, OpTabs, Pager, QueryView,
  RadioCards, SearchBox, Select, StatusBadge, TextArea, countOf, formatDateTime, label, options, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { dueText, enc, fmtKg } from './common'
import './sales.css'
import { shortCode } from '../../../shared/lib/shortCode'

type Tab = 'open' | 'answered' | 'escalated' | 'closed' | 'all'

/** Bộ lọc gửi máy chủ của từng mục. */
const FILTERS: Record<Tab, { status?: string; group?: string }> = {
  open: { status: 'Open' },
  answered: { group: 'Answered' },
  escalated: { status: 'Escalated' },
  closed: { group: 'Closed' },
  all: {},
}

const affected = (c: ClaimResponse) => [c.affectedCrabs ? `${c.affectedCrabs} con` : null, c.affectedKg ? fmtKg(c.affectedKg) : null].filter(Boolean).join(' · ') || '—'

export default function ClaimsPage() {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const issueType = filters.get('issueType')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || issueType || from || to)
  // Mở sẵn mục chờ phản hồi; máy chủ báo mục đó hết việc thì mở mục Tất cả.
  const [idle, setIdle] = useState(false)
  const tab: Tab = filters.get('tab') in FILTERS ? filters.get('tab') as Tab : idle ? 'all' : 'open'
  const claims = useGet<ClaimPage>('/api/operators/me/claims/paged', { ...FILTERS[tab], q, issueType, from, to, page: filters.page, pageSize: 20 })
  if (!idle && claims.data && countOf(claims.data.statuses, 'Open') === 0) setIdle(true)

  return (
    <>
      <OpHeading eyebrow="Bán và giao" title="Khiếu nại, trả hàng" />
      <QueryView query={claims}>
        {({ items, statuses, page, pageSize, total }) => {
          if (countOf(statuses) === 0) return <OpEmpty title="Chưa có khiếu nại nào" />
          // Chưa chọn thì mở sẵn khiếu nại đầu tiên đang chờ phản hồi.
          const selected = filters.get('kn') || items.find((c) => c.status === 'Open')?.claimNo
          return (
            <>
              <OpTabs<Tab>
                items={[
                  { key: 'open', label: 'Chờ tôi phản hồi', count: countOf(statuses, 'Open') },
                  { key: 'answered', label: 'Chờ khách', count: countOf(statuses, 'OperatorAccepted', 'OperatorRejected') },
                  { key: 'escalated', label: 'Chuyển Admin', count: countOf(statuses, 'Escalated') },
                  { key: 'closed', label: 'Đã chốt', count: countOf(statuses, 'Accepted', 'Rejected') },
                  { key: 'all', label: 'Tất cả', count: countOf(statuses) },
                ]}
                value={tab}
                onChange={(key) => filters.set({ tab: key })}
                label="Lọc khiếu nại"
              />
              <div className="op-toolbar">
                <SearchBox label="Tìm khiếu nại" placeholder="Người nhận, số điện thoại hoặc tên Lô" value={q} onSearch={(term) => filters.set({ q: term })} />
                <Select aria-label="Vấn đề" value={issueType} onChange={(e) => filters.set({ issueType: e.target.value })}>
                  <option value="">Mọi vấn đề</option>
                  {options('issueType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                </Select>
                <DateRange label="Ngày gửi" from={from} to={to} onChange={filters.set} />
                {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, issueType: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
              </div>
              <div className="op-split">
                <div>
                  <OpPanel className="op-list">
                    {items.length === 0
                      ? <p className="rd-muted">{filtered ? 'Không có khiếu nại nào khớp.' : 'Không có khiếu nại nào ở mục này.'}</p>
                      : items.map((c) => {
                        const due = c.status === 'Open' ? dueText(c.responseDueAt) : null
                        return (
                          <OpRow
                            key={c.claimNo}
                            onClick={() => filters.set({ kn: c.claimNo, page })}
                            media={<OpIcon tone={c.status === 'Open' ? 'warn' : 'mute'}><MessageSquareWarning size={20} /></OpIcon>}
                            title={`${label('issueType', c.issueType)} · ${affected(c)}`}
                            sub={`${label('claimType', c.claimType)} · đơn ${shortCode(c.orderNo)}`}
                            mid={due ? <span className={due.late ? 'op-danger' : 'op-warn'}>{due.late ? 'Quá hạn' : `Phản hồi ${due.text}`}</span> : null}
                            end={<StatusBadge kind="claim" value={c.status} />}
                          />
                        )
                      })}
                    <Pager page={page} pageSize={pageSize} total={total} onChange={(to) => filters.set({ page: to })} />
                  </OpPanel>
                </div>
                {selected && <OpAside><ClaimDetail key={selected} claimNo={selected} /></OpAside>}
              </div>
            </>
          )
        }}
      </QueryView>
    </>
  )
}

function ClaimDetail({ claimNo }: { claimNo: string }) {
  const { specName } = useSpecName()
  const claim = useGet<ClaimResponse>(`/api/claims/${enc(claimNo)}`)
  const [answer, setAnswer] = useState(false)
  return (
    <QueryView query={claim}>
      {(c) => {
        const due = c.status === 'Open' ? dueText(c.responseDueAt) : null
        return (
          <>
            <div className="op-between">
              <span className="op-inline"><OpBadge tone="info">{label('claimType', c.claimType)}</OpBadge><OpBadge tone="warn">{label('issueType', c.issueType)}</OpBadge></span>
              <StatusBadge kind="claim" value={c.status} />
            </div>
            <AuthImage path={`/api/claims/${enc(c.claimNo)}/photo`} alt={`Ảnh khiếu nại ${shortCode(c.claimNo)}`} />
            <p>{c.description}</p>
            <OpDl items={[
              { label: 'Bị ảnh hưởng', value: affected(c) },
              { label: 'Quy cách', value: specName(c.specCode) },
              { label: 'Chuyến giao', value: <a className="op-link op-mono" href={`/operator/deliveries/${enc(c.shipmentNo)}`}>{shortCode(c.shipmentNo)}</a> },
              ...(due ? [{ label: 'Hạn phản hồi', value: <span className={due.late ? 'op-danger' : 'op-warn'}>{formatDateTime(c.responseDueAt)} ({due.text})</span> }] : []),
              ...(c.refundAmount !== null ? [{ label: `Hoàn cho khách (${fmtKg(c.refundKg)})`, value: <Money value={c.refundAmount} />, total: true }] : []),
            ]} />

            {due && !due.late && <OpBtn full onClick={() => setAnswer(true)}>Phản hồi khiếu nại</OpBtn>}

            {c.operatorResponse && (
              <div className="os-item">
                <b>Người nuôi {c.status === 'OperatorRejected' ? 'từ chối' : 'đã phản hồi'}</b>
                <p>{c.operatorResponse}</p>
                {c.customerAgreed !== null && <small className="rd-muted">Khách {c.customerAgreed ? 'đồng ý' : 'không đồng ý'}</small>}
              </div>
            )}
            {c.adminDecision && <div className="os-item"><b>Admin quyết định</b><p>{c.adminDecision}</p></div>}
            {answer && <RespondDialog claim={c} onClose={() => setAnswer(false)} />}
          </>
        )
      }}
    </QueryView>
  )
}

function RespondDialog({ claim, onClose }: { claim: ClaimResponse; onClose: () => void }) {
  const [choice, setChoice] = useState<'accept' | 'reject' | null>(null)
  const [note, setNote] = useState('')
  const [refundKg, setRefundKg] = useState<number | null>(claim.affectedKg)
  const respond = useSend<ClaimResponse, RespondClaimRequest>('post', `/api/claims/${enc(claim.claimNo)}/respond`, {
    success: 'Đã gửi phản hồi cho khách.',
    quietError: true,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title="Phản hồi khiếu nại"
      sub={`${label('issueType', claim.issueType)} · ${affected(claim)}`}
      confirmLabel={choice === 'reject' ? 'Từ chối khiếu nại' : 'Chấp nhận khiếu nại'}
      variant={choice === 'reject' ? 'danger' : 'primary'}
      pending={respond.isPending}
      error={respond.error}
      disabled={!choice || note.trim().length < 3}
      onConfirm={() => respond.mutate({ accept: choice === 'accept', response: note.trim(), refundKg: choice === 'accept' ? refundKg : null })}
      onClose={onClose}
    >
      <RadioCards
        value={choice}
        onChange={setChoice}
        options={[
          { value: 'accept', label: 'Chấp nhận', hint: 'Hoàn tiền theo kg bị ảnh hưởng' },
          { value: 'reject', label: 'Từ chối', hint: 'Khách không đồng ý thì Admin quyết định' },
        ]}
      />
      {choice === 'accept' && (
        <Field name="refundKg" label="Số kg hoàn" hint="Để trống: lấy số khách khai">
          <DecimalInput value={refundKg} onChange={setRefundKg} unit="kg" />
        </Field>
      )}
      <Field name="response" label="Nội dung phản hồi" required>
        <TextArea value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} required />
      </Field>
    </OpConfirm>
  )
}
