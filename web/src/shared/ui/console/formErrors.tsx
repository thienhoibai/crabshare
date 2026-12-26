/* Đưa lỗi máy chủ về đúng ô nhập.

   <FormErrors error={save.error}>
     <Field name="legalName" label="Tên pháp lý"><Input … /></Field>
     <ErrorNote error={save.error} />
   </FormErrors>

   name là tên thuộc tính của DTO bên backend, không phân biệt hoa thường. Trường nằm trong đối tượng con ("Terms.Title") chỉ cần
   tên cuối; trường nằm trong danh sách phải ghi đủ đường dẫn: name={`lines[${i}].quantity`}.
   OpConfirm đã bọc sẵn FormErrors và ErrorNote. */
import { createContext, useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode, type RefObject } from 'react'
import { errorMessage, fieldErrors, fieldKey } from '../../api/errors'
import { OpNote } from './ui'

interface FormErrorsValue {
  error: unknown
  /** Lỗi máy chủ theo khoá; ô nào nhận khoá nào thì hỏi fieldOf. */
  fromServer: Record<string, string>
  /** Các ô có mặt trên form. */
  names: ReadonlySet<string>
  /** Các ô người dùng đã sửa sau lần gửi: không báo nữa. */
  edited: ReadonlySet<string>
  register: (name: string, element: HTMLElement) => () => void
  dismiss: (name: string) => void
}

const FormErrorsContext = createContext<FormErrorsValue | null>(null)
const NONE: ReadonlySet<string> = new Set()

/** Ô nhận lỗi mang khoá này, hoặc undefined khi form không có ô đó. */
const fieldOf = (key: string, names: { has: (name: string) => boolean }) => {
  const last = key.slice(key.lastIndexOf('.') + 1)
  return names.has(key) ? key : !key.includes('[') && names.has(last) ? last : undefined
}

const FOCUSABLE = 'input:not([type=hidden]):not(:disabled), select:not(:disabled), textarea:not(:disabled), button:not(:disabled)'

export function FormErrors({ error, children }: { error: unknown; children: ReactNode }) {
  const elements = useRef(new Map<string, HTMLElement>())
  const [names, setNames] = useState(NONE)
  const [touched, setTouched] = useState({ error, names: NONE })
  const fromServer = useMemo(() => fieldErrors(error), [error])
  // Lần gửi mới có lỗi mới thì các ô đã sửa trước đó lại được báo.
  const edited = touched.error === error ? touched.names : NONE

  const register = useCallback((name: string, element: HTMLElement) => {
    elements.current.set(name, element)
    setNames((old) => new Set(old).add(name))
    return () => {
      if (elements.current.get(name) !== element) return
      elements.current.delete(name)
      setNames((old) => { const next = new Set(old); next.delete(name); return next })
    }
  }, [])

  const dismiss = useCallback((name: string) => {
    setTouched((old) => ({ error, names: new Set(old.error === error ? old.names : NONE).add(name) }))
  }, [error])

  // Có lỗi mới: mở phần đang gập chứa ô sai rồi đưa con trỏ tới ô sai đầu tiên theo thứ tự trên màn hình.
  useEffect(() => {
    const wrong = Object.keys(fromServer).map((key) => elements.current.get(fieldOf(key, elements.current) ?? '')).filter((el) => el !== undefined)
      .sort((a, b) => (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1))
    for (const el of wrong) {
      for (let box = el.closest('details'); box; box = box.parentElement?.closest('details') ?? null) box.open = true
    }
    // Form nằm sau một hộp thoại đang mở thì không kéo con trỏ ra khỏi hộp đó.
    const dialog = [...document.querySelectorAll('[role="dialog"]')].at(-1)
    if (wrong[0] && (!dialog || dialog.contains(wrong[0]))) wrong[0].querySelector<HTMLElement>(FOCUSABLE)?.focus()
  }, [fromServer])

  const value = useMemo(() => ({ error, fromServer, names, edited, register, dismiss }), [error, fromServer, names, edited, register, dismiss])
  return <FormErrorsContext.Provider value={value}>{children}</FormErrorsContext.Provider>
}

/** Câu báo của máy chủ cho một ô, và cách bỏ câu đó khi người dùng sửa ô. */
export function useFieldError(name: string | undefined, element: RefObject<HTMLElement | null>) {
  const form = useContext(FormErrorsContext)
  const key = name === undefined ? undefined : fieldKey(name)
  const register = form?.register
  useLayoutEffect(() => {
    if (key === undefined || !register || !element.current) return
    return register(key, element.current)
  }, [key, register, element])
  if (!form || key === undefined || form.edited.has(key)) return {}
  const message = Object.entries(form.fromServer).find(([sent]) => fieldOf(sent, form.names) === key)?.[1]
  return { message, dismiss: message ? () => form.dismiss(key) : undefined }
}

/** Cho ô tự vẽ (danh sách tìm kiếm): chọn bằng chuột không phát sự kiện change nên phải tự báo là ô đã được sửa. */
export function useDismissError() {
  const dismiss = useContext(FormErrorsContext)?.dismiss
  return (name: string | undefined) => { if (name !== undefined) dismiss?.(fieldKey(name)) }
}

/** Khung báo lỗi của form. Lỗi đã hiện ở ô thì không nhắc lại; lỗi của ô không có trên form thì nói ở đây. */
export function ErrorNote({ error, children }: { error: unknown; children?: ReactNode }) {
  const form = useContext(FormErrorsContext)
  if (!error) return null
  return <div role="alert"><OpNote tone="danger">{noteText(error, form)}{children}</OpNote></div>
}

function noteText(error: unknown, form: FormErrorsValue | null): string {
  const entries = form && form.error === error ? Object.entries(form.fromServer) : []
  const elsewhere = entries.filter(([key]) => !fieldOf(key, form!.names)).map(([, text]) => text)
  if (elsewhere.length === entries.length) return errorMessage(error)
  return ['Kiểm tra lại các ô được đánh dấu.', ...new Set(elsewhere)].join(' ')
}
