import { signIn, test } from './support/app'
import { noDevReload } from './support/operator'
import { mockCustomer, orderDelivering, orderPending } from './support/customer'
import { detailRunning, mockInvestor, portfolioItems, portfolioPage } from './support/investor'
import { availabilityP } from './support/public'

const OUT = process.env.OFF_OUT ?? 'off-out'
const URLS: Record<string, string> = JSON.parse(process.env.OFF_URLS ?? '{}')
const A = orderPending.batchCode, B = orderDelivering.batchCode
test.use({ viewport: { width: 1280, height: 800 } })
for (const [name, url] of Object.entries(URLS)) {
  test(name, async ({ page, api }) => {
    mockInvestor(api); mockCustomer(api)
    const item = portfolioItems[1]
    const mk = (code: string, status: string) => ({ ...item, confirmedAmount: 20_000_000, batch: { ...item.batch, code, title: `Lô ${code}`, status } })
    api.get('/api/investor/portfolio', portfolioPage([mk(A, 'Funding'), mk(B, 'InProduction')]))
    api.get(/^\/api\/investor\/portfolio\/[^/]+$/, (c) => { const code = c.path.split('/').pop()!; return { ...detailRunning, position: mk(code, code === A ? 'Funding' : 'InProduction') } })
    api.get(/^\/api\/batches\/[^/]+\/availability$/, { ...availabilityP, minOrderCrabs: 10, specs: [{ ...availabilityP.specs[0], pricePerKg: 400_000, conversionWeightG: 300 }] })
    await noDevReload(page); await signIn(page, 'Investor')
    await page.goto(url); await page.waitForTimeout(1500)
    await page.screenshot({ path: `${OUT}/${name}.jpg`, type: 'jpeg', quality: 72, fullPage: true })
  })
}
