/* Tab "Lệnh chi" của /admin/finance: lệnh giải ngân, chi trả, hoàn tiền, phí nền tảng, hoa hồng, trả nhà cung cấp
   (GET /api/admin/payment-instructions?q=&type=&status=&batchCode=&from=&to=&page=, mới nhất trước) và gửi từng lệnh qua cổng thanh toán (POST …/send). */
import { useState } from 'react'
import { Send } from '../../../shared/ui/icons'
import type { PaymentInstructionPage, PaymentInstructionResponse } from '../../../shared/api/api.gen'
import {
  DateRange, Money, OpBtn, OpConfirm, OpDl, OpFacts, OpNote, OpPanel, OpTable, Pager, QueryView, SearchBox, Select, StatusBadge,
  formatDateTime, formatVnd, label, options, toast, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { Cell } from '../quality/shared'
import { BANK_POLL_MS, awaitingBank, canSend } from './financeModel'
import { LotName, useLotNames } from '../../../shared/lots/lots'

/** Người nhận khi máy chủ không gắn tên: phí và hoa hồng về nền tảng, khoản còn lại xem ở ghi chú của lệnh. */
const beneficiary = (i: PaymentInstructionResponse) =>
  i.beneficiary ?? (i.type === 'PlatformFee' || i.type === 'Commission' ? 'Nền tảng CrabShare' : i.type === 'TaxPayment' ? 'Kho bạc Nhà nước'
    : i.type === 'Refund' ? 'Tài khoản đã chuyển tiền' : 'Theo ghi chú')

function SendDialog({ instruction, onClose }: { instruction: PaymentInstructionResponse; onClose: () => void }) {
  const send = useSend<PaymentInstructionResponse, void>('post', `/api/admin/payment-instructions/${instruction.instructionId}/send`, {
    quietError: true,
    onSuccess: (res) => {
      if (res.status === 'Succeeded') toast(`Lệnh chi số ${res.instructionId} đã thành công.`)
      else if (awaitingBank(res.status)) toast(`Đã gửi lệnh chi số ${res.instructionId} sang ngân hàng. Đang chờ ngân hàng báo kết quả.`)
      else toast(`Cổng thanh toán từ chối lệnh chi số ${res.instructionId}. Có thể gửi lại.`, 'danger')
      onClose()
    },
  })
  return (
    <OpConfirm
      title={`Gửi lệnh chi số ${instruction.instructionId}`}
      sub={<>{label('instructionType', instruction.type)} · <LotName code={instruction.batchCode} /></>}
      confirmLabel={instruction.status === 'Failed' ? 'Gửi lại' : 'Gửi lệnh chi'}
      pending={send.isPending}
      error={send.error}
      onClose={onClose}
      onConfirm={() => send.mutate()}
    >
      <OpDl items={[
        { label: 'Người nhận', value: beneficiary(instruction) },
        { label: 'Số tiền chi', value: formatVnd(instruction.amount), total: true },
      ]} />
      <OpNote tone="danger">Thành công thì tiền rời tài khoản của Lô, không thu hồi được.</OpNote>
    </OpConfirm>
  )
}

export default function InstructionsTab() {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const type = filters.get('type')
  const status = filters.get('status')
  // Trang giải ngân và quyết toán dẫn sang đây kèm mã Lô: ô tìm hiện sẵn mã đó, gõ từ khác thì tìm trên mọi Lô.
  const batch = q ? '' : filters.get('batch')
  const lots = useLotNames(!!batch)
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || type || status || batch || from || to)
  const [sending, setSending] = useState<PaymentInstructionResponse | null>(null)
  const instructions = useGet<PaymentInstructionPage>('/api/admin/payment-instructions', { q, type, status, batchCode: batch, from, to, page: filters.page, pageSize: 20 }, {
    refetchInterval: (query) => (query.state.data?.items.some((i) => awaitingBank(i.status)) ? BANK_POLL_MS : false),
  })

  return (
    <>
      <div className="op-toolbar">
        <SearchBox label="Tìm lệnh chi" placeholder="Người nhận, tên Lô hoặc số tiền" value={q || (batch && lots.name(batch))} onSearch={(term) => filters.set({ q: term, batch: null })} />
        <Select aria-label="Lọc theo loại lệnh chi" value={type} onChange={(e) => filters.set({ type: e.target.value })}>
          <option value="">Mọi loại lệnh</option>
          {options('instructionType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <Select aria-label="Lọc theo trạng thái" value={status} onChange={(e) => filters.set({ status: e.target.value })}>
          <option value="">Mọi trạng thái</option>
          {options('instruction').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <DateRange label="Ngày lập" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, type: null, status: null, batch: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
      </div>
      <QueryView query={instructions}>
        {({ items, page, pageSize, total, summary }) => (
          <>
            {(summary.waitingCount > 0 || summary.failedCount > 0) && (
              <OpFacts items={[
                { label: 'Chờ gửi', value: summary.waitingCount, tone: summary.waitingCount ? 'warn' : undefined },
                { label: 'Tiền chờ gửi', value: formatVnd(summary.waitingAmount) },
                { label: 'Bị từ chối', value: summary.failedCount, tone: summary.failedCount ? 'danger' : undefined },
              ]} />
            )}
            <OpPanel>
              <OpTable
                rows={items}
                rowKey={(i) => i.instructionId}
                empty={filtered ? 'Không có lệnh chi nào khớp bộ lọc' : 'Chưa có lệnh chi nào'}
                columns={[
                  {
                    key: 'type', header: 'Lệnh chi',
                    cell: (i) => <Cell main={<StatusBadge kind="instructionType" value={i.type} />} sub={`Số ${i.instructionId}${i.trancheNo !== null ? ` · mốc ${i.trancheNo}` : ''}`} />,
                  },
                  { key: 'batch', header: 'Lô', cell: (i) => <LotName code={i.batchCode} bare /> },
                  { key: 'to', header: 'Người nhận', cell: (i) => <Cell main={beneficiary(i)} sub={i.note} /> },
                  { key: 'amount', header: 'Số tiền', num: true, cell: (i) => <Money value={i.amount} /> },
                  {
                    key: 'status', header: 'Trạng thái',
                    cell: (i) => (
                      <Cell
                        main={<StatusBadge kind="instruction" value={i.status} />}
                        sub={formatDateTime(i.completedAt ?? i.sentAt ?? i.createdAt)}
                      />
                    ),
                  },
                  {
                    key: 'action', header: '',
                    cell: (i) => (canSend(i.status) ? <OpBtn sm onClick={() => setSending(i)}><Send size={15} /> {i.status === 'Failed' ? 'Gửi lại' : 'Gửi'}</OpBtn> : null),
                  },
                ]}
              />
              <Pager page={page} pageSize={pageSize} total={total} onChange={(n) => filters.set({ page: n })} />
            </OpPanel>
          </>
        )}
      </QueryView>
      {sending && <SendDialog instruction={sending} onClose={() => setSending(null)} />}
    </>
  )
}
