// Takes the pictures for the README from the built page: npm run build && npm run screenshots
import { mkdirSync } from 'node:fs'
import { join } from 'node:path'
import { chromium, type Page } from '@playwright/test'
import sharp from 'sharp'
import { preview } from 'vite'

const out = join(import.meta.dirname, '../../docs/screenshots')
mkdirSync(out, { recursive: true })

const server = await preview({ preview: { port: 4193, strictPort: true } })
const browser = await chromium.launch({ channel: 'chromium' })

interface Shot {
  width: number
  height: number
  dark?: boolean
  sample?: string
  /** What to do before the picture is taken. */
  prepare?: (page: Page) => Promise<void>
}

async function shoot(name: string, { width, height, dark, sample, prepare }: Shot) {
  const page = await browser.newPage({
    viewport: { width, height },
    colorScheme: dark ? 'dark' : 'light',
    deviceScaleFactor: 2,
    reducedMotion: 'reduce',
  })
  await page.goto('http://localhost:4193/query-clinic/')
  await page.getByText(/checks passed/).waitFor()
  if (sample) await page.getByLabel('Sample').selectOption({ label: sample })
  await prepare?.(page)
  await page.evaluate(() => document.fonts.ready)
  await sharp(await page.screenshot())
    .webp({ quality: 88 })
    .toFile(join(out, `${name}.webp`))
  await page.close()
}

const scrollToHeading = (page: Page, heading: string) =>
  page
    .getByRole('heading', { name: heading })
    .first()
    .evaluate((h) => scrollTo(0, h.getBoundingClientRect().top + scrollY - 70))

const answer = `SELECT c.CustomerId, c.Name, c.Email
FROM dbo.Customers AS c
WHERE NOT EXISTS (SELECT 1 FROM dbo.Orders AS o WHERE o.CustomerId = c.CustomerId)
  AND c.Created >= '20250101' AND c.Created < '20250201';`

await Promise.all([
  shoot('measured', {
    width: 1280,
    height: 1240,
    prepare: (page) => scrollToHeading(page, 'Does it make a difference?'),
  }),
  shoot('fixes', {
    width: 1280,
    height: 860,
    sample: 'Customers who never ordered',
    prepare: (page) => scrollToHeading(page, 'NOT IN'),
  }),
  shoot('answer-check', {
    width: 1280,
    height: 1010,
    sample: 'Customers who never ordered',
    async prepare(page) {
      await page.getByLabel('The answer, or just the new query').fill(answer)
      await scrollToHeading(page, 'A second opinion')
    },
  }),
  shoot('phone-dark', {
    width: 390,
    height: 844,
    dark: true,
    sample: 'Search procedure',
    prepare: (page) => page.locator('.report').evaluate((r) => r.scrollIntoView()),
  }),
])

await browser.close()
await server.close()
