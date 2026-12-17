import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// During development the Vite server forwards API calls to the ASP.NET Core API,
// so the browser only ever talks to one origin and no CORS setup is needed.
// In Docker, nginx does the same job (see nginx.conf).
const apiTarget = process.env.API_URL ?? 'http://localhost:5080'

export default defineConfig({
  plugins: [react()],
  build: {
    rolldownOptions: {
      output: {
        // Libraries change far less often than our own code, so they get their own file: after a release
        // that only changes the app, browsers keep the cached libraries and download just the app again.
        codeSplitting: {
          // JavaScript only: the font's stylesheet stays in the app's CSS file, so first paint waits on one stylesheet.
          groups: [{ name: 'vendor', test: (id) => id.includes('/node_modules/') && !id.endsWith('.css') }],
        },
      },
    },
  },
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
