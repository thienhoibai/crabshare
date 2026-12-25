/* /investor/contribute/:code — Xác minh, công bố rủi ro, giữ chỗ, rồi hoàn tất tiền và chữ ký song song.
   Mỗi lúc mở một việc, có thể chuyển giữa thanh toán và hợp đồng. Dữ liệu máy chủ quyết định việc được phép làm. */
import { useEffect, useState } from 'react'
import { useParams, useSearchParams } from 'react-router'
import { ArrowLeft, Check } from '../../../shared/ui/icons'
import type { ContributionResponse, FundingBatchResponse } from '../../../shared/api/api.gen'
import { useAuthStore } from '../../../shared/auth/authStore'
import { useCountdown } from '../../../shared/ui/kit/kit'
import { OpBack, OpBadge, OpHeading, OpNote, OpPanel, PageTransition, QueryView, useGet } from '../../../shared/ui/console'
import { BuyCrabs } from '../BuyCrabs'
import { fundingHref, enc } from '../investorShared'
import { AmountStep } from './AmountStep'
import { ContractStep } from './ContractStep'
import { PaymentStep } from './PaymentStep'
import { RiskStep } from './RiskStep'
import { LotName } from '../../../shared/lots/lots'

type StepKey = 'kyc' | 'risk' | 'amount' | 'pay' | 'contract'

const STEPS: { key: StepKey; title: string }[] = [
  { key: 'kyc', title: 'Xác minh danh tính' },
  { key: 'risk', title: 'Công bố rủi ro' },
  { key: 'amount', title: 'Số tiền góp' },
  { key: 'pay', title: 'Chuyển khoản' },
  { key: 'contract', title: 'Hợp đồng' },
]

export default function ContributePage() {
  const { code = '' } = useParams()
  const user = useAuthStore((s) => s.user)
  const isOperator = Boolean(user?.roles.includes('OperatorMember'))
  const funding = useGet<FundingBatchResponse>(isOperator ? null : `/api/funding/batches/${enc(code)}`, undefined, { retry: false })
  const { refetch } = funding

  if (isOperator) {
    return (
      <>
        <OpHeading
          crumb={<OpBack href="/operator"><ArrowLeft size={16} /> Cổng người nuôi</OpBack>}
          title="Góp vốn Lô"
          description="Quy định tách bạch vai trò giữa Chủ trại và Nhà đầu tư."
        />
        <div role="alert">
          <OpPanel title="Không thể góp vốn từ tài khoản Chủ trại">
            <OpNote tone="danger">
              Tài khoản Chủ trại không tham gia góp vốn (quy định tách bạch vai trò). Để đầu tư, vui lòng sử dụng tài khoản Nhà đầu tư cá nhân riêng biệt.
            </OpNote>
            <div className="op-formfoot">
              <a className="rd-btn rd-btn--ghost" href="/operator">Quay lại cổng Người nuôi</a>
            </div>
          </OpPanel>
        </div>
      </>
    )
  }

  return <QueryView query={funding}>{(f) => <Flow f={f} refresh={() => void refetch()} />}</QueryView>
}

function Flow({ f, refresh }: { f: FundingBatchResponse; refresh: () => void }) {
  const user = useAuthStore((s) => s.user)
  const contributions = useGet<ContributionResponse[]>('/api/me/contributions')
  const [params] = useSearchParams()
  /** Bước người dùng chủ động mở (sang hợp đồng trước khi chuyển khoản, quay lại chuyển khoản, giữ chỗ lại). ?step=contract mở thẳng bước hợp đồng. */
  const [picked, setPicked] = useState<StepKey | null>(params.get('step') === 'contract' || params.get('buoc') === 'hop-dong' ? 'contract' : null)
  /** Yêu cầu chuyển khoản đang theo dõi trong lần mở trang này. */
  const [paymentId, setPaymentId] = useState<number | null>(null)
  const [paidNow, setPaidNow] = useState(false)

  const reservation = f.myActiveReservation
  const until = reservation ? Date.parse(reservation.expiresAt) : null
  const countdown = useCountdown(until)
  const expired = until !== null && countdown.left === 0
  // Hết giờ giữ chỗ: tải lại để chỗ được trả về.
  useEffect(() => {
    if (expired) refresh()
    // chỉ chạy khi đồng hồ vừa về 0
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [expired])

  const blockedByOperator = Boolean(f.me.blockedByOperatorRole) || Boolean(user?.roles.includes('OperatorMember'))
  if (blockedByOperator) {
    return (
      <>
        <OpHeading
          crumb={<OpBack href={fundingHref(f.batchCode)}><ArrowLeft size={16} /> <LotName code={f.batchCode} /></OpBack>}
          description="Quy định tách bạch vai trò giữa Chủ trại và Nhà đầu tư."
          title={f.title}
        />
        <div role="alert">
          <OpPanel title="Không thể góp vốn từ tài khoản Chủ trại">
            <OpNote tone="danger">
              Tài khoản Chủ trại không tham gia góp vốn (quy định tách bạch vai trò). Để đầu tư, vui lòng sử dụng tài khoản Nhà đầu tư cá nhân riêng biệt.
            </OpNote>
            <div className="op-formfoot">
              <a className="rd-btn rd-btn--ghost" href={fundingHref(f.batchCode)}>Quay lại thông tin Lô</a>
            </div>
          </OpPanel>
        </div>
      </>
    )
  }

  const confirmed = (contributions.data ?? []).filter((c) => c.batchCode === f.batchCode && c.status === 'Confirmed')
  const verified = f.me.kycVerified
  const ready = verified && f.me.riskAcknowledged
  const hasPayment = !!reservation || paymentId !== null
  /** Tiền của khoản đang giữ chỗ đã về (máy chủ báo, hoặc vừa thấy trong lần mở trang này): chỉ còn chờ chữ ký. */
  const paid = paidNow || !!reservation?.paid
  const allowed: Record<StepKey, boolean> = {
    kyc: false,
    risk: false,
    amount: ready,
    pay: hasPayment,
    contract: !!reservation || confirmed.length > 0 || paidNow,
  }
  const auto: StepKey = reservation ? (reservation.paid ? 'contract' : 'pay') : !verified ? 'kyc' : !f.me.riskAcknowledged ? 'risk' : 'amount'
  const step = picked && allowed[picked] ? picked : auto
  // Đã ở bước hợp đồng thì giữ ở đó: ký xong khoản góp được xác nhận, giữ chỗ biến mất, nhưng vẫn phải thấy kết quả ký thay vì nhảy về bước số tiền.
  useEffect(() => {
    if (step === 'contract' && picked === null) setPicked('contract')
  }, [step, picked])
  const index = STEPS.findIndex((s) => s.key === step)
  const done: Record<StepKey, boolean> = {
    kyc: verified,
    risk: f.me.riskAcknowledged,
    amount: !!reservation || confirmed.length > 0,
    pay: paid || (!reservation && confirmed.length > 0),
    contract: !reservation && confirmed.length > 0,
  }

  return (
    <>
      <OpHeading
        crumb={<OpBack href={fundingHref(f.batchCode)}><ArrowLeft size={16} /> <LotName code={f.batchCode} /></OpBack>}
        description={`Bước ${index + 1}/${STEPS.length}: ${STEPS[index].title}`}
        title={f.title}
        action={reservation && !expired
          ? paid ? <OpBadge tone="ok">Đã nhận tiền</OpBadge> : <OpBadge tone="warn">Giữ chỗ còn {countdown.text}</OpBadge>
          : undefined}
      />
      <ol className="inv-stepper" aria-label="Các bước góp vốn">
        {STEPS.map((s, i) => {
          // Chỉ bước đứng trước bước đang mở mới có dấu tích: góp thêm khoản mới thì bước 4 và 5 còn để làm.
          const state = i === index ? 'now' : i < index && done[s.key] ? 'done' : 'todo'
          return (
            <li key={s.key} className={`is-${state}`} aria-current={state === 'now' ? 'step' : undefined}>
              <span className="inv-stepper__dot">{state === 'done' ? <Check size={14} /> : i + 1}</span>
              <span className="inv-stepper__label">{s.title}</span>
            </li>
          )
        })}
      </ol>

      {(step === 'pay' || step === 'contract') && (
        <div className="inv-contribution-tasks">
          <p>{paid
            ? 'Đã nhận tiền. Còn ký hợp đồng là khoản góp được xác nhận.'
            : 'Chuyển khoản và ký hợp đồng có thể thực hiện song song. Khoản góp chỉ được xác nhận khi đủ tiền và chữ ký.'}</p>
          <div className="op-inline" role="group" aria-label="Thanh toán và hợp đồng">
            <button type="button" className="rd-btn rd-btn--ghost" aria-pressed={step === 'pay'} disabled={!allowed.pay || paid} onClick={() => setPicked('pay')}>
              Chuyển khoản{paid ? ': đã nhận tiền' : ''}
            </button>
            <button type="button" className="rd-btn rd-btn--ghost" aria-pressed={step === 'contract'} onClick={() => setPicked('contract')}>Hợp đồng</button>
          </div>
        </div>
      )}

      <PageTransition key={step}>
        {step === 'kyc' && (
          <OpPanel title={STEPS[0].title}>
            <OpNote tone="danger">Bạn chưa xác minh danh tính.</OpNote>
            <div className="op-formfoot">
              <a className="rd-btn rd-btn--primary" href="/investor/profile?tab=verification">
                Xác minh danh tính
              </a>
            </div>
          </OpPanel>
        )}
        {step === 'risk' && <RiskStep onAcknowledged={() => { setPicked(null); refresh() }} />}
        {step === 'amount' && (
          <AmountStep
            f={f}
            hasConfirmed={confirmed.length > 0}
            onReserved={() => { setPaymentId(null); setPaidNow(false); setPicked(null) }}
            onContract={() => setPicked('contract')}
          />
        )}
        {step === 'pay' && (
          <PaymentStep
            reservation={reservation}
            paymentId={paymentId}
            onPayment={setPaymentId}
            onExpire={refresh}
            onPaid={() => { setPaidNow(true); setPicked('contract') }}
            onContract={() => setPicked('contract')}
            onReserveAgain={() => { setPaymentId(null); setPicked('amount') }}
          />
        )}
        {step === 'contract' && (
          <ContractStep batchCode={f.batchCode} reservation={reservation} confirmed={confirmed} onPay={() => setPicked('pay')} />
        )}
      </PageTransition>
      {step === 'contract' && done.contract && <BuyCrabs code={f.batchCode} invested hideWhenClosed laterHref={`/investor/portfolio/${encodeURIComponent(f.batchCode)}`} />}
    </>
  )
}
