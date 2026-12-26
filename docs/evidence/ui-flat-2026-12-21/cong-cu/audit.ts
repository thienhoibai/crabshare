import { appendFileSync, existsSync } from 'node:fs'
import { createHash } from 'node:crypto'
import type { Page, TestInfo } from '@playwright/test'
const OUT = process.env.AUDIT_OUT!
export async function audit(page: Page, info: TestInfo) {
  if (page.isClosed()) return
  try {
    // Bài test có thể kết thúc khi trang còn đang tải: chờ tối đa 3 giây cho xong
    await page.getByText('Đang tải').first().waitFor({ state: 'hidden', timeout: 3000 }).catch(() => {})
    const r = await page.evaluate(() => {
      const hits: Record<string, number> = {}
      const px = (v: string) => parseFloat(v) || 0
      const hue = (c: string) => {
        const m = c.match(/^rgba?\(([\d.]+), ([\d.]+), ([\d.]+)(?:, ([\d.]+))?/); if (!m) return ''
        const [R, G, B] = [+m[1], +m[2], +m[3]]; if (m[4] !== undefined && +m[4] < .3) return ''
        const mx = Math.max(R, G, B), mn = Math.min(R, G, B), d = mx - mn; if (d < 12) return ''
        const h = mx === R ? 60 * (((G - B) / d + 6) % 6) : mx === G ? 60 * ((B - R) / d + 2) : 60 * ((R - G) / d + 4)
        return h >= 8 && h <= 50 ? (d > 90 ? 'cam' : 'kem') : ''
      }
      for (const el of document.querySelectorAll('body *')) {
        const b = el.getBoundingClientRect(); if (b.width < 6 || b.height < 6) continue
        const s = getComputedStyle(el); if (s.visibility === 'hidden') continue
        const cls = typeof el.className === 'string' ? el.className.trim().split(/\s+/).filter(c => !/^is-/.test(c)).slice(0, 2).join('.') : ''
        const key = `${el.tagName.toLowerCase()}.${cls}`
        const add = (k: string) => { hits[`${k} ${key}`] = (hits[`${k} ${key}`] ?? 0) + 1 }
        const rad = px(s.borderTopLeftRadius), boxed = s.backgroundColor !== 'rgba(0, 0, 0, 0)' || px(s.borderTopWidth) > 0
        if (boxed && rad > 10 && !(Math.abs(b.width - b.height) < 3) && b.height > 14) add(rad >= 99 ? 'vien-thuoc' : `bo${Math.round(rad)}`)
        if (/gradient/.test(s.backgroundImage)) add('gradient')
        const sh = s.boxShadow.match(/(-?[\d.]+)px (-?[\d.]+)px ([\d.]+)px/); if (sh && +sh[3] >= 20 && !el.closest('[role=dialog]')) add('bong')
        const h1 = hue(s.backgroundColor), h2 = px(s.borderTopWidth) ? hue(s.borderTopColor) : ''
        if (h1) add(`nen-${h1}`); else if (h2) add(`vien-${h2}`)
        if (s.textTransform === 'uppercase' && el.textContent?.trim()) add('in-hoa')
      }
      return { path: location.pathname, search: location.search, o2: !!document.querySelector('.o2'), dialog: !!document.querySelector('[role=dialog],.op-modal__box'), h: document.querySelector('h1')?.textContent ?? '', tabs: [...document.querySelectorAll('.op-tabs .is-on')].map(t => t.textContent).join('|'), hits }
    })
    const id = createHash('md5').update(r.path + r.tabs + r.dialog + r.h + (r.dialog ? info.title : '')).digest('hex').slice(0, 8)
    const shot = `${OUT}/${id}.jpg`
    if (!existsSync(shot)) await page.screenshot({ path: shot, type: 'jpeg', quality: 60, fullPage: true, animations: 'disabled', timeout: 8000 })
    appendFileSync(`${OUT}/log.jsonl`, JSON.stringify({ id, test: info.title, file: info.file.split(/[\\/]/).pop(), status: info.status, ...r }) + '\n')
  } catch { /* trang đã đóng */ }
}
