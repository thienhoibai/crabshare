import { existsSync, statSync } from 'node:fs'
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

/** Bong bóng hỏi nghiệp vụ của nhóm: chỉ nạp khi chạy dev trên máy, bản build không có. Xem tools/team-chat/README.md. */
async function teamChat() {
  const file = new URL('../tools/team-chat/plugin.mjs', import.meta.url)
  return existsSync(file) ? (await import(`${file.href}?v=${statSync(file).mtimeMs}`)).default() : null
}

export default defineConfig(async ({ command, isPreview }) => ({
  plugins: [react(), tailwindcss(), command === 'serve' && !isPreview ? await teamChat() : null],
}))
