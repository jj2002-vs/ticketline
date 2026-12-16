import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// During development the Vite server forwards API calls to the ASP.NET Core API,
// so the browser only ever talks to one origin and no CORS setup is needed.
// In Docker, nginx does the same job (see nginx.conf).
const apiTarget = process.env.API_URL ?? 'http://localhost:5080'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': apiTarget,
      '/health': apiTarget,
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
  },
})
