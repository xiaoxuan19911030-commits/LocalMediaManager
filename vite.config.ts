import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { execSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { fileURLToPath, URL } from 'node:url'

const projectVersion = readFileSync(new URL('./VERSION', import.meta.url), 'utf8').trim()
const gitCommit = () => {
  if (process.env.RELEASE_GIT_SHA) return process.env.RELEASE_GIT_SHA
  try {
    return execSync('git rev-parse HEAD', { stdio: ['ignore', 'pipe', 'ignore'] }).toString().trim() || 'unknown'
  } catch {
    return 'unknown'
  }
}

export default defineConfig({
  base: process.env.VITE_LMM_WEB_BASE || '/',
  plugins: [react()],
  define: {
    'import.meta.env.VITE_LMM_VERSION': JSON.stringify(projectVersion || 'unknown'),
    'import.meta.env.VITE_LMM_COMMIT': JSON.stringify(gitCommit()),
    'import.meta.env.VITE_LMM_REVISION': JSON.stringify(gitCommit()),
    'import.meta.env.VITE_LMM_BUILD_TIME': JSON.stringify(new Date().toLocaleString()),
  },
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: {
    port: 1420,
    strictPort: true,
  },
  clearScreen: false,
})

