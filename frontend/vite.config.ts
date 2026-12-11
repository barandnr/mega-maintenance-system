import { readFileSync } from 'node:fs'
import { Agent } from 'node:https'
import { fileURLToPath, URL } from 'node:url'
import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig(({ mode }) => {
  const environment = loadEnv(mode, process.cwd(), 'MEGA_')
  const pilotBackend = mode === 'development' ? environment.MEGA_PILOT_BACKEND_URL : undefined
  const backend = pilotBackend || environment.MEGA_BACKEND_URL || 'http://localhost:5202'
  const backendUrl = new URL(backend)
  const tlsPfx = process.env.MEGA_DEV_HTTPS_PFX
  const backendCa = process.env.MEGA_DEV_BACKEND_CA
  if (pilotBackend && (backendUrl.protocol !== 'https:' || !['localhost', '127.0.0.1', '[::1]'].includes(backendUrl.hostname) ||
      backendUrl.pathname !== '/' || backendUrl.username || backendUrl.password || backendUrl.search || backendUrl.hash)) {
    throw new Error('The pilot backend must use a local HTTPS origin.')
  }
  if (backendUrl.protocol === 'https:' && !tlsPfx) {
    throw new Error('An HTTPS backend requires HTTPS on the Vite development server.')
  }

  return {
    plugins: [react(), tailwindcss()],
    resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
    server: {
      host: 'localhost',
      port: 5173,
      strictPort: true,
      https: tlsPfx ? { pfx: readFileSync(tlsPfx), passphrase: process.env.MEGA_DEV_HTTPS_PASSWORD } : undefined,
      proxy: {
        '/api': {
          target: backend,
          changeOrigin: false,
          agent: backendCa ? new Agent({ ca: readFileSync(backendCa) }) : undefined,
        },
      },
    },
  }
})
