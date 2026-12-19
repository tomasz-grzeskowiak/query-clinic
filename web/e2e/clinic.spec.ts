import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

const editor = (page: Page) => page.getByRole('textbox', { name: 'T-SQL query' })
const text = (page: Page) =>
  editor(page).evaluate((e) =>
    [...e.querySelectorAll('.cm-line')].map((l) => l.textContent).join('\n'),
  )

async function write(page: Page, sql: string) {
  await page.getByRole('button', { name: 'Clear' }).click()
  await editor(page).fill(sql)
}

test.beforeEach(async ({ page }) => {
  await page.goto('./')
  await expect(page.getByText('14 of 20 checks passed')).toBeVisible({ timeout: 20_000 })
})

test('fixes a problem, and undo brings the query back', async ({ page }) => {
  const before = await text(page)
  await page.getByRole('button', { name: 'Use IS NULL' }).click()
  await expect(page.getByText('15 of 20 checks passed')).toBeVisible()
  expect(await text(page)).toContain('o.ShippedDate IS NULL')

  await editor(page).focus()
  await page.keyboard.press('ControlOrMeta+z')
  await expect(page.getByText('14 of 20 checks passed')).toBeVisible()
  expect(await text(page)).toBe(before)
})

test('uses all safe fixes at once', async ({ page }) => {
  await page.getByRole('button', { name: 'Use both' }).click()
  await expect(page.getByText('16 of 20 checks passed')).toBeVisible()
  expect(await text(page)).toContain('ORDER BY c.Name')
})

test('every check catches its own example', async ({ page }) => {
  const rules = page.locator('.catalog details')
  await expect(rules).toHaveCount(20)
  for (const rule of await rules.all()) {
    const title = await rule.locator('summary').innerText()
    await rule.locator('summary').click()
    await rule.getByRole('button', { name: 'Try it in the editor' }).click()
    await expect(page.locator('.finding').getByRole('heading', { name: title })).toBeVisible()
  }
})

test('every sample can be read', async ({ page }) => {
  const samples = page.getByLabel('Sample')
  for (const name of (await samples.locator('option:enabled').allInnerTexts()).reverse()) {
    await samples.selectOption({ label: name })
    await expect(page.getByText(/of 20 checks passed/)).toBeVisible()
  }
})

test('points at a mistake and recognises another dialect', async ({ page }) => {
  await write(page, 'SELECT Name\nFROM dbo.Customers\nLIMIT 10;')
  await expect(page.getByText('SQL Server would not understand this yet')).toBeVisible()
  await expect(page.getByText(/SQL Server uses TOP/)).toBeVisible()
})

test('shows the eye chart when there is no query', async ({ page }) => {
  await page.getByRole('button', { name: 'Clear' }).click()
  await expect(page.locator('.eye-chart')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Copy the prompt' })).toBeDisabled()
})

test('copies a prompt without the values', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write'])
  await write(page, "SELECT Name FROM dbo.Customers -- VIP\nWHERE Email = 'anna@example.com';")
  await page.getByLabel('Hide values and comments').check()
  await page.getByRole('button', { name: 'Copy the prompt' }).click()
  await expect(page.getByText('Copied', { exact: true })).toBeVisible()

  const clipboard = await page.evaluate(() => navigator.clipboard.readText())
  const prompt = clipboard.replaceAll('\r\n', '\n') // Windows
  expect(prompt).toContain('FROM dbo.Customers')
  expect(prompt).not.toMatch(/anna|VIP/)
  expect(await page.locator('#prompt-text').textContent()).toBe(prompt)
})

test('checks the answer of a chat and puts it in the editor', async ({ page }) => {
  await write(page, "SELECT Name FROM dbo.Customers WHERE Country = 'DK' AND Phone = NULL;")
  const answer = page.getByLabel('The answer, or just the new query')

  await answer.fill('SELECT Name FROM dbo.Customers WHERE Phone IS NULL;')
  await expect(page.getByText(/Lost on the way: the filter on Country, the value DK/)).toBeVisible()

  await answer.fill(
    "Here you are:\n```sql\nSELECT Name FROM dbo.Customers WHERE Country = 'DK' AND Phone IS NULL;\n```",
  )
  await expect(page.getByText('Keeps every filter and value.')).toBeVisible()
  await page.getByRole('button', { name: 'Put it in the editor' }).click()
  await expect(page.getByText('20 of 20 checks passed')).toBeVisible()
})

test('explains what is missing without WebGPU', async ({ page }) => {
  await page.addInitScript(() => Object.defineProperty(navigator, 'gpu', { value: undefined }))
  await page.reload()
  await expect(page.getByText(/It needs WebGPU/)).toBeVisible()
})

test('shows what the fixes did on a real server', async ({ page }) => {
  const row = (name: RegExp) => page.locator('#measured').getByRole('row', { name })
  await expect(row(/Calculation on a column/)).toContainText('36× fewer pages')
  await expect(row(/Counts rows just to see/)).toContainText('None')
  await page.locator('.finding').getByText('Why it matters').nth(1).click()
  await expect(page.getByText('from 6,366 to 179 pages read')).toBeVisible()
})

test('sends the query nowhere', async ({ page, baseURL }) => {
  const outside: string[] = []
  page.on('request', (r) => {
    if (!r.url().startsWith(new URL(baseURL!).origin) || r.method() !== 'GET') outside.push(r.url())
  })
  await page.reload()
  await write(page, 'SELECT * FROM dbo.Secrets;')
  await expect(page.getByText(/of 20 checks passed/)).toBeVisible()
  await page.waitForLoadState('networkidle')
  expect(outside).toEqual([])
})

for (const colorScheme of ['light', 'dark'] as const) {
  test(`is accessible in the ${colorScheme} theme`, async ({ page }) => {
    await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' })
    await page.locator('.catalog summary').first().click()
    await page.locator('.finding summary').first().click()
    const { violations } = await new AxeBuilder({ page }).analyze()
    expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html.slice(0, 120))}`)).toEqual(
      [],
    )
  })
}

test('fits the screen', async ({ page }) => {
  await page
    .locator('.catalog details')
    .evaluateAll((all) => all.forEach((d) => ((d as HTMLDetailsElement).open = true)))
  const { scroll, client } = await page.evaluate(() => ({
    scroll: document.documentElement.scrollWidth,
    client: document.documentElement.clientWidth,
  }))
  expect(scroll).toBe(client)
})
