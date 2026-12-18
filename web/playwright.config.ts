import { defineConfig, devices } from '@playwright/test'

const port = 4192

export default defineConfig({
  testDir: 'e2e',
  fullyParallel: true,
  workers: process.env.CI ? 2 : 6, // every test starts .NET in a fresh browser
  forbidOnly: !!process.env.CI,
  reporter: process.env.CI ? 'github' : 'list',
  use: {
    baseURL: `http://localhost:${port}/query-clinic/`,
    contextOptions: { reducedMotion: 'reduce' }, // smooth scrolling only makes the clicks wait
  },
  webServer: {
    command: `npm run build && npm run preview -- --port ${port} --strictPort`,
    url: `http://localhost:${port}/query-clinic/`,
    timeout: 120_000,
  },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'], channel: 'chromium' } },
    { name: 'phone', use: { ...devices['Pixel 7'], channel: 'chromium' } },
  ],
})
