/* Màn lỗi chung của router thay cho màn "Unexpected Application Error!" mặc định.
   Lỗi do web vừa cập nhật (không tải được file của trang) thì tự tải lại một lần; lỗi khác thì báo ngắn và cho tải lại. */
import { useEffect, useState } from 'react'
import { useRouteError } from 'react-router'
import { RouteWait } from '../shared/ui/console/parts'
import { isChunkLoadError, isReloadingForNewVersion, reloadForNewVersion } from './chunkReload'

export function RouteError() {
  const error = useRouteError()
  const chunk = isChunkLoadError(error)
  const [blocked, setBlocked] = useState(false)

  useEffect(() => {
    if (chunk && !reloadForNewVersion()) setBlocked(true)
  }, [chunk])

  if (isReloadingForNewVersion() || (chunk && !blocked)) {
    return <RouteWait label="Web vừa cập nhật, đang tải bản mới…" />
  }

  return (
    <div className="route-error" role="alert">
      <p className="route-error-title">Không mở được trang này</p>
      <p className="route-error-text">{chunk ? 'Mạng chập chờn hoặc web đang cập nhật. Thử tải lại sau ít giây.' : 'Đã có lỗi khi hiển thị trang. Thử tải lại trang.'}</p>
      <div className="route-error-actions">
        <button type="button" onClick={() => window.location.reload()}>Tải lại trang</button>
        <a href="/">Về trang chủ</a>
      </div>
    </div>
  )
}
