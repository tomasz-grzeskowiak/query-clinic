// Asks the model on the built page to describe the scripts of the trial again, and compares its answers
// with the saved ones: npm run build && npm run trial
// The first run downloads the model (840 MB). It needs a graphics card that can run WebGPU.
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { chromium } from '@playwright/test'
import { preview } from 'vite'
import { model } from '../src/lib/ai-protocol.ts'
import { samples } from '../src/lib/samples.ts'

interface Answer {
  model: string
  script: string
  answer: string
  right: boolean
}

const root = join(import.meta.dirname, '../..')
const read = (path: string) => readFileSync(join(root, path), 'utf8')
const { describe } = JSON.parse(read('trial/results.json')) as { describe: Answer[] }

const script = (name: string) =>
  name.startsWith('sample: ')
    ? samples.find((s) => s.name === name.slice('sample: '.length))!.sql
    : read(name).trim()

// The browser keeps the model here between runs. Delete the folder to get the space back.
const profile = join(import.meta.dirname, '../node_modules/.cache/model-trial')
const server = await preview({ preview: { port: 4194, strictPort: true } })
const browser = await chromium.launchPersistentContext(profile, {
  channel: 'chromium',
  args: ['--force_high_performance_gpu'],
})
const page = await browser.newPage()
await page.goto('http://localhost:4194/query-clinic/')
await page.getByRole('button', { name: /Download the model|Start the model/ }).click()
const ready = page.getByRole('button', { name: 'Remove the model' })
await ready.waitFor({ timeout: 30 * 60_000 })

let same = 0
const saved = describe.filter((a) => a.model === model.name)
for (const { script: name, answer } of saved) {
  await page.getByRole('textbox', { name: 'T-SQL query' }).fill(script(name))
  await page.waitForTimeout(500) // the page takes over the text a moment after the typing stops
  await page.getByRole('button', { name: 'Read it back to me' }).click()
  await page.locator('.answer[aria-busy="false"]').waitFor({ timeout: 60_000 })
  if (await page.getByText('The query has changed since then.').isVisible())
    throw new Error(`${name}: the answer belongs to another query`)
  const now = (await page.locator('.answer p').first().innerText()).trim()
  if (now === answer) same++
  else console.log(`${name}\n  saved: ${answer}\n  now:   ${now}\n`)
}
console.log(`${same} of ${saved.length} answers are the same as the saved ones.`)
if (same < saved.length)
  console.log(
    'The others need a new verdict in trial/results.json. Another graphics card can change them.',
  )

await browser.close()
await server.close()
