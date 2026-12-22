/* Ô tải tệp và ảnh xem trước của Hồ sơ hộ nuôi. Ảnh luôn hiện trọn (không cắt), bấm để xem lớn. */
import { useEffect, useState, type ReactNode } from 'react'
import { FileText } from '../../shared/ui/icons'
import { ZoomImage } from '../../shared/ui/console'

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
