/* /investor/contribute/:code — Xác minh, công bố rủi ro, giữ chỗ, rồi hợp đồng và chuyển khoản.
   Lô ký trước trả sau (signFirst): ký hợp đồng, rồi chuyển khoản, rồi chờ người nuôi ký; bước đang mở suy hoàn toàn từ dữ liệu máy chủ.
   Lô cũ: tiền và chữ ký song song, người dùng chuyển qua lại được. */
import { useEffect, useState } from 'react'
import { useParams, useSearchParams } from 'react-router'
import type { RefetchOptions } from '@tanstack/react-query'
import { ArrowLeft, Check } from '../../../shared/ui/icons'
import type { ContributionResponse, FundingBatchResponse } from '../../../shared/api/api.gen'
import { useAuthStore } from '../../../shared/auth/authStore'
import { useCountdown } from '../../../shared/ui/kit/kit'
import { OpBack, OpBadge, OpHeading, OpNote, OpPanel, PageTransition, QueryView, formatVnd, useGet } from '../../../shared/ui/console'
import { BuyCrabs } from '../BuyCrabs'
import { fundingHref, enc } from '../investorShared'
import { AmountStep } from './AmountStep'
import { ContractStep } from './ContractStep'
import { PaymentStep } from './PaymentStep'
import { RiskStep } from './RiskStep'
import { useKycStatus } from '../../accounts/kycApi'
import { LotName } from '../../../shared/lots/lots'

type StepKey = 'kyc' | 'risk' | 'amount' | 'pay' | 'contract'

const STEPS: { key: StepKey; title: string }[] = [
  { key: 'kyc', title: 'Xác minh danh tính' },
  { key: 'risk', title: 'Công bố rủi ro' },
  { key: 'amount', title: 'Số tiền góp' },
  { key: 'pay', title: 'Chuyển khoản' },
  { key: 'contract', title: 'Hợp đồng' },
]
/** Lô ký trước trả sau: hợp đồng là bước 4, chuyển khoản là bước 5. */
const SIGN_FIRST_STEPS = [...STEPS.slice(0, 3), STEPS[4], STEPS[3]]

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

  // Lô ký trước trả sau đã có dữ liệu thì giữ trang khi một lần hỏi lại bị lỗi, rồi tự hỏi tiếp. Lô cũ hiện màn hình lỗi có nút Thử lại.
  const flow = (f: FundingBatchResponse) => <Flow f={f} failed={funding.isError} refresh={(options) => refetch(options)} />
  return funding.data && (funding.data.signFirst || !funding.isError) ? flow(funding.data) : <QueryView query={funding}>{flow}</QueryView>
}

/** Chưa xác minh, hoặc (Lô mới) đã xác minh trước đây nhưng phải xác minh lại một lần để ghi nhận số CCCD. */
function KycStep({ signFirst }: { signFirst: boolean }) {
  return (
    <OpPanel title={STEPS[0].title}>
      {signFirst ? <SignFirstKycNote /> : <OpNote tone="danger">Bạn chưa xác minh danh tính.</OpNote>}
      <div className="op-formfoot">
        <a className="rd-btn rd-btn--primary" href="/investor/profile?tab=verification">
          Xác minh danh tính
        </a>
      </div>
    </OpPanel>
  )
}

function SignFirstKycNote() {
  const kyc = useKycStatus()
  return <OpNote tone="danger">{kyc.data?.needsIdNumber ? 'Cần xác minh lại một lần để góp vốn vào Lô mới.' : 'Bạn chưa xác minh danh tính.'}</OpNote>
}

function Flow({ f, failed, refresh }: {
  f: FundingBatchResponse
  /** Lần hỏi Lô gần nhất bị lỗi. */
  failed: boolean
  refresh: (options?: RefetchOptions) => Promise<{ isError: boolean }>
}) {
  const user = useAuthStore((s) => s.user)
  const contributions = useGet<ContributionResponse[]>('/api/me/contributions')
  const [params] = useSearchParams()
  const signFirst = f.signFirst
  /** Bước người dùng chủ động mở (sang hợp đồng trước khi chuyển khoản, quay lại chuyển khoản, giữ chỗ lại). ?step=contract mở thẳng bước hợp đồng. */
  const [picked, setPicked] = useState<StepKey | null>(
    // Lô mới đang giữ chỗ thì liên kết từ email hay VNPay cũng vào đúng bước theo dữ liệu máy chủ.
    (params.get('step') === 'contract' || params.get('buoc') === 'hop-dong') && !(f.signFirst && f.myActiveReservation) ? 'contract' : null)
  /** Yêu cầu chuyển khoản đang theo dõi trong lần mở trang này. */
  const [paymentId, setPaymentId] = useState<number | null>(null)
  const [paidNow, setPaidNow] = useState(false)
  /** Số tiền vừa rút lại trong lần mở trang này. */
  const [withdrawn, setWithdrawn] = useState<number | null>(null)

  const reservation = f.myActiveReservation
  /** Khoản giữ chỗ đã thấy gần nhất; tự huỷ hoặc rút lại thì quên đi, còn mất theo cách khác là hết hạn hoặc đã được xác nhận. */
  const [held, setHeld] = useState(reservation)
  if (reservation && reservation !== held) setHeld(reservation)
  const [dropped, setDropped] = useState<number | null>(null)
  const forget = () => setDropped(reservation?.contributionId ?? null)
  const until = reservation ? Date.parse(reservation.expiresAt) : null
  const countdown = useCountdown(until)
  const expired = until !== null && countdown.left === 0

  // Tới hạn người nuôi ký (hiện nút rút lại), tới giờ có chỗ trống (amountBlock) hoặc tới giờ tôi được giữ chỗ lại thì hỏi lại máy chủ.
  const retryAt = f.waitUntil ?? f.reserveBlockedUntil
  const due = reservation?.operatorSignDueAt && !reservation.canWithdraw ? Date.parse(reservation.operatorSignDueAt)
    : retryAt ? Date.parse(retryAt) : null
  const dueIn = useCountdown(due)
  const overdue = due !== null && dueIn.left === 0
  const { refetch: refetchMine } = contributions
  const reload = (options?: RefetchOptions) => Promise.all([refresh(options), refetchMine(options)])
  // Một đồng hồ vừa về 0 (hết giờ giữ chỗ, tới hạn ký, tới giờ có chỗ hoặc được giữ chỗ lại): hỏi lại. Đồng hồ máy có thể nhanh hơn máy chủ,
  // nên ở Lô ký trước trả sau còn thấy trạng thái cũ, hoặc lần hỏi Lô vừa rồi bị lỗi, thì vài giây hỏi lại một lần. Lô cũ chỉ hỏi lại một lần.
  // Nhịp hỏi không huỷ lời gọi còn đang chờ: máy chủ trả lời chậm hơn nhịp thì câu trả lời vẫn tới được.
  const timeUp = expired || overdue || failed
  useEffect(() => {
    if (!timeUp) return
    if (!signFirst) {
      void refresh()
      return
    }
    void reload()
    const t = window.setInterval(() => void reload({ cancelRefetch: false }), 4000)
    return () => window.clearInterval(t)
    // chỉ chạy khi đồng hồ vừa về 0 hoặc hết về 0
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [timeUp])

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

  const inBatch = (contributions.data ?? []).filter((c) => c.batchCode === f.batchCode)
  const confirmed = inBatch.filter((c) => c.status === 'Confirmed')
  /** Phần đã góp và đang giữ của tôi ở Lô này, để nói còn được góp bao nhiêu theo trần mỗi người; chưa tải được thì chưa biết. */
  const mine = contributions.data
    ? inBatch.filter((c) => c.status === 'Confirmed' || (c.status === 'Reserved' && Date.parse(c.expiresAt) > Date.now())).reduce((sum, c) => sum + c.amount, 0)
    : null
  const released = reservation || held?.contributionId === dropped ? null : held
  const releasedRow = released ? inBatch.find((c) => c.contributionId === released.contributionId) : undefined
  const releasedConfirmed = releasedRow?.status === 'Confirmed'
  /** Giữ chỗ vừa mất mà danh sách khoản góp còn là bản cũ: chưa biết đã được xác nhận hay hết hạn. */
  const releasing = signFirst && !!released && !releasedConfirmed && (releasedRow ? releasedRow.status === 'Reserved' : contributions.isFetching)
  const releasedId = signFirst ? released?.contributionId : undefined
  useEffect(() => {
    if (releasedId !== undefined) void refetchMine()
  }, [releasedId, refetchMine])
  // Tải lại có thể lỗi: còn chưa biết thì hỏi tiếp, để trang tự ra khỏi trạng thái đang tải.
  useEffect(() => {
    if (!releasing) return
    const t = window.setInterval(() => void refetchMine({ cancelRefetch: false }), 4000)
    return () => window.clearInterval(t)
  }, [releasing, refetchMine])
  const lapsed = signFirst && !!released && !released.paid && !releasedConfirmed && !releasing
  /** Tiền đã chuyển cho khoản không còn được giữ hay xác nhận (đóng Lô mà chưa đủ chữ ký): đang chờ hoàn; hoàn xong máy chủ ghi Refunded. */
  const refunding = !signFirst ? 0 : inBatch
    .filter((c) => c.paid && c.contributionId !== dropped && !['Reserved', 'Confirmed', 'Refunded'].includes(c.status))
    .reduce((sum, c) => sum + c.amount, 0)
  const steps = signFirst ? SIGN_FIRST_STEPS : STEPS
  const verified = f.me.kycVerified
  const ready = verified && f.me.riskAcknowledged
  const hasPayment = !!reservation || paymentId !== null
  /** Tiền của khoản đang giữ chỗ đã về (máy chủ báo, hoặc vừa thấy trong lần mở trang này): chỉ còn chờ chữ ký. */
  const paid = paidNow || !!reservation?.paid
  const allowed: Record<StepKey, boolean> = {
    kyc: false,
    risk: false,
    amount: ready,
    pay: !signFirst && hasPayment,
    contract: !!reservation || confirmed.length > 0 || paidNow,
  }
  const auto: StepKey = reservation
    ? signFirst ? (reservation.investorSigned && !paid ? 'pay' : 'contract') : reservation.paid ? 'contract' : 'pay'
    // Người nuôi vừa ký cho đủ: ở lại bước hợp đồng để thấy kết quả.
    : signFirst && released && (releasedConfirmed || releasing) ? 'contract'
      : !verified ? 'kyc' : !f.me.riskAcknowledged ? 'risk' : 'amount'
  const step = !(signFirst && reservation) && picked && allowed[picked] ? picked : auto
  // Đã ở bước hợp đồng thì giữ ở đó: ký xong khoản góp được xác nhận, giữ chỗ biến mất, nhưng vẫn phải thấy kết quả ký thay vì nhảy về bước số tiền.
  useEffect(() => {
    if (!signFirst && step === 'contract' && picked === null) setPicked('contract')
  }, [signFirst, step, picked])
  const index = steps.findIndex((s) => s.key === step)
  const finished = !reservation && confirmed.length > 0
  const done: Record<StepKey, boolean> = {
    kyc: verified,
    risk: f.me.riskAcknowledged,
    amount: !!reservation || confirmed.length > 0,
    pay: paid || (!reservation && confirmed.length > 0),
    contract: finished || (signFirst && !!reservation?.investorSigned),
  }

  return (
    <>
      <OpHeading
        crumb={<OpBack href={fundingHref(f.batchCode)}><ArrowLeft size={16} /> <LotName code={f.batchCode} /></OpBack>}
        description={`Bước ${index + 1}/${steps.length}: ${steps[index].title}`}
        title={f.title}
        action={reservation && !expired
          ? paid ? <OpBadge tone="ok">Đã nhận tiền</OpBadge> : <OpBadge tone="warn">Giữ chỗ còn {countdown.text}</OpBadge>
          : undefined}
      />
      <ol className="inv-stepper" aria-label="Các bước góp vốn">
        {steps.map((s, i) => {
          // Chỉ bước đứng trước bước đang mở mới có dấu tích: góp thêm khoản mới thì bước 4 và 5 còn để làm.
          // Riêng Lô ký trước trả sau, đã trả tiền thì bước chuyển khoản (bước 5) đã xong dù trang quay về hợp đồng chờ người nuôi ký.
          const state = i === index ? 'now' : done[s.key] && (i < index || (signFirst && s.key === 'pay' && !!reservation)) ? 'done' : 'todo'
          return (
            <li key={s.key} className={`is-${state}`} aria-current={state === 'now' ? 'step' : undefined}>
              <span className="inv-stepper__dot">{state === 'done' ? <Check size={14} /> : i + 1}</span>
              <span className="inv-stepper__label">{s.title}</span>
            </li>
          )
        })}
      </ol>

      {withdrawn !== null && <OpNote tone="ok">Đã ghi nhận hoàn {formatVnd(withdrawn)}. Admin sẽ chuyển khoản hoàn cho bạn.</OpNote>}
      {lapsed && step === 'amount' && <OpNote tone="danger">Đã hết thời gian giữ chỗ.</OpNote>}
      {refunding > 0 && <OpNote tone="info">Khoản {formatVnd(refunding)} bạn đã chuyển đang được hoàn. {f.status === 'Cancelled' ? 'Hệ thống tự hoàn tiền về tài khoản của bạn.' : 'Quản trị viên gửi lệnh hoàn tiền.'}</OpNote>}

      {!signFirst && (step === 'pay' || step === 'contract') && (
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
        {step === 'kyc' && <KycStep signFirst={signFirst} />}
        {step === 'risk' && <RiskStep onAcknowledged={() => { setPicked(null); refresh() }} />}
        {step === 'amount' && (
          <AmountStep
            f={f}
            hasConfirmed={confirmed.length > 0}
            mine={mine}
            onReserved={() => { setPaymentId(null); setPaidNow(false); setWithdrawn(null); setPicked(null) }}
            onContract={() => setPicked('contract')}
          />
        )}
        {step === 'pay' && (
          <PaymentStep
            reservation={reservation}
            paymentId={paymentId}
            onPayment={setPaymentId}
            onExpire={refresh}
            signFirst={signFirst}
            fundingDeadline={f.fundingDeadline}
            onCancelled={forget}
            onPaid={() => { setPaidNow(true); if (!signFirst) setPicked('contract') }}
            onContract={() => setPicked('contract')}
            // Lô mới: bước đang mở suy từ dữ liệu máy chủ, nên tải lại rồi mới bỏ mã cũ.
            onReserveAgain={() => {
              // Tải lại Lô bị lỗi thì giữ mã cũ và nút, để không xin mã cho chỗ có thể đã mất.
              if (signFirst) void reload().then(([batch]) => { if (!batch.isError) setPaymentId(null) })
              else { setPaymentId(null); setPicked('amount') }
            }}
          />
        )}
        {step === 'contract' && (
          <ContractStep
            batchCode={f.batchCode}
            signFirst={signFirst}
            fundingDeadline={f.fundingDeadline}
            pending={releasing}
            reservation={reservation}
            confirmed={confirmed}
            onPay={() => setPicked('pay')}
            onCancelled={forget}
            onWithdrawn={(amount) => { forget(); setWithdrawn(amount) }}
          />
        )}
      </PageTransition>
      {step === 'contract' && finished && <BuyCrabs code={f.batchCode} invested hideWhenClosed laterHref={`/investor/portfolio/${encodeURIComponent(f.batchCode)}`} />}
    </>
  )
}
