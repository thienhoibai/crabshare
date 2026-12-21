import { defineConfig } from '@playwright/test'

// PW_PORT cho phép chạy hai lượt kiểm thử cùng lúc trên một máy (mỗi lượt một cổng); mặc định 5175.
const port = Number(process.env.PW_PORT ?? 5175)
const origin = `http://127.0.0.1:${port}`
const ci = !!process.env.CI

export default defineConfig({
  testDir: './tests',
  retries: ci ? 1 : 0,
  // Trình duyệt luôn ở giờ Việt Nam để máy CI (UTC) và máy của nhóm cho cùng kết quả.
  use: { baseURL: origin, channel: ci ? undefined : 'chrome', trace: 'on-first-retry', timezoneId: 'Asia/Ho_Chi_Minh' },
  webServer: {
    // CI dùng bản build sẵn để tránh Vite biên dịch từng module trên mỗi page.goto().
    command: ci
      ? `npm run preview -- --host 127.0.0.1 --port ${port} --strictPort`
      : `npm run dev -- --host 127.0.0.1 --port ${port} --strictPort`,
    url: origin,
    env: ci ? undefined : { VITE_API_URL: origin },
    reuseExistingServer: false,
  },
})
