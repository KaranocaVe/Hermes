import {defineConfig, devices} from '@playwright/test'

function getNumberEnv(name: string, fallback: number) {
    const raw = process.env[name]
    if (!raw) return fallback
    const value = Number(raw)
    return Number.isFinite(value) ? value : fallback
}

function getBoolEnv(name: string, fallback = false) {
    const raw = process.env[name]
    if (!raw) return fallback
    return raw === '1' || raw.toLowerCase() === 'true' || raw.toLowerCase() === 'yes'
}

<<<<<<< Updated upstream
=======
function buildWebServerEnv() {
    const env: Record<string, string> = {
        HERMES_BACKEND_URL: process.env.HERMES_BACKEND_URL ?? 'http://localhost:5289',
        VITE_TERRAIN_TILEJSON_URL: process.env.VITE_TERRAIN_TILEJSON_URL ?? 'off',
    }

    env.VITE_REACT_QUERY_DEVTOOLS = process.env.VITE_REACT_QUERY_DEVTOOLS ?? 'off'

    const styleOverride = process.env.VITE_MAP_STYLE_URL
    if (styleOverride) {
        env.VITE_MAP_STYLE_URL = styleOverride
    } else if (getBoolEnv('HERMES_SCREENSHOT_BLANK_MAP', false)) {
        env.VITE_MAP_STYLE_URL = '/styles/blank-style.json'
    }

    return env
}

>>>>>>> Stashed changes
export default defineConfig({
    testDir: './tests/screenshots',
    fullyParallel: false,
    workers: 1,
    timeout: 180_000,
    retries: 0,
    reporter: 'list',
    use: {
        baseURL: 'http://127.0.0.1:5173',
        trace: 'off',
        video: 'off',
        screenshot: 'off',
        actionTimeout: 25_000,
        navigationTimeout: 45_000,
        locale: 'zh-CN',
        timezoneId: 'Asia/Shanghai',
        reducedMotion: 'reduce',
        ...devices['Desktop Chrome'],
        viewport: {
            width: getNumberEnv('HERMES_SCREENSHOT_WIDTH', 1920),
            height: getNumberEnv('HERMES_SCREENSHOT_HEIGHT', 1080),
        },
        deviceScaleFactor: getNumberEnv('HERMES_SCREENSHOT_DPR', 2),
        launchOptions: {
            headless: !getBoolEnv('HERMES_SCREENSHOT_HEADED', false),
        },
    },
    webServer: {
        command: 'npm run dev -- --host 127.0.0.1 --port 5173 --strictPort',
        url: 'http://127.0.0.1:5173',
<<<<<<< Updated upstream
        reuseExistingServer: true,
        env: {
            HERMES_BACKEND_URL: process.env.HERMES_BACKEND_URL ?? 'http://localhost:5289',
            VITE_MAP_STYLE_URL: '/styles/blank-style.json',
            VITE_TERRAIN_TILEJSON_URL: 'off',
        },
=======
        reuseExistingServer: getBoolEnv('HERMES_SCREENSHOT_REUSE_SERVER', false),
        env: buildWebServerEnv(),
>>>>>>> Stashed changes
    },
})
