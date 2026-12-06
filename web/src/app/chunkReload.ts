/*
 * Web vừa cập nhật trong lúc một tab cũ còn mở: tab đó vẫn giữ index.html cũ, nên khi mở trang khác nó đòi các file .js
 * của bản cũ mà Vercel không còn giữ ("Failed to fetch dynamically imported module"). Tải lại trang một lần để lấy bản mới.
 * Đã tải lại cách đây chưa tới 30 giây mà vẫn lỗi thì không tải nữa (tránh vòng lặp), để trang báo lỗi và có nút tải lại.
 */
const KEY = 'crabshare.chunkReloadAt'
const WINDOW_MS = 30_000
let reloading = false

/** Lỗi do không tải được file .js/.css của trang (Chrome, Firefox, Safari báo khác nhau). */
export function isChunkLoadError(error: unknown): boolean {
  const message = error instanceof Error ? `${error.name} ${error.message}` : String(error ?? '')
  return /Failed to fetch dynamically imported module|error loading dynamically imported module|Importing a module script failed|ChunkLoadError|Unable to preload CSS/i.test(message)
}

/** Tải lại trang để lấy bản web mới. Trả về false nếu vừa tải lại vì lỗi này chưa tới 30 giây. */
export function reloadForNewVersion(now = Date.now()): boolean {
  if (reloading) return true
  try {
    const last = Number(sessionStorage.getItem(KEY) ?? 0)
    if (now - last < WINDOW_MS) return false
    sessionStorage.setItem(KEY, String(now))
  } catch {
    // sessionStorage bị chặn: vẫn tải lại một lần trong lần mở trang này
  }
  reloading = true
  window.location.reload()
  return true
}

/** Đang chờ trình duyệt tải lại trang (để màn lỗi hiện "đang tải bản mới" thay vì báo lỗi). */
export function isReloadingForNewVersion(): boolean {
  return reloading
}

/** Vite báo không tải được file của trang (kể cả import động trong nút bấm): tải lại một lần thay vì để lỗi nổi lên. */
export function installChunkReload(): void {
  window.addEventListener('vite:preloadError', (event) => {
    if (reloadForNewVersion()) event.preventDefault()
  })
}
