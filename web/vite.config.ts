/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Served from https://<user>.github.io/query-clinic/
export default defineConfig({
  base: '/query-clinic/',
  plugins: [react()],
  build: { chunkSizeWarningLimit: 7000 }, // web-llm is one large file, loaded only on request
  worker: { format: 'es' },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    css: false,
  },
})
