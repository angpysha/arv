import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// Node global, typed locally so the web tsconfig needs no @types/node.
declare const process: { env: Record<string, string | undefined> }

// Dev only: `npm run dev` proxies /api to a running `arv serve` (port from ARV_PORT, default 7878).
// The daemon checks Host and Origin (specs/003-daemon-api/contracts/rest-api.md), so both are rewritten.
const daemonPort = Number(process.env.ARV_PORT ?? '7878')
const daemon = `http://127.0.0.1:${daemonPort}`

export default defineConfig({
  plugins: [react(), tailwindcss()],
  // Absolute asset paths: screens have deep URLs (/reviews/r_12?round=2) served by the SPA fallback.
  base: '/',
  build: {
    outDir: 'dist',
    emptyOutDir: true,
  },
  server: {
    proxy: {
      '/api': {
        target: daemon,
        changeOrigin: true,
        // The browser sends the dev server's Origin; the daemon only accepts its own (else 403).
        headers: { origin: daemon },
      },
    },
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
})
