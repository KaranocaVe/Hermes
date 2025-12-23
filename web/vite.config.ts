/** Vite/Vitest 配置：/api 代理到后端，并定制友好错误日志。 */
import react from '@vitejs/plugin-react'
import tsconfigPaths from 'vite-tsconfig-paths'
import {defineConfig} from 'vitest/config'
import {createLogger} from 'vite'

const baseLogger = createLogger()
const backendUrl = process.env.HERMES_BACKEND_URL ?? 'http://localhost:5289'
const hermesLogger = {
    ...baseLogger,
    error(msg: string, opts?: Parameters<typeof baseLogger.error>[1]) {
        const plain = msg.replace(/\u001b\[[0-9;]*m/g, '')
        if (plain.includes('http proxy error:')) {
            const match = plain.match(/http proxy error: ([^\n]+)/)
            if (match) {
                baseLogger.warnOnce(`后端不可达（${backendUrl}）：请启动 Hermes.Server 或设置 HERMES_BACKEND_URL。`, {
                    timestamp: true,
                })
                return
            }
        }

        baseLogger.error(msg, opts)
    },
}

// https://vite.dev/config/
export default defineConfig({
    customLogger: hermesLogger,
    plugins: [react(), tsconfigPaths({projects: ['./tsconfig.app.json']})],
    server: {
        proxy: {
            '/api': {
                target: backendUrl,
                changeOrigin: true,
                secure: false,
            },
        },
    },
    preview: {
        proxy: {
            '/api': {
                target: backendUrl,
                changeOrigin: true,
                secure: false,
            },
        },
    },
    test: {
        include: ['src/**/*.{test,spec}.{ts,tsx}'],
        exclude: ['tests/e2e/**'],
        passWithNoTests: true,
        environment: 'jsdom',
        setupFiles: ['./src/setupTests.ts'],
        globals: true,
        css: true,
    },
})
