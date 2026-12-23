/* /register-operator, /operator/register — Hồ sơ hộ nuôi (UC04):
   Gộp hồ sơ xét duyệt, thông tin đối tác dùng chung (BR-001/003/005/013), giấy tờ ĐKKD, vị trí bản đồ và nhiều ảnh cơ sở vật chất (1–5 ảnh) vào một luồng duy nhất.
   Một form chung: mã số thuế 12 số là Hộ kinh doanh (Household), 10 số là Doanh nghiệp (Company), không bắt chọn loại hình.
   GET/PUT /api/operators/me, POST /api/operators, POST /api/operators/me/submit,
   POST/DELETE /api/operators/me/farm-photos, GET/PUT /api/me/party, GET/POST /api/me/party/documents. */
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import { Camera, Check, FileUp, Send, X } from '../../shared/ui/icons'
import type {
  OperatorFarmPhotoResponse, OperatorProfileRequest, OperatorResponse, PartyDocumentResponse, PartyResponse, PayoutProfileResponse, UpdatePartyRequest,
} from '../../shared/api/api.gen'
import type { ApiProblem } from '../../shared/api/http'
import { compressImage } from '../../shared/lib/compressImage'
import { sameLegalName } from '../../shared/lib/legalNames'
import { normalizeVnBankCode } from '../../shared/lib/vnBanks'
import { householdRegNoError, normalizeHouseholdRegNo } from '../../shared/lib/vnBusinessReg'
import { formatVnPhone, normalizeVnPhone, validateVnPhone } from '../../shared/lib/vnPhone'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  AuthImage, Field, Input, OpBadge, OpBtn, OpConfirm, OpError, OpFlow, OpKv, OpLoading, OpNote, OpPanel, StatusBadge,
  errorMessage, formatDateTime, http, toFormData, toast, useGet,
} from '../../shared/ui/console'
import { BankAccountFields, bankAccountErrors, bankShortName, type BankAccountErrors, type BankAccountValue } from '../accounts/BankAccountFields'
import { ACCOUNT } from '../accounts/PayoutAccountForm'
import { payoutPath, usePayoutProfile } from '../accounts/paymentProfilesApi'
import { refreshSession } from '../auth/authApi'
import PartyVerificationGuide, { type OperatorGuideType } from '../auth/PartyVerificationGuide'
import {
  composeVnAddress, findVnProvince, isVnAddressComplete, parseVnAddress, useVnProvinceDirectory, vnWardLabel, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import { sectionLabels, type OperatorSection } from '../../shared/party/operatorSections'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import type { MapPosition } from '../../shared/party/LocationMap'
import { AddressPinPicker, searchAddressOnEnter } from '../../shared/party/AddressPinPicker'
import PrimaryFarmLocation from './PrimaryFarmLocation'
import { formatFileSize, isPdf, LocalPreview, runUploads, UploadZone } from './RegistrationUploads'
import { httpStatus } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import './operatorRegistration.css'

const MAX_FARM_PHOTOS = 5
const MAX_FILE_BYTES = 5 * 1024 * 1024
/** Cạnh dài tối đa sau khi thu nhỏ: giấy tờ cần nét hơn để đọc chữ. */
const FARM_PHOTO_EDGE = 2000
const CERT_EDGE = 2400
const PARALLEL_UPLOADS = 3
/**
 * Mạng ở trại yếu và máy chủ có lúc chậm: mọi bước gửi hồ sơ được chờ lâu hơn các lời gọi thường (20 giây).
 * Bỏ cuộc sớm thì máy chủ vẫn ghi xong còn trang lại báo lỗi, người dùng tưởng chưa gửi.
 */
const SEND = { timeout: 120_000 }

type LocalOperatorDraft = {
  partyType: OperatorGuideType
  legalName: string
  taxCode: string
  businessRegNo: string
  representative: string
  phone: string
  address: VnAddressValue | null
  farmPin: MapPosition | null
}

function localDraftKey(partyId: number) {
  return `crabshare:operator-reg-draft:${partyId}`
}

function readLocalDraft(partyId: number): LocalOperatorDraft | null {
  try {
    const raw = window.localStorage.getItem(localDraftKey(partyId))
    return raw ? (JSON.parse(raw) as LocalOperatorDraft) : null
  } catch {
    return null
  }
}

function writeLocalDraft(partyId: number, draft: LocalOperatorDraft) {
  try {
    window.localStorage.setItem(localDraftKey(partyId), JSON.stringify(draft))
  } catch {
    // Bỏ qua khi trình duyệt không hỗ trợ hoặc chặn localStorage.
  }
}

function clearLocalDraft(partyId: number) {
  try {
    window.localStorage.removeItem(localDraftKey(partyId))
  } catch {
    // Bỏ qua khi trình duyệt không hỗ trợ hoặc chặn localStorage.
  }
}

type FormErrors = Partial<Record<
  'legalName' | 'taxCode' | 'businessRegNo' | 'representative' | 'phone' | 'province' | 'ward' | 'street' | 'location' | 'businessCert' | 'farmPhoto'
  | keyof BankAccountValue,
  string
>>

const FIELD_IDS = {
  legalName: 'op-reg-legal-name',
  taxCode: 'op-reg-tax-code',
  businessRegNo: 'op-reg-business-reg',
  representative: 'op-reg-representative',
  phone: 'op-reg-phone',
  province: 'op-reg-province',
  ward: 'op-reg-ward',
  street: 'op-reg-street',
  location: 'op-reg-farm-location',
  businessCert: 'op-reg-business-cert',
  farmPhoto: 'op-reg-farm-photo',
  bankCode: 'op-reg-bank-code',
  accountNo: 'op-reg-account-no',
  accountHolderName: 'op-reg-account-holder',
} as const

/** Lỗi máy chủ thuộc về một ô cụ thể thì hiện ngay dưới ô đó. */
const FIELD_OF_ERROR: Record<string, keyof FormErrors> = {
  'operator.business_reg_invalid': 'businessRegNo',
  'operator.business_reg_taken': 'businessRegNo',
  'party.phone_invalid': 'phone',
  'auth.phone_taken': 'phone',
  'payout.account_taken': 'accountNo',
}

const PARTY_TYPE_LABEL: Record<OperatorGuideType, string> = { Household: 'Hộ kinh doanh', Company: 'Doanh nghiệp' }

/** 12 số là CCCD chủ hộ (hộ kinh doanh), 10 số là mã số doanh nghiệp (Luật 108/2025/QH15, Thông tư 90/2026/TT-BTC). */
function partyTypeOfTaxCode(taxCode: string): OperatorGuideType | null {
  const clean = taxCode.trim()
  if (/^[0-9]{12}$/.test(clean)) return 'Household'
  if (/^[0-9]{10}$/.test(clean)) return 'Company'
  return null
}

function taxCodeError(taxCode: string, legalName: string): string | undefined {
  const type = partyTypeOfTaxCode(taxCode)
  if (!type) return 'Nhập 12 số CCCD của chủ hộ, hoặc 10 số mã số thuế của doanh nghiệp.'
  // Hộ kinh doanh trước 2026 có mã số thuế 10 số; để lọt thì hồ sơ bị nhận nhầm thành doanh nghiệp.
  if (type === 'Company' && /^\s*(hộ kinh doanh|hkd)(\s|$)/iu.test(legalName.normalize('NFC')))
    return 'Hộ kinh doanh dùng 12 số CCCD của chủ hộ, không dùng mã số thuế 10 số cũ.'
  return undefined
}

function normalizeOperatorPartyType(partyType: string | null | undefined): OperatorGuideType {
  return partyType === 'Company' ? 'Company' : 'Household'
}

/** API trả giấy tờ cũ trước; tờ đang dùng để xét duyệt là tờ tải lên sau cùng. */
function latestCertificate(documents: PartyDocumentResponse[] | undefined) {
  return documents?.filter((d) => d.docType === 'BusinessRegistration').at(-1) ?? null
}

function apiErrorCode(err: unknown): string | undefined {
  return axios.isAxiosError<ApiProblem>(err) ? err.response?.data?.code : undefined
}

function PartySummaryStrip({
  party,
  showPartyCode,
  showRejectReason,
}: {
  party: PartyResponse
  showPartyCode: boolean
  showRejectReason: boolean
}) {
  if (!showPartyCode && !(showRejectReason && party.rejectReason)) return null
  return (
    <div className="op-party-summary">
      {showPartyCode && (
        <p className="op-reg__party-code">
          Mã đối tác: <span className="op-mono">{party.partyCode}</span>
        </p>
      )}
      {showRejectReason && party.rejectReason && (
        <OpNote tone="danger">Bị từ chối xác minh đối tác: {party.rejectReason}</OpNote>
      )}
    </div>
  )
}

function InvestorRoleConflictBanner() {
  return (
    <div role="alert">
      <OpNote tone="danger">
        <b>Tài khoản Nhà đầu tư không thể đăng ký làm Chủ trại.</b> Theo quy định tách bạch pháp nhân và dòng tiền
        (Thông tư 25/2025/TT-NHNN), tài khoản Nhà đầu tư cá nhân và tài khoản Chủ trại (Hộ kinh doanh / Doanh nghiệp)
        phải là hai tài khoản riêng biệt. Vui lòng{' '}
        <a className="op-link" href="/investor">quay lại Cổng nhà đầu tư</a>{' '}
        hoặc đăng xuất để đăng ký tài khoản riêng cho trại nuôi.
      </OpNote>
    </div>
  )
}

function ApplicationForm({ app, party }: { app: OperatorResponse | null; party: PartyResponse }) {
  const location = useLocation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const userFullName = useAuthStore((s) => s.user?.fullName)
  const [localDraft] = useState<LocalOperatorDraft | null>(() => (!app || app.canEdit ? readLocalDraft(party.partyId) : null))
  const [partyType, setPartyType] = useState<OperatorGuideType>(() => localDraft?.partyType ?? normalizeOperatorPartyType(party.partyType))
  const company = partyType === 'Company'
  const [f, setF] = useState({
    legalName: localDraft?.legalName || app?.legalName || '',
    taxCode: localDraft?.taxCode || app?.taxCode || '',
    businessRegNo: localDraft?.businessRegNo || app?.businessRegNo || '',
    representative: localDraft?.representative || party.representative || userFullName || '',
    phone: localDraft?.phone || party.phone || '',
  })
  const [errors, setErrors] = useState<FormErrors>({})
  // Hồ sơ bị từ chối thì tài khoản ngân hàng vẫn sửa được dù Admin góp ý phần nào.
  const canEditBank = !app || (app.canEdit && app.memberRole === 'Owner')
  const canReadBank = useAuthStore((s) => !!s.user?.roles.includes('OperatorMember'))
  const savedBank = usePayoutProfile(canEditBank && !!app && canReadBank && 'Operator').data?.account ?? null
  // Chỉ giữ phần người dùng vừa gõ; ô chưa động tới lấy theo tài khoản đã lưu. Không ghi số tài khoản vào localStorage.
  const [bankEdits, setBankEdits] = useState<Partial<BankAccountValue>>({})
  const bank: BankAccountValue = {
    bankCode: bankEdits.bankCode ?? normalizeVnBankCode(savedBank?.bankCode),
    accountNo: bankEdits.accountNo ?? savedBank?.accountNo ?? '',
    // Đổi tên pháp lý thì tên chủ tài khoản đổi theo, trừ khi người dùng đã tự gõ.
    accountHolderName: bankEdits.accountHolderName
      ?? (savedBank && sameLegalName(f.legalName, savedBank.accountHolderName) ? savedBank.accountHolderName : f.legalName),
  }
  const bankMatches = sameLegalName(f.legalName, bank.accountHolderName)
  const bankErrors = (): BankAccountErrors => {
    const found = bankAccountErrors(bank)
    if (!found.accountHolderName && !bankMatches) found.accountHolderName = 'Tên chủ tài khoản phải trùng với tên trên giấy chứng nhận đăng ký.'
    return found
  }
  const { provinces, isPending: provincesPending } = useVnProvinceDirectory()
  const [editedAddress, setEditedAddress] = useState<VnAddressValue | null>(() => localDraft?.address ?? null)
  const address = editedAddress ?? parseVnAddress(provinces, app?.farmAddress)
  const farmAddress = editedAddress
    ? [composeVnAddress(address.streetLine, address.wardName), address.provinceName].filter(Boolean).join(', ')
    : app?.farmAddress ?? ''
  const initialPin: MapPosition | null =
    localDraft?.farmPin ?? (
      app?.farmLatitude != null && app?.farmLongitude != null
        ? { latitude: app.farmLatitude, longitude: app.farmLongitude }
        : null
    )
  const [farmPin, setFarmPin] = useState<MapPosition | null>(initialPin)
  const [pendingPhotos, setPendingPhotos] = useState<File[]>([])
  const [businessCertFile, setBusinessCertFile] = useState<File | null>(null)
  const [confirming, setConfirming] = useState(false)
  const [redirecting, setRedirecting] = useState(false)
  const [stepError, setStepError] = useState<string | null>(null)
  const [processing, setProcessing] = useState({ cert: false, photos: false })
  const [uploadProgress, setUploadProgress] = useState<{ done: number; total: number } | null>(null)
  const inFlightRef = useRef(false)
  const canEdit = !app || app.canEdit
  // Hồ sơ bị từ chối: chỉ mở các phần Admin góp ý. Không ghi phần nào thì mở hết.
  const rejectedSections = app?.status === 'Rejected' ? app.rejectedSections ?? [] : []
  const sectionOpen = (key: OperatorSection) => canEdit && (rejectedSections.length === 0 || rejectedSections.includes(key))
  const canEditLegal = sectionOpen('Legal')
  const canEditDocuments = sectionOpen('Documents')
  const canEditLocation = sectionOpen('Location')
  const canUploadFarmPhoto = sectionOpen('Photos') && (!app || app.memberRole === 'Owner')
  // Loại hình đã nhận (partyType) chỉ đổi khi rời ô mã số thuế, để form không nhảy khi mới gõ tới số thứ 10 của CCCD.
  const detectedType = partyTypeOfTaxCode(f.taxCode)
  const submitType = canEditLegal ? detectedType ?? partyType : partyType

  const existingPhotos: OperatorFarmPhotoResponse[] = app?.farmPhotos ?? []
  const legacyOnlyPhoto = Boolean(app?.hasFarmPhoto && existingPhotos.length === 0)
  const savedPhotoCount = existingPhotos.length + (legacyOnlyPhoto ? 1 : 0)
  const totalPhotoCount = savedPhotoCount + pendingPhotos.length

  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    retry: false,
  })
  const existingCert = latestCertificate(documents.data)

  const province = findVnProvince(provinces, address.provinceName)
  const addressReady = editedAddress
    ? isVnAddressComplete(provinces, address)
    : Boolean(app?.farmAddress?.trim()) && !provincesPending
  const mapCenter: MapPosition =
    !editedAddress && initialPin
      ? initialPin
      : { latitude: province?.lat ?? 16.05, longitude: province?.lng ?? 108.2 }

  const deletePhoto = useMutation({
    mutationFn: async (photoId: number) => {
      await http.delete(`/api/operators/me/farm-photos/${photoId}`)
    },
    onSuccess: () => {
      toast('Đã xóa ảnh cơ sở nuôi.')
      void queryClient.invalidateQueries({ queryKey: ['/api/operators/me'] })
    },
    onError: (err) => toast(errorMessage(err)),
  })

  type PersistPayload = {
    partyType: OperatorGuideType
    profile: OperatorProfileRequest
    representative: string
    phone: string
    farmPhotos: File[]
    businessCert: File | null
    bank: BankAccountValue | null
  }

  const persistDraftAsync = async ({ partyType: nextType, profile, representative, phone, farmPhotos, businessCert, bank: bankToSave }: PersistPayload) => {
    setStepError(null)
    const currentParty = queryClient.getQueryData<PartyResponse>(['/api/me/party', undefined]) ?? party
    const currentApp = queryClient.getQueryData<OperatorResponse>(['/api/operators/me', undefined]) ?? app
    const nextRegNo = profile.taxCode.trim() || null
    const nextRep = representative.trim() || userFullName?.trim() || profile.legalName
    const nextPhone = normalizeVnPhone(phone) ?? (phone.trim() || null)

    const partyChanged = canEditLegal && (
      nextType !== currentParty.partyType ||
      profile.legalName !== currentParty.legalName ||
      nextRegNo !== (currentParty.registrationNo ?? null) ||
      nextRep !== (currentParty.representative ?? null) ||
      nextPhone !== (currentParty.phone ?? null)
    )

    if (partyChanged) {
      const updatedParty = (await http.put<PartyResponse>('/api/me/party', {
        legalName: profile.legalName,
        partyType: nextType,
        registrationNo: nextRegNo,
        representative: nextRep,
        phone: nextPhone,
      } satisfies UpdatePartyRequest, SEND)).data
      queryClient.setQueryData(['/api/me/party', undefined], updatedParty)
    }

    const operatorChanged =
      !currentApp ||
      nextType !== currentParty.partyType ||
      profile.legalName !== currentApp.legalName ||
      profile.taxCode !== currentApp.taxCode ||
      (profile.businessRegNo ?? null) !== (currentApp.businessRegNo ?? null) ||
      profile.farmAddress !== currentApp.farmAddress ||
      (profile.farmLatitude ?? null) !== (currentApp.farmLatitude ?? null) ||
      (profile.farmLongitude ?? null) !== (currentApp.farmLongitude ?? null)

    const saved = !currentApp
      ? await http.post<OperatorResponse>('/api/operators', profile, SEND).then((r) => r.data, async (err) => {
          // Lần gửi trước đã tạo hồ sơ nhưng mất phản hồi: ghi tiếp vào hồ sơ đó thay vì báo lỗi trùng.
          if (apiErrorCode(err) !== 'operator.already_member') throw err
          return (await http.put<OperatorResponse>('/api/operators/me', profile, SEND)).data
        })
      : operatorChanged
        ? (await http.put<OperatorResponse>('/api/operators/me', profile, SEND)).data
        : currentApp

    // Quyền tải tệp được kiểm tra theo CSDL, không theo JWT, nên làm mới phiên cùng lúc với tải tệp.
    const sessionRefreshed = !currentApp || !useAuthStore.getState().user?.roles.includes('OperatorMember')
      ? refreshSession().catch(() => {})
      : undefined
    queryClient.setQueryData(['/api/operators/me', undefined], saved)

    const total = farmPhotos.length + (businessCert ? 1 : 0)
    if (total > 0) setUploadProgress({ done: 0, total })
    const failed: string[] = []
    const upload = async (path: string, form: FormData, field: 'businessCert' | 'farmPhoto', name: string, onDone: () => void) => {
      try {
        await http.post(path, form, SEND)
        onDone()
        setUploadProgress((prev) => prev && { ...prev, done: prev.done + 1 })
      } catch (err) {
        const msg = `${name}: ${errorMessage(err)}`
        failed.push(msg)
        setErrors((prev) => ({ ...prev, [field]: msg }))
        throw err
      }
    }
    // Lưu tài khoản ngân hàng cần quyền người nuôi trong phiên, nên chờ phiên mới; các tệp tải song song không phải chờ.
    const saveBank = async (account: BankAccountValue) => {
      const fail = (msg: string, field?: keyof BankAccountValue, cause: unknown = new Error(msg)): never => {
        failed.push(`Tài khoản ngân hàng: ${msg}`)
        if (field) setErrors((prev) => ({ ...prev, [field]: msg }))
        throw cause
      }
      await sessionRefreshed
      if (!useAuthStore.getState().hasRole('OperatorMember')) fail('Chưa làm mới được phiên đăng nhập. Hồ sơ đã lưu, bấm lại để lưu tiếp.')
      const profileSaved = await http.put<PayoutProfileResponse>(`${payoutPath}?ownerType=Operator`, account, SEND)
        .then((r) => r.data, (err) => fail(errorMessage(err), 'accountNo', err))
      queryClient.setQueryData([payoutPath, { ownerType: 'Operator' }], profileSaved)
      if (profileSaved.account?.nameMatchStatus !== 'Matched') fail('Tên chủ tài khoản chưa khớp tên trên giấy chứng nhận đăng ký.', 'accountHolderName')
      setBankEdits({})
    }
    // Tệp nào lên được thì bỏ khỏi danh sách chờ, nên gửi lại chỉ tải đúng tệp lỗi.
    const uploadErrors = await runUploads([
      ...(bankToSave ? [() => saveBank(bankToSave)] : []),
      ...(businessCert
        ? [() => upload('/api/me/party/documents', toFormData({ DocType: 'BusinessRegistration', Note: '', File: businessCert }),
            'businessCert', 'Giấy chứng nhận đăng ký kinh doanh', () => setBusinessCertFile(null))]
        : []),
      ...farmPhotos.map((file) => () => upload('/api/operators/me/farm-photos', toFormData({ File: file }),
        'farmPhoto', `Ảnh dàn nuôi "${file.name}"`, () => setPendingPhotos((prev) => prev.filter((item) => item !== file)))),
    ], PARALLEL_UPLOADS)
    setUploadProgress(null)
    await sessionRefreshed
    if (uploadErrors.length > 0) {
      setStepError(failed.join(' '))
      throw uploadErrors[0]
    }

    return saved
  }

  const showFieldError = (err: unknown) => {
    const field = FIELD_OF_ERROR[apiErrorCode(err) ?? '']
    if (field) setErrors((prev) => ({ ...prev, [field]: errorMessage(err) }))
  }

  const save = useMutation<OperatorResponse, unknown, PersistPayload>({
    retry: false,
    onError: showFieldError,
    mutationFn: persistDraftAsync,
    onSuccess: (_saved, { farmPhotos, businessCert }) => {
      if (farmPhotos.length > 0) setPendingPhotos([])
      if (businessCert) setBusinessCertFile(null)
      clearLocalDraft(party.partyId)
      toast('Đã lưu hồ sơ nháp.')
    },
    onSettled: () => {
      inFlightRef.current = false
      void queryClient.invalidateQueries()
    },
  })

  const submitApplication = useMutation<OperatorResponse, unknown, PersistPayload>({
    retry: false,
    mutationFn: async (payload) => {
      await persistDraftAsync(payload)
      const submitted = await http.post<OperatorResponse>('/api/operators/me/submit', undefined, SEND).then((r) => r.data, async (err) => {
        // Mất phản hồi không có nghĩa là chưa gửi: hỏi lại máy chủ, đã nhận hồ sơ thì coi là gửi xong.
        const latest = await http.get<OperatorResponse>('/api/operators/me').then((r) => r.data, () => null)
        if (latest?.status !== 'Submitted') throw err
        return latest
      })
      if (!useAuthStore.getState().user?.roles.includes('OperatorMember')) {
        await refreshSession().catch(() => {})
      }
      return submitted
    },
    onSuccess: (submitted, { farmPhotos, businessCert }) => {
      if (farmPhotos.length > 0) setPendingPhotos([])
      if (businessCert) setBusinessCertFile(null)
      clearLocalDraft(party.partyId)
      // Phiên chưa có quyền người nuôi (làm mới phiên bị lỗi) thì /operator đẩy về trang chủ: ở lại để thấy hồ sơ đã gửi.
      const goingToPortal = location.pathname === '/register-operator' && useAuthStore.getState().hasRole('OperatorMember')
      if (goingToPortal) setRedirecting(true)
      setConfirming(false)
      queryClient.setQueryData(['/api/operators/me', undefined], submitted)
      toast('Đã gửi hồ sơ xét duyệt.')
      if (goingToPortal) {
        navigate('/operator', { replace: true })
      }
    },
    onError: (err) => {
      inFlightRef.current = false
      showFieldError(err)
    },
    onSettled: (_data, error) => {
      if (error || location.pathname !== '/register-operator') {
        inFlightRef.current = false
      }
      void queryClient.invalidateQueries()
    },
  })

  const phoneError = (val: string) => validateVnPhone(val, 'Vui lòng nhập số điện thoại liên hệ.')

  const scrollToField = (id: string) => {
    const el = document.getElementById(id)
    if (!el) return
    const reduced = typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
    el.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'center' })
    el.focus({ preventScroll: true })
  }

  const validateAll = (intent: 'draft' | 'submit'): { valid: boolean; firstErrorId?: string } => {
    const next: FormErrors = {}
    if (!f.legalName.trim()) next.legalName = 'Vui lòng nhập tên trên giấy chứng nhận đăng ký.'
    const taxErr = taxCodeError(f.taxCode, f.legalName)
    if (taxErr) next.taxCode = taxErr
    else setPartyType(submitType)
    if (submitType === 'Household') next.businessRegNo = householdRegNoError(f.businessRegNo, f.taxCode)
    if (!f.representative.trim()) {
      next.representative = 'Vui lòng nhập họ tên người đại diện.'
    }
    const pErr = phoneError(f.phone)
    if (pErr) next.phone = pErr

    const matchedProvince = findVnProvince(provinces, address.provinceName)
    if (canEditLocation && (editedAddress || !farmAddress.trim())) {
      if (!matchedProvince) {
        next.province = 'Vui lòng chọn Tỉnh / Thành phố.'
      } else if (!matchedProvince.wards.includes(address.wardName)) {
        next.ward = `Vui lòng chọn ${vnWardLabel(matchedProvince)}.`
      }
      if (!address.streetLine.trim()) {
        next.street = 'Vui lòng nhập địa chỉ cơ sở nuôi.'
      }
    }
    if (!next.street && farmAddress.length > 300) {
      next.street = 'Địa chỉ cơ sở nuôi tối đa 300 ký tự.'
    }
    if (intent === 'submit') {
      if (!farmPin) {
        next.location = 'Vui lòng xác nhận ghim vị trí cơ sở nuôi trên bản đồ trước khi gửi xét duyệt.'
      }
      if (!existingCert && !businessCertFile) {
        next.businessCert = 'Vui lòng tải Giấy chứng nhận đăng ký kinh doanh trước khi gửi xét duyệt.'
      }
      if (totalPhotoCount === 0) {
        next.farmPhoto = 'Vui lòng tải ít nhất 1 ảnh dàn nuôi và hộp có số trước khi gửi xét duyệt.'
      }
    }

    // Lưu nháp chưa cần tài khoản ngân hàng, nhưng đã gõ dở thì phải đúng, nếu không số vừa gõ sẽ mất.
    if (canEditBank && (intent === 'submit' || bank.bankCode || bank.accountNo)) Object.assign(next, bankErrors())

    if (!canEditLegal) for (const key of ['legalName', 'taxCode', 'businessRegNo', 'representative', 'phone'] as const) delete next[key]
    setErrors(next)
    const order: (keyof FormErrors)[] = [
      'legalName', 'taxCode', 'businessRegNo', 'representative', 'phone', 'province', 'ward', 'street', 'location', 'businessCert', 'farmPhoto',
      'bankCode', 'accountNo', 'accountHolderName',
    ]
    const firstKey = order.find((k) => next[k])
    return { valid: !firstKey, firstErrorId: firstKey ? FIELD_IDS[firstKey] : undefined }
  }

  const buildProfile = (): OperatorProfileRequest => {
    const cleanTax = f.taxCode.trim()
    const legal = app && !canEditLegal
      ? { partyType: normalizeOperatorPartyType(party.partyType), legalName: app.legalName, taxCode: app.taxCode, businessRegNo: app.businessRegNo }
      : { partyType: submitType, legalName: f.legalName.trim(), taxCode: cleanTax, businessRegNo: submitType === 'Company' ? cleanTax : normalizeHouseholdRegNo(f.businessRegNo) }
    const place = app && !canEditLocation
      ? { farmAddress: app.farmAddress, farmLatitude: app.farmLatitude, farmLongitude: app.farmLongitude }
      : {
          farmAddress: farmAddress.trim(),
          farmLatitude: farmPin ? Number(farmPin.latitude.toFixed(6)) : null,
          farmLongitude: farmPin ? Number(farmPin.longitude.toFixed(6)) : null,
        }
    return { ...legal, ...place }
  }

  const currentPayload = (): PersistPayload => ({
    partyType: submitType,
    profile: buildProfile(),
    representative: f.representative,
    phone: f.phone,
    farmPhotos: pendingPhotos,
    businessCert: businessCertFile,
    bank: canEditBank && bank.bankCode && bank.accountNo && (
      savedBank?.nameMatchStatus !== 'Matched' || normalizeVnBankCode(savedBank.bankCode) !== bank.bankCode ||
      savedBank.accountNo !== bank.accountNo || savedBank.accountHolderName !== bank.accountHolderName.trim()
    ) ? { ...bank, accountHolderName: bank.accountHolderName.trim() } : null,
  })

  const submitting = submitApplication.isPending || redirecting
  const busy = save.isPending || submitting || deletePhoto.isPending
  const processingAny = processing.cert || processing.photos

  const handleSaveDraft = () => {
    if (!canEdit || busy || processingAny || inFlightRef.current) return
    const { valid, firstErrorId } = validateAll('draft')
    if (!valid) {
      writeLocalDraft(party.partyId, {
        partyType: taxCodeError(f.taxCode, f.legalName) ? partyType : submitType,
        legalName: f.legalName,
        taxCode: f.taxCode,
        businessRegNo: f.businessRegNo,
        representative: f.representative,
        phone: f.phone,
        address: editedAddress,
        farmPin,
      })
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    inFlightRef.current = true
    save.mutate(currentPayload())
  }

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!canEdit || busy || processingAny || inFlightRef.current) return
    const { valid, firstErrorId } = validateAll('submit')
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    submitApplication.reset()
    setStepError(null)
    setConfirming(true)
  }

  const handleConfirmSubmit = () => {
    if (!canEdit || busy || inFlightRef.current) return
    inFlightRef.current = true
    submitApplication.mutate(currentPayload())
  }

  const addFarmPhotos = async (files: File[]) => {
    const remaining = MAX_FARM_PHOTOS - totalPhotoCount
    if (files.length > remaining) toast(`Chỉ thêm được tối đa ${MAX_FARM_PHOTOS} ảnh cơ sở nuôi.`)
    if (remaining <= 0) return
    setProcessing((prev) => ({ ...prev, photos: true }))
    setErrors((prev) => ({ ...prev, farmPhoto: undefined }))
    const oversized: string[] = []
    // Lần lượt từng ảnh, xong tấm nào hiện tấm đó: giải mã nhiều ảnh 12 MP cùng lúc dễ làm điện thoại yếu hết bộ nhớ.
    for (const file of files.slice(0, remaining)) {
      const ready = await compressImage(file, FARM_PHOTO_EDGE)
      if (ready.size > MAX_FILE_BYTES) oversized.push(ready.name)
      else setPendingPhotos((prev) => [...prev, ready])
    }
    if (oversized.length > 0) setErrors((prev) => ({ ...prev, farmPhoto: `Ảnh vượt quá 5 MB: ${oversized.join(', ')}.` }))
    setProcessing((prev) => ({ ...prev, photos: false }))
  }

  const pickBusinessCert = async ([selected]: File[]) => {
    setProcessing((prev) => ({ ...prev, cert: true }))
    const ready = isPdf(selected)
      ? selected.type === 'application/pdf' ? selected : new File([selected], selected.name, { type: 'application/pdf' })
      : await compressImage(selected, CERT_EDGE, 0.88)
    const tooBig = ready.size > MAX_FILE_BYTES
    if (!tooBig) setBusinessCertFile(ready)
    setErrors((prev) => ({ ...prev, businessCert: tooBig ? `Tệp "${ready.name}" vượt quá 5 MB.` : undefined }))
    setProcessing((prev) => ({ ...prev, cert: false }))
  }

  const certUpload = {
    id: FIELD_IDS.businessCert,
    accept: 'image/jpeg,image/png,image/webp,application/pdf,.jpg,.jpeg,.png,.webp,.pdf',
    disabled: busy,
    processing: processing.cert,
    invalid: Boolean(errors.businessCert),
    describedBy: 'op-reg-business-cert-description',
    onFiles: (files: File[]) => void pickBusinessCert(files),
  }

  const mutationError = save.isError ? save.error : submitApplication.isError ? submitApplication.error : null
  const errorCode = apiErrorCode(mutationError)
  // Nút Lưu nháp, Gửi hồ sơ dính ở đáy màn hình nên có thể bấm khi khung báo lỗi cuối form đang nằm ngoài tầm nhìn.
  const errorRef = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (mutationError != null) errorRef.current?.scrollIntoView({ block: 'center' })
  }, [mutationError])
  const isRoleConflict = errorCode === 'operator.investor_role_conflict' || errorCode === 'party.investor_must_be_individual'

  return (
    <>
      <form
        className="op-form op-reg__form"
        onSubmit={handleSubmit}
        noValidate
        onKeyDown={searchAddressOnEnter}
      >
        <div className="op-reg__row">
          <Field
            className="op-reg__wide"
            label="Tên hộ kinh doanh / doanh nghiệp"
            required
            htmlFor={FIELD_IDS.legalName}
            error={errors.legalName ? <span role="alert">{errors.legalName}</span> : undefined}
            hint={canEdit
              ? 'Nhập đúng như trên giấy chứng nhận đăng ký.'
              : undefined}
            descriptionId="op-reg-legal-name-description"
          >
            <Input
              id={FIELD_IDS.legalName}
              value={f.legalName}
              placeholder="Ví dụ: Hộ kinh doanh Trại cua Năm Căn"
              aria-invalid={Boolean(errors.legalName) || undefined}
              aria-describedby={errors.legalName || canEdit ? 'op-reg-legal-name-description' : undefined}
              maxLength={200}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, legalName: val }))
                if (errors.legalName && val.trim()) setErrors((prev) => ({ ...prev, legalName: undefined }))
              }}
            />
          </Field>

          <Field
            label="Mã số thuế hoặc số CCCD chủ hộ"
            required
            htmlFor={FIELD_IDS.taxCode}
            error={errors.taxCode ? <span role="alert">{errors.taxCode}</span> : undefined}
            hint={detectedType && detectedType === partyType ? (
              <>
                <span className="op-reg__type"><Check size={14} aria-hidden="true" />Loại hình: {PARTY_TYPE_LABEL[partyType]}</span>
                {company && 'Nếu bạn là hộ kinh doanh, hãy nhập 12 số CCCD của chủ hộ.'}
              </>
            ) : 'Hộ kinh doanh nhập 12 số CCCD của chủ hộ. Doanh nghiệp nhập 10 số mã số thuế.'}
            descriptionId="op-reg-tax-code-description"
          >
            <Input
              id={FIELD_IDS.taxCode}
              value={f.taxCode}
              placeholder="Ví dụ: 096182000103"
              aria-invalid={Boolean(errors.taxCode) || undefined}
              aria-describedby="op-reg-tax-code-description"
              maxLength={12}
              inputMode="numeric"
              disabled={!canEditLegal}
              onChange={(e) => {
                const digitsOnly = e.target.value.replace(/\D/g, '').slice(0, 12)
                setF((old) => ({ ...old, taxCode: digitsOnly }))
                if (partyTypeOfTaxCode(digitsOnly) === 'Household') setPartyType('Household')
                if (errors.taxCode && !taxCodeError(digitsOnly, f.legalName)) {
                  setErrors((prev) => ({ ...prev, taxCode: undefined }))
                }
              }}
              onBlur={() => {
                if (!canEdit) return
                const err = taxCodeError(f.taxCode, f.legalName)
                if (!err) setPartyType(submitType)
                setErrors((prev) => ({
                  ...prev,
                  taxCode: err,
                  // Số giấy 12 chữ số phải trùng số CCCD, nên đổi CCCD thì xét lại.
                  businessRegNo: submitType === 'Household' && f.businessRegNo.trim() ? householdRegNoError(f.businessRegNo, f.taxCode) : undefined,
                }))
              }}
            />
          </Field>

          <Field
            label="Số giấy chứng nhận đăng ký kinh doanh"
            required
            htmlFor={FIELD_IDS.businessRegNo}
            error={errors.businessRegNo ? <span role="alert">{errors.businessRegNo}</span> : undefined}
            hint={company ? 'Doanh nghiệp dùng chung mã số thuế, không cần nhập lại.' : 'Số ghi ở đầu giấy chứng nhận. Admin đối chiếu với dữ liệu Thuế khi duyệt.'}
            descriptionId="op-reg-business-reg-description"
          >
            <Input
              id={FIELD_IDS.businessRegNo}
              value={company ? f.taxCode : f.businessRegNo}
              placeholder="Ví dụ: 61A8000214"
              aria-invalid={Boolean(errors.businessRegNo) || undefined}
              aria-describedby="op-reg-business-reg-description"
              maxLength={30}
              readOnly={company}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, businessRegNo: val }))
                if (errors.businessRegNo && !householdRegNoError(val, f.taxCode)) setErrors((prev) => ({ ...prev, businessRegNo: undefined }))
              }}
              onBlur={() => {
                if (company || !f.businessRegNo.trim()) return
                setF((old) => ({ ...old, businessRegNo: normalizeHouseholdRegNo(old.businessRegNo) }))
                setErrors((prev) => ({ ...prev, businessRegNo: householdRegNoError(f.businessRegNo, f.taxCode) }))
              }}
            />
          </Field>
          <Field
            label="Chủ hộ / Người đại diện"
            required
            htmlFor={FIELD_IDS.representative}
            error={errors.representative ? <span role="alert">{errors.representative}</span> : undefined}
            descriptionId="op-reg-representative-description"
          >
            <Input
              id={FIELD_IDS.representative}
              value={f.representative}
              aria-invalid={Boolean(errors.representative) || undefined}
              aria-describedby={errors.representative ? 'op-reg-representative-description' : undefined}
              maxLength={150}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, representative: val }))
                if (errors.representative && val.trim()) setErrors((prev) => ({ ...prev, representative: undefined }))
              }}
            />
          </Field>

          <Field
            label="Số điện thoại liên hệ"
            required
            htmlFor={FIELD_IDS.phone}
            error={errors.phone ? <span role="alert">{errors.phone}</span> : undefined}
            hint="Admin gọi số này khi xét duyệt hồ sơ."
            descriptionId="op-reg-phone-description"
          >
            <Input
              id={FIELD_IDS.phone}
              type="tel"
              inputMode="tel"
              required
              value={f.phone}
              aria-invalid={Boolean(errors.phone) || undefined}
              aria-describedby="op-reg-phone-description"
              maxLength={15}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, phone: val }))
                if (errors.phone && !phoneError(val)) setErrors((prev) => ({ ...prev, phone: undefined }))
              }}
              onBlur={() => {
                if (!f.phone.trim()) return
                setF((old) => ({ ...old, phone: formatVnPhone(old.phone) }))
                setErrors((prev) => ({ ...prev, phone: phoneError(f.phone) }))
              }}
            />
          </Field>
        </div>

        {canEditLocation ? (
          <>
            <div className="op-reg__row">
              <VnAddressPicker
                searchable
                value={address}
                onChange={(next) => {
                  setEditedAddress(next)
                  setFarmPin(null)
                  setErrors((prev) => ({
                    ...prev,
                    province: next.provinceName ? undefined : prev.province,
                    ward: next.wardName ? undefined : prev.ward,
                    street: next.streetLine.trim() ? undefined : prev.street,
                    location: undefined,
                  }))
                }}
                provinces={provinces}
                streetLabel="Địa chỉ cơ sở nuôi"
                streetPlaceholder="Ví dụ: Số 12, Ấp Kinh Tắc"
                errors={{ province: errors.province, ward: errors.ward, street: errors.street }}
                ids={{ province: FIELD_IDS.province, ward: FIELD_IDS.ward, street: FIELD_IDS.street }}
              />
            </div>
            {addressReady && (
              <AddressPinPicker
                kind="farm"
                key={farmAddress}
                id={FIELD_IDS.location}
                streetLine={address.streetLine}
                locality={[address.wardName, address.provinceName].filter(Boolean).join(', ')}
                center={mapCenter}
                initialZoom={!editedAddress && initialPin ? 16 : province ? 10 : 6}
                position={farmPin}
                disabled={busy}
                error={errors.location}
                onSelect={(pt) => {
                  setFarmPin(pt)
                  if (pt) setErrors((prev) => ({ ...prev, location: undefined }))
                }}
              />
            )}
          </>
        ) : (
          <Field label="Địa chỉ cơ sở nuôi" htmlFor="op-reg-readonly-address">
            <Input id="op-reg-readonly-address" value={farmAddress} readOnly />
          </Field>
        )}

        <div className="op-reg__files">
          <PartyVerificationGuide type={partyType} />

          <Field
            label="Giấy chứng nhận đăng ký kinh doanh"
            required
            htmlFor={FIELD_IDS.businessCert}
            error={errors.businessCert ? <span role="alert">{errors.businessCert}</span> : undefined}
            hint="Ảnh JPG, PNG, WebP hoặc PDF tối đa 5 MB. Ảnh lớn được tự thu nhỏ khi chọn."
            descriptionId="op-reg-business-cert-description"
          >
            {businessCertFile ? (
              <div className="op-reg__doc">
                <LocalPreview file={businessCertFile} alt="Giấy chứng nhận đã chọn" />
                <div className="op-reg__doc-bar">
                  <span className="op-reg__doc-name"><b>{businessCertFile.name}</b><small>{formatFileSize(businessCertFile.size)} · chưa tải lên</small></span>
                  <UploadZone {...certUpload} variant="button" icon={<FileUp size={16} aria-hidden="true" />} title="Thay tệp" />
                  <OpBtn type="button" sm variant="ghost" disabled={busy} aria-label="Bỏ giấy chứng nhận đã chọn" onClick={() => setBusinessCertFile(null)}>
                    <X size={16} aria-hidden="true" /> Bỏ
                  </OpBtn>
                </div>
              </div>
            ) : existingCert ? (
              <div className="op-reg__doc">
                <PartyDocumentFile document={existingCert} path={`/api/me/party/documents/${existingCert.documentId}/file`} />
                <div className="op-reg__doc-bar">
                  <span className="op-reg__doc-name"><b>Đã tải lên</b><small>{formatDateTime(existingCert.uploadedAt)}</small></span>
                  {canEditDocuments && <UploadZone {...certUpload} variant="button" icon={<FileUp size={16} aria-hidden="true" />} title="Thay tệp" />}
                </div>
              </div>
            ) : canEditDocuments ? (
              <div>
                <UploadZone {...certUpload} icon={<FileUp size={26} aria-hidden="true" />} title="Chọn ảnh hoặc PDF" note="Chụp đủ bốn góc giấy" />
              </div>
            ) : null}
          </Field>

          <Field
            label={`Ảnh dàn nuôi và hộp có số (${totalPhotoCount}/${MAX_FARM_PHOTOS})`}
            required
            htmlFor={FIELD_IDS.farmPhoto}
            error={errors.farmPhoto ? <span role="alert">{errors.farmPhoto}</span> : undefined}
            hint="Nên có một ảnh toàn cảnh dàn nuôi và một ảnh chụp gần số trên hộp. Ảnh JPG, PNG hoặc WebP."
            descriptionId="op-reg-farm-photo-description"
          >
            <div className={totalPhotoCount > 0 ? 'op-photo-grid' : undefined}>
              {legacyOnlyPhoto && (
                <div className="op-photo-grid__item">
                  <AuthImage path="/api/operators/me/farm-photo" alt="Ảnh cơ sở nuôi đã gửi" />
                </div>
              )}
              {existingPhotos.map((photo, index) => (
                <div key={photo.photoId} className="op-photo-grid__item">
                  <AuthImage path={`/api/operators/me/farm-photos/${photo.photoId}`} alt={`Ảnh cơ sở nuôi ${index + 1}`} />
                  {canUploadFarmPhoto && (
                    <button
                      type="button"
                      className="op-photo-grid__remove"
                      aria-label={`Xóa ảnh ${index + 1}`}
                      disabled={busy}
                      onClick={() => deletePhoto.mutate(photo.photoId)}
                    >
                      <X size={16} aria-hidden="true" />
                    </button>
                  )}
                </div>
              ))}
              {pendingPhotos.map((file, index) => (
                <div key={`${file.name}-${file.size}-${index}`} className="op-photo-grid__item">
                  <LocalPreview file={file} alt={`Ảnh cơ sở nuôi chờ lưu ${index + 1}`} />
                  <span className="op-photo-grid__tag">Chờ lưu</span>
                  <button
                    type="button"
                    className="op-photo-grid__remove"
                    aria-label={`Bỏ ảnh ${file.name}`}
                    disabled={busy}
                    onClick={() => setPendingPhotos((prev) => prev.filter((item) => item !== file))}
                  >
                    <X size={16} aria-hidden="true" />
                  </button>
                </div>
              ))}
              {canUploadFarmPhoto && totalPhotoCount < MAX_FARM_PHOTOS && (
                <UploadZone
                  id={FIELD_IDS.farmPhoto}
                  variant={totalPhotoCount > 0 ? 'tile' : 'zone'}
                  icon={<Camera size={26} aria-hidden="true" />}
                  title={totalPhotoCount > 0 ? 'Thêm ảnh' : 'Chụp hoặc chọn ảnh'}
                  note={totalPhotoCount > 0 ? undefined : `Từ 1 đến ${MAX_FARM_PHOTOS} ảnh, chọn nhiều ảnh cùng lúc được`}
                  accept="image/jpeg,image/png,image/webp"
                  multiple
                  disabled={busy}
                  processing={processing.photos}
                  invalid={Boolean(errors.farmPhoto)}
                  describedBy="op-reg-farm-photo-description"
                  onFiles={(files) => void addFarmPhotos(files)}
                />
              )}
            </div>
          </Field>
        </div>

        {canEditBank && (
          <section className="op-reg__bank" aria-labelledby="op-reg-bank-title">
            <div>
              <h3 id="op-reg-bank-title">Tài khoản nhận giải ngân</h3>
              <p>Tiền giải ngân và quyết toán chuyển về tài khoản này. Tài khoản bắt đầu nhận tiền sau khi hồ sơ được duyệt.</p>
            </div>
            <BankAccountFields
              ids={FIELD_IDS}
              value={bank}
              errors={errors}
              badge={!f.legalName.trim() ? undefined : bankMatches ? ['Tên khớp giấy chứng nhận', 'ok'] : ['Tên chưa khớp', 'danger']}
              holderHint="Trùng tên trên giấy chứng nhận đăng ký, không dùng tên cá nhân khác (Thông tư 25/2025/TT-NHNN)."
              disabled={busy}
              onChange={(patch) => {
                setBankEdits((old) => ({ ...old, ...patch }))
                setErrors((prev) => ({ ...prev, ...Object.fromEntries(Object.keys(patch).map((key) => [key, undefined])) }))
              }}
              onBlur={(field) => { if (bankEdits[field]) setErrors((prev) => ({ ...prev, [field]: bankErrors()[field] })) }}
            />
          </section>
        )}

        <OpNote tone="info">
          Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau khi được duyệt và gửi ảnh xác minh cho từng cơ sở.
        </OpNote>

        {mutationError != null && (
          <div ref={errorRef}>
            {isRoleConflict ? (
              <InvestorRoleConflictBanner />
            ) : (
              <div role="alert">
                <OpNote tone="danger">{stepError ?? errorMessage(mutationError)}</OpNote>
              </div>
            )}
          </div>
        )}

        {canEdit && (
          <div className="op-formfoot">
            {processingAny && <span className="op-inline op-field__hint" role="status"><span className="op-spin op-spin--btn" aria-hidden="true" /> Đang xử lý ảnh…</span>}
            <OpBtn type="button" variant="ghost" disabled={busy || processingAny} onClick={handleSaveDraft}>
              {save.isPending ? (
                <><span className="op-spin op-spin--btn" aria-hidden="true" /> Đang lưu…</>
              ) : (
                'Lưu nháp'
              )}
            </OpBtn>
            <OpBtn type="submit" variant="primary" disabled={busy || processingAny}>
              {submitting ? (
                <><span className="op-spin op-spin--btn" aria-hidden="true" /> Đang gửi hồ sơ…</>
              ) : (
                <><Send size={16} /> {app?.status === 'Rejected' ? 'Gửi lại hồ sơ' : 'Gửi hồ sơ xét duyệt'}</>
              )}
            </OpBtn>
          </div>
        )}
      </form>
      {/* OpConfirm tự render <form>, phải đặt ngoài <form> của ApplicationForm để tránh nested form. */}
      {confirming && (
        <OpConfirm
          title="Gửi hồ sơ xét duyệt"
          sub={f.legalName.trim() || app?.legalName || ''}
          confirmLabel="Gửi"
          pending={submitApplication.isPending}
          error={stepError ? undefined : submitApplication.error}
          onConfirm={handleConfirmSubmit}
          onClose={() => { if (!submitApplication.isPending) setConfirming(false) }}
        >
          <p>Loại hình: <b>{PARTY_TYPE_LABEL[submitType]}</b></p>
          <p className="rd-muted">
            Hồ sơ khoá lại cho tới khi Admin có kết quả. Sau khi gửi, bạn sẽ được chuyển vào Cổng người nuôi để theo dõi tiến trình xét duyệt.
          </p>
          {submitApplication.isPending && (
            <OpNote tone="info">
              <span className="op-inline" role="status" aria-live="polite">
                <span className="op-spin op-spin--btn" aria-hidden="true" />
                <span>{uploadProgress ? `Đang tải tệp lên (${uploadProgress.done}/${uploadProgress.total})…` : 'Đang gửi hồ sơ xét duyệt…'}</span>
              </span>
            </OpNote>
          )}
          {stepError && <OpNote tone="danger">{stepError}</OpNote>}
        </OpConfirm>
      )}
    </>
  )
}

function OperatorReadOnlyDossier({ app, party }: { app: OperatorResponse; party: PartyResponse }) {
  const company = party.partyType === 'Company'
  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    retry: false,
  })
  const cert = latestCertificate(documents.data)
  const account = usePayoutProfile(app.memberRole === 'Owner' && 'Operator').data?.account
  const photos = app.farmPhotos ?? []
  const legacyOnlyPhoto = Boolean(app.hasFarmPhoto && photos.length === 0)
  const photoCount = photos.length + (legacyOnlyPhoto ? 1 : 0)
  const hasCoords = app.farmLatitude != null && app.farmLongitude != null

  return (
    <div className="op-stack">
      {app.status === 'Submitted' && (
        <OpFlow
          steps={[
            {
              title: 'Đã nộp hồ sơ pháp lý & minh chứng cơ sở nuôi',
              sub: app.submittedAt ? `Gửi lúc ${formatDateTime(app.submittedAt)}` : 'Thông tin đã khoá để đối chiếu',
              state: 'done',
            },
            {
              title: 'Quản trị viên thẩm định hồ sơ',
              sub: 'Đối chiếu giấy chứng nhận ĐKKD, vị trí bản đồ và ảnh dàn hộp có số. Trang tự động cập nhật khi có kết quả.',
              state: 'now',
            },
            {
              title: 'Mở khoá vận hành: Đánh số hộp & Tạo Lô P',
              sub: 'Mở ngay sau khi Quản trị viên phê duyệt',
              state: 'todo',
            },
          ]}
        />
      )}

      <OpKv
        items={[
          { label: 'Loại hình hộ nuôi', value: company ? 'Doanh nghiệp' : 'Hộ kinh doanh' },
          { label: company ? 'Tên doanh nghiệp' : 'Tên hộ kinh doanh', value: app.legalName },
          {
            label: company ? 'Mã số thuế / Mã số doanh nghiệp (10 chữ số)' : 'Mã số thuế / Số CCCD chủ hộ (12 chữ số)',
            value: <span className="op-mono">{app.taxCode}</span>,
          },
          ...(!company ? [
            { label: 'Số Giấy chứng nhận đăng ký hộ kinh doanh', value: <span className="op-mono">{app.businessRegNo ?? '—'}</span> },
          ] : []),
          { label: company ? 'Người đại diện theo pháp luật' : 'Chủ hộ / Người đại diện', value: party.representative ?? '—' },
          { label: 'Số điện thoại liên hệ', value: party.phone ?? '—' },
          { label: 'Địa chỉ cơ sở nuôi', value: app.farmAddress },
          ...(account ? [{
            label: 'Tài khoản nhận tiền',
            value: (
              <span className="op-inline">
                <span>{bankShortName(normalizeVnBankCode(account.bankCode))} · <span className="op-mono">{account.accountNo}</span></span>
                <OpBadge tone={ACCOUNT[account.status]?.[1] ?? 'mute'}>{ACCOUNT[account.status]?.[0] ?? account.status}</OpBadge>
                {app.status === 'Approved' && <a className="op-link" href="/operator/payout-account">Đổi tài khoản</a>}
              </span>
            ),
          }] : []),
          {
            label: 'Tọa độ cơ sở nuôi',
            value: hasCoords
              ? <span className="op-mono">{app.farmLatitude!.toFixed(6)}, {app.farmLongitude!.toFixed(6)}</span>
              : 'Chưa xác nhận ghim',
          },
        ]}
      />

      {cert && (
        <div className="op-field">
          <span className="op-label">{company ? 'Giấy chứng nhận đăng ký doanh nghiệp' : 'Giấy chứng nhận đăng ký hộ kinh doanh'}</span>
          <div className="op-reg__doc">
            <PartyDocumentFile document={cert} path={`/api/me/party/documents/${cert.documentId}/file`} />
          </div>
          <span className="op-field__hint">Lưu trữ bảo mật nội bộ, chỉ chủ hồ sơ và Quản trị viên xét duyệt được xem.</span>
        </div>
      )}

      {photoCount > 0 && (
        <div className="op-field">
          <span className="op-label">Ảnh dàn nuôi và hộp có số ({photoCount})</span>
          <div className="op-photo-grid">
            {legacyOnlyPhoto && (
              <div className="op-photo-grid__item">
                <AuthImage path="/api/operators/me/farm-photo" alt="Ảnh cơ sở nuôi đã gửi" />
              </div>
            )}
            {photos.map((photo, index) => (
              <div key={photo.photoId} className="op-photo-grid__item">
                <AuthImage path={`/api/operators/me/farm-photos/${photo.photoId}`} alt={`Ảnh cơ sở nuôi ${index + 1}`} />
              </div>
            ))}
          </div>
        </div>
      )}

      <p className="op-reg__subnote">
        Lưu ý: Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau khi được duyệt và gửi ảnh xác minh cho từng cơ sở.
      </p>
    </div>
  )
}

export default function OperatorRegistration() {
  const location = useLocation()
  const application = useGet<OperatorResponse>('/api/operators/me', undefined, {
    retry: false,
    refetchInterval: (query) => (query.state.data?.status === 'Submitted' ? 8_000 : false),
  })
  const party = useGet<PartyResponse>('/api/me/party', undefined, { retry: false })
  const isMember = useAuthStore((s) => !!s.user?.roles.includes('OperatorMember'))
  const isInvestor = useAuthStore((s) => !!s.user?.roles.includes('Investor'))
  const none = application.isError && httpStatus(application.error) === 404
  const app = application.data ?? null
  // Đã biết tài khoản có hồ sơ hay chưa thì không gỡ form nữa. Tải lại sau lỗi 404 đưa truy vấn về "đang tải";
  // gỡ form lúc đó làm mất chữ đang nhập, tệp đã chọn và câu báo lỗi, người dùng tưởng chưa gửi nên điền lại.
  const userId = useAuthStore((s) => s.user?.userId)
  const [knownFor, setKnownFor] = useState<number>()
  if (knownFor !== userId && (app || none)) setKnownFor(userId)
  const known = knownFor !== undefined && knownFor === userId

  useEffect(() => {
    if (app && !isMember) void refreshSession().catch(() => {})
  }, [app, isMember])

  if (location.pathname === '/register-operator' && isMember && app && !app.canEdit) {
    return (
      <>
        <OpLoading label="Đang chuyển vào Cổng người nuôi…" />
        <Navigate to="/operator" replace />
      </>
    )
  }

  return (
    <div className="op-reg">
      <h1 className="sr-only">Hồ sơ hộ nuôi</h1>

      <OpPanel
        title="Hồ sơ xét duyệt"
        action={app ? <StatusBadge kind="operator" value={app.status} /> : undefined}
      >
        {!known ? (application.isError && !none ? <OpError error={application.error} onRetry={() => void application.refetch()} /> : <OpLoading />) : (
          <>
            {isInvestor && !app ? (
              <InvestorRoleConflictBanner />
            ) : (
              <>
                {party.data && (
                  <PartySummaryStrip
                    party={party.data}
                    showPartyCode={Boolean(app && app.status !== 'Draft')}
                    showRejectReason={app?.status !== 'Rejected'}
                  />
                )}
                {app?.status === 'Submitted' ? (
                  <OpNote tone="info">Hồ sơ đã gửi, đang chờ Admin duyệt. Duyệt xong bạn có thể đánh số hộp và tạo Lô.</OpNote>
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
                    {app.rejectedSections?.length ? <><br />Phần cần sửa: <b>{sectionLabels(app.rejectedSections)}</b>. Sửa xong bấm Gửi lại hồ sơ.</> : null}
                  </OpNote>
                ) : app?.status === 'Suspended' ? (
                  <SuspendedOperatorBanner operator={app} />
                ) : null}
                {party.data && (!app || app.canEdit ? (
                  <ApplicationForm
                    key={`${party.data.partyId}-${app?.status === 'Rejected' ? 'rejected' : 'edit'}`}
                    app={app}
                    party={party.data}
                  />
                ) : (
                  <OperatorReadOnlyDossier app={app} party={party.data} />
                ))}
                {party.isError && <OpError error={party.error} onRetry={() => void party.refetch()} />}
              </>
            )}
          </>
        )}
      </OpPanel>

      {app?.status === 'Approved' && app.memberRole === 'Owner' && <PrimaryFarmLocation application={app} />}
      {/* Tạm ẩn UI Bên liên quan (BR-008) theo chốt ngày 2026-12-03 vì dễ khai gian và khó kiểm soát; DB và logic chặn phía backend giữ nguyên. */}
    </div>
  )
}
