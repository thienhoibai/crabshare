/* Mở các trang trong danh sách *_PAGES với dữ liệu mặc định. Kiểm tra trạng thái ban đầu của các cổng có bài kiểm tra tải trang,
   mở hết phần giải thích sau nút (i), rồi soát toàn bộ chữ của trang để tìm các cụm hứa lợi nhuận hoặc số quy tắc nghiệp vụ, và tìm mã Lô: mọi trang phải gọi Lô bằng tên.
   Ngoài spec này, fixture `api` cũng soát màn hình cuối của mọi test (xem support/app.ts). */
import { readFileSync } from 'node:fs'
import { TOKEN, expect, forbiddenWords, signIn, test, type Api, type Page, type PageUnderTest } from './support/app'
import { ADMIN_PAGES, mockAdmin } from './support/admin'
import { CUSTOMER_PAGES, mockCustomer } from './support/customer'
import { INVESTOR_PAGES, mockInvestor } from './support/investor'
import { OPERATOR_PAGES, mockOperator } from './support/operator'
import { PUBLIC_PAGES, mockPublic } from './support/public'
import { QC_PAGES, mockQc } from './support/qc'

const QC_MENU: [prefix: string, label: string][] = [
  ['/qc/incoming', 'Kiểm đầu vào'],
  ['/qc/grading', 'Cân và phân hạng'],
  ['/qc/site-visits', 'Thăm trại giữa vụ'],
  ['/qc/standards', 'Chuẩn phân hạng'],
  ['/qc', 'Tất cả việc'],
]

/** Máy chủ biết tên của mọi Lô trong dữ liệu mẫu, nên mã Lô còn thấy trên màn hình là chỗ quên đổi sang tên. */
const LOT_CODE = /\b(?:[PTA]|CS)-\d{4}-[A-Z]?\d{1,2}\b/g
const LOT_NAMES = ['admin', 'customer', 'investor', 'operator', 'public', 'qc']
  .flatMap((file) => readFileSync(new URL(`./support/${file}.ts`, import.meta.url), 'utf8').match(LOT_CODE) ?? [])
  .filter((code, i, all) => all.indexOf(code) === i)
  .map((code, i) => ({ code, title: `Cua gạch vụ thứ ${i + 1}` }))

const AREAS: {
  name: string
  mock: (api: Api) => void
  pages: PageUnderTest[]
  checkInitialPage?: (page: Page, api: Api, path: string) => Promise<void>
}[] = [
  { name: 'công khai', mock: mockPublic, pages: PUBLIC_PAGES },
  { name: 'khách hàng', mock: mockCustomer, pages: CUSTOMER_PAGES },
  {
    name: 'nhà đầu tư', mock: mockInvestor, pages: INVESTOR_PAGES,
    checkInitialPage: async (page, api) => {
      await expect(page.getByRole('navigation', { name: 'Menu Nhà đầu tư' })).toBeVisible()
      await expect(page.getByRole('status').filter({ hasText: 'Đang tải' })).toHaveCount(0)
      await expect(page.getByRole('alert')).toHaveCount(0)
      expect(api.calls.every((c) => c.auth === `Bearer ${TOKEN}`)).toBe(true)
    },
  },
  { name: 'người nuôi', mock: mockOperator, pages: OPERATOR_PAGES },
  {
    name: 'kiểm phẩm', mock: mockQc, pages: QC_PAGES,
    checkInitialPage: async (page, api, path) => {
      await expect(page.getByRole('main').getByRole('alert')).toHaveCount(0)
      const menu = page.getByRole('navigation', { name: 'Menu Nhân viên kiểm phẩm' })
      await expect(menu.locator('[aria-current="page"]')).toHaveText(QC_MENU.find(([prefix]) => path.startsWith(prefix))![1])
      expect(api.calls.every((c) => c.auth === `Bearer ${TOKEN}`)).toBe(true)
    },
  },
  {
    name: 'quản trị', mock: mockAdmin, pages: ADMIN_PAGES,
    checkInitialPage: async (page) => {
      await expect(page.getByRole('alert')).toHaveCount(0)
    },
  },
]

test('bộ soát chữ nhận ra đúng các cụm bị cấm', { tag: '@smoke' }, async ({ page }) => {
  await page.setContent('<p>Lợi suất 12%/năm, ROI cao, lợi nhuận kỳ vọng 30 triệu (BR-219).</p><p>HEROIC trời ơi</p>')
  const found = await forbiddenWords(page)
  expect(found.map((f) => f.split(' trong ')[0])).toEqual(['ROI', 'Lợi suất', 'lợi nhuận kỳ vọng', 'BR-219'])
  await page.setContent('<p>HEROIC, trời ơi, lợi ích, doanh thu đã ghi nhận, phần được chia theo bảng quyết toán.</p>')
  expect(await forbiddenWords(page)).toEqual([])
})

for (const area of AREAS) {
  test.describe(`cổng ${area.name}`, () => {
    for (const target of area.pages) {
      test(`${target.path} không có ROI, lợi suất, lợi nhuận kỳ vọng, số quy tắc hay mã Lô`, async ({ page, api }) => {
        area.mock(api)
        api.get('/api/batches/names', LOT_NAMES)
        if (target.role) await signIn(page, target.role)
        await page.goto(target.path)
        // Responsive financial records have desktop and mobile markup; check the visible version.
        const ready = page.getByText(target.ready).filter({ visible: true })
        await expect(area.checkInitialPage ? ready : ready.first()).toBeVisible()
        if (area.checkInitialPage) {
          await area.checkInitialPage(page, api, target.path)
          expect(api.writes()).toEqual([])
        }
        // Lời giải thích nằm sau nút (i): bấm mở hết để soát cả phần đó.
        // Ô (i) nhỏ của form chi phí (bf-info) luôn có sẵn lời giải thích trong trang và tự đóng khi rời chuột, nên chỉ cần mở các nút (i) của bảng.
        const panelHelp = page.locator('button.op-help:not(.bf-info__btn)')
        for (const help of await panelHelp.all()) {
          if ((await help.getAttribute('aria-expanded')) === 'false') await help.click()
        }
        await expect(page.locator('button.op-help:not(.bf-info__btn)[aria-expanded="false"]')).toHaveCount(0)
        expect(await forbiddenWords(page)).toEqual([])
        await expect.poll(async () => (await page.locator('body').innerText()).match(LOT_CODE) ?? []).toEqual([])
      })
    }
  })
}
