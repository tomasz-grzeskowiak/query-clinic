// Records the short animation for the README from the built page: npm run build && npm run animation
import { join } from 'node:path'
import { chromium } from '@playwright/test'
import sharp from 'sharp'
import { preview } from 'vite'
import { samples } from '../src/lib/samples.ts'

const out = join(import.meta.dirname, '../../docs/screenshots')
const server = await preview({ preview: { port: 4195, strictPort: true } })
const browser = await chromium.launch({ channel: 'chromium' })
const page = await browser.newPage({
  viewport: { width: 1280, height: 720 },
  colorScheme: 'light',
  reducedMotion: 'reduce',
})
await page.goto('http://localhost:4195/query-clinic/')
await page.getByText(/checks passed/).waitFor()
await page.getByRole('button', { name: 'Clear' }).click()
await page.evaluate(() => document.fonts.ready)
await page.locator('.exam').evaluate((e) => scrollTo(0, e.getBoundingClientRect().top - 16))

// Screenshots have no mouse pointer, so the recording brings its own.
await page.evaluate(() => {
  const pointer = document.createElement('div')
  pointer.id = 'pointer'
  pointer.innerHTML =
    '<svg width="26" height="26" viewBox="0 0 24 24"><path d="M4 2v17l4.6-4.2 3 6.7 2.9-1.3-3-6.6H18z" fill="#111" stroke="#fff" stroke-width="1.5"/></svg>'
  pointer.style.cssText = 'position:fixed;z-index:99;pointer-events:none;left:0;top:0'
  document.body.append(pointer)
})

const frames: Buffer[] = []
const delay: number[] = []
async function show(ms: number) {
  frames.push(await page.screenshot({ caret: 'hide' }))
  delay.push(ms)
}

let at = { x: 420, y: 330 }
const place = (x: number, y: number) =>
  page.evaluate(
    ([x, y]) => {
      document.querySelector<HTMLElement>('#pointer')!.style.transform = `translate(${x}px, ${y}px)`
    },
    [x, y],
  )
async function moveTo(name: string) {
  const box = (await page.getByRole('button', { name }).first().boundingBox())!
  const to = { x: box.x + box.width / 2, y: box.y + box.height / 2 }
  const steps = 9
  for (let i = 1; i <= steps; i++) {
    const t = (1 - Math.cos((Math.PI * i) / steps)) / 2
    await place(at.x + (to.x - at.x) * t, at.y + (to.y - at.y) * t)
    await show(i === steps ? 500 : 50)
  }
  at = to
}

await place(at.x, at.y)
await show(1200)
await page.getByRole('textbox', { name: 'T-SQL query' }).fill(samples[0].sql)
await page.getByText('14 of 20 checks passed').waitFor()
await show(2600)
await moveTo('Use both')
await page.getByRole('button', { name: 'Use both' }).click()
await page.getByText('16 of 20 checks passed').waitFor()
await show(3200)

await sharp(frames, { join: { animated: true } })
  .webp({ quality: 82, delay, loop: 0, effort: 5 })
  .toFile(join(out, 'animation.webp'))
await sharp(frames.at(-1)).webp({ quality: 88 }).toFile(join(out, 'animation-still.webp'))
console.log(`${frames.length} frames, ${delay.reduce((a, b) => a + b) / 1000} s`)

await browser.close()
await server.close()
