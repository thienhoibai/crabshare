import { test } from './support/app'
import { noDevReload } from './support/operator'
import { mockPublic, batchP } from './support/public'
const OUT = process.env.OFF_OUT ?? 'pub-out'
const URLS: Record<string, string> = JSON.parse(process.env.OFF_URLS ?? '{}')
test.use({ viewport: { width: 1280, height: 800 } })
for (const [name, url] of Object.entries(URLS)) {
  test(name, async ({ page, api }) => {
    mockPublic(api)
    await noDevReload(page)
    await page.goto(url); await page.waitForTimeout(1500)
    await page.screenshot({ path: `${OUT}/${name}.jpg`, type: 'jpeg', quality: 60, fullPage: true })
  })
}
