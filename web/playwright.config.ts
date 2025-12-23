/** Playwright E2E 配置：启动本地 Vite，并指向后端代理（/api）。 */
import {defineConfig, devices} from '@playwright/test'

export default defineConfig({
    testDir: './tests/e2e',
    fullyParallel: true,
    timeout: 60_000,
    retries: process.env.CI ? 2 : 0,
    reporter: 'list',
    use: {
        baseURL: 'http://127.0.0.1:5173',
        trace: 'on-first-retry',
        ...devices['Desktop Chrome'],
    },
    webServer: {
        command: 'npm run dev -- --host 127.0.0.1 --port 5173 --strictPort',
        url: 'http://127.0.0.1:5173',
        reuseExistingServer: !process.env.CI,
        env: {
            HERMES_BACKEND_URL: process.env.HERMES_BACKEND_URL ?? 'http://localhost:5289',
            VITE_MAP_STYLE_URL: '/styles/blank-style.json',
            VITE_TERRAIN_TILEJSON_URL: 'off',
        },
    },
})
