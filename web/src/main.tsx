import React from 'react'
import ReactDOM from 'react-dom/client'
import { RouterProvider } from 'react-router'
import { AppProviders } from './app/providers'
import { router } from './app/router'
import { installChunkReload } from './app/chunkReload'
import './app/index.css'
import './shared/ui/responsive.css'

// Web vừa cập nhật mà tab cũ còn mở: không tải được file của trang thì tải lại một lần để lấy bản mới
installChunkReload()

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <AppProviders>
      <RouterProvider router={router} />
    </AppProviders>
  </React.StrictMode>,
)
