/* Ô tải tệp và ảnh xem trước của Hồ sơ hộ nuôi và Hồ sơ khách mua sỉ. Ảnh luôn hiện trọn (không cắt), bấm để xem lớn. */
import { useEffect, useState, type ReactNode } from 'react'
import { FileText, FileUp, X } from '../../shared/ui/icons'
import type { PartyDocumentResponse } from '../../shared/api/api.gen'
import { compressImage } from '../../shared/lib/compressImage'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import { Field, OpBtn, ZoomImage, formatDateTime } from '../../shared/ui/console'

export const MAX_FILE_BYTES = 5 * 1024 * 1024
/** Cạnh dài tối đa sau khi thu nhỏ: giấy tờ cần nét hơn ảnh thường để đọc chữ. */
const CERT_EDGE = 2400

export function isPdf(file: File) {
  return file.type === 'application/pdf' || file.name.toLowerCase().endsWith('.pdf')
}

export function formatFileSize(bytes: number) {
  return bytes >= 1024 * 1024
    ? `${(bytes / 1024 / 1024).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} MB`
    : `${Math.max(1, Math.round(bytes / 1024))} KB`
}

/** Vùng chọn tệp: khung lớn khi chưa có tệp (zone), ô cùng cỡ ảnh trong lưới (tile), hoặc nút nhỏ để thay tệp (button). */
export function UploadZone({ id, variant = 'zone', icon, title, note, accept, multiple, disabled, processing, invalid, describedBy, onFiles }: {
  id: string
  variant?: 'zone' | 'tile' | 'button'
  icon: ReactNode
  title: string
  note?: string
  accept: string
  multiple?: boolean
  disabled?: boolean
  /** Đang thu nhỏ ảnh vừa chọn: ô báo đang xử lý và chưa nhận thêm tệp. */
  processing?: boolean
  invalid?: boolean
  describedBy?: string
  onFiles: (files: File[]) => void
}) {
  return (
    <label className={`op-upload op-upload--${variant} ${disabled || processing ? 'is-disabled' : ''} ${invalid ? 'is-invalid' : ''}`}>
      <input
        id={id}
        type="file"
        accept={accept}
        multiple={multiple}
        disabled={disabled || processing}
        aria-invalid={invalid || undefined}
        aria-describedby={describedBy}
        onChange={(event) => {
          const files = Array.from(event.currentTarget.files ?? [])
          // Xoá giá trị để chọn lại đúng tệp vừa bỏ vẫn nhận được sự kiện.
          event.currentTarget.value = ''
          if (files.length > 0) onFiles(files)
        }}
      />
      {processing ? <span className="op-spin op-spin--btn" aria-hidden="true" /> : icon}
      <b>{processing ? 'Đang xử lý ảnh…' : title}</b>
      {note && !processing && <small>{note}</small>}
    </label>
  )
}

/** Xem trước một tệp vừa chọn trên máy, chưa tải lên. PDF hiện biểu tượng thay cho ảnh. */
export function LocalPreview({ file, alt }: { file: File; alt: string }) {
  const [url, setUrl] = useState('')
  useEffect(() => {
    if (isPdf(file)) return setUrl('')
    const next = URL.createObjectURL(file)
    setUrl(next)
    return () => URL.revokeObjectURL(next)
  }, [file])
  if (isPdf(file)) return <span className="op-reg__pdf"><FileText size={32} aria-hidden="true" /> Tệp PDF</span>
  return url ? <ZoomImage src={url} alt={alt} className="op-reg__preview" /> : null
}

/**
 * Chạy các việc tải tệp song song, tối đa `limit` việc cùng lúc. Một việc lỗi không dừng các việc còn lại.
 * Trả về danh sách lỗi (rỗng khi mọi việc xong).
 */
export async function runUploads(tasks: (() => Promise<void>)[], limit: number): Promise<unknown[]> {
  const queue = [...tasks]
  const errors: unknown[] = []
  await Promise.all(Array.from({ length: Math.min(limit, tasks.length) }, async () => {
    for (let task = queue.shift(); task; task = queue.shift()) {
      try {
        await task()
      } catch (error) {
        errors.push(error)
      }
    }
  }))
  return errors
}

/** API trả giấy tờ cũ trước; tờ đang dùng để xét duyệt là tờ tải lên sau cùng. */
export function latestCertificate(documents: PartyDocumentResponse[] | undefined) {
  return documents?.filter((d) => d.docType === 'BusinessRegistration').at(-1) ?? null
}

/** Chuẩn bị tệp giấy chứng nhận vừa chọn: thu nhỏ ảnh lớn, sửa kiểu của tệp PDF, chặn tệp quá 5 MB. */
export async function prepareCertificate(selected: File): Promise<{ file?: File; error?: string }> {
  const ready = isPdf(selected)
    ? selected.type === 'application/pdf' ? selected : new File([selected], selected.name, { type: 'application/pdf' })
    : await compressImage(selected, CERT_EDGE, 0.88)
  return ready.size > MAX_FILE_BYTES ? { error: `Tệp "${ready.name}" vượt quá 5 MB.` } : { file: ready }
}

/** Ô giấy chứng nhận đăng ký kinh doanh: chọn tệp, xem trước, thay hoặc bỏ tệp vừa chọn. */
export function CertificateField({ id, file, existing, error, editable = true, disabled, processing, onPick, onRemove }: {
  id: string
  /** Tệp vừa chọn, chưa tải lên. */
  file: File | null
  /** Giấy đã tải lên trước đó. */
  existing: PartyDocumentResponse | null
  error?: string
  editable?: boolean
  disabled?: boolean
  processing?: boolean
  onPick: (file: File) => void
  onRemove: () => void
}) {
  const upload = {
    id,
    accept: 'image/jpeg,image/png,image/webp,application/pdf,.jpg,.jpeg,.png,.webp,.pdf',
    disabled,
    processing,
    invalid: Boolean(error),
    describedBy: `${id}-description`,
    onFiles: ([selected]: File[]) => onPick(selected),
  }
  const replaceIcon = <FileUp size={16} aria-hidden="true" />
  return (
    <Field
      label="Giấy chứng nhận đăng ký kinh doanh"
      required
      htmlFor={id}
      error={error ? <span role="alert">{error}</span> : undefined}
      hint="Ảnh JPG, PNG, WebP hoặc PDF tối đa 5 MB. Ảnh lớn được tự thu nhỏ khi chọn."
      descriptionId={`${id}-description`}
    >
      {file ? (
        <div className="op-reg__doc">
          <LocalPreview file={file} alt="Giấy chứng nhận đã chọn" />
          <div className="op-reg__doc-bar">
            <span className="op-reg__doc-name"><b>{file.name}</b><small>{formatFileSize(file.size)} · chưa tải lên</small></span>
            <UploadZone {...upload} variant="button" icon={replaceIcon} title="Thay tệp" />
            <OpBtn type="button" sm variant="ghost" disabled={disabled} aria-label="Bỏ giấy chứng nhận đã chọn" onClick={onRemove}>
              <X size={16} aria-hidden="true" /> Bỏ
            </OpBtn>
          </div>
        </div>
      ) : existing ? (
        <div className="op-reg__doc">
          <PartyDocumentFile document={existing} path={`/api/me/party/documents/${existing.documentId}/file`} />
          <div className="op-reg__doc-bar">
            <span className="op-reg__doc-name"><b>Đã tải lên</b><small>{formatDateTime(existing.uploadedAt)}</small></span>
            {editable && <UploadZone {...upload} variant="button" icon={replaceIcon} title="Thay tệp" />}
          </div>
        </div>
      ) : editable ? (
        <div>
          <UploadZone {...upload} icon={<FileUp size={26} aria-hidden="true" />} title="Chọn ảnh hoặc PDF" note="Chụp đủ bốn góc giấy" />
        </div>
      ) : null}
    </Field>
  )
}
