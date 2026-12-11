import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { fileURLToPath } from 'node:url'

export default defineConfig({
  plugins: [react()],

  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': 'http://localhost:5000',
    },
  },

  build: {
    rolldownOptions: {
      input: {
        employee: fileURLToPath(new URL('./index.html', import.meta.url)),
        hr: fileURLToPath(new URL('./hr/index.html', import.meta.url)),
      },
    },
  },
})