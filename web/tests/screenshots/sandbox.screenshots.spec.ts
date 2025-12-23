/** 沙盘页截图用例：用于 UI 回归（可用 blank map 提高稳定性）。 */
import fs from 'node:fs'
import path from 'node:path'
import process from 'node:process'

import {expect, type Page, test} from '@playwright/test'

type Shot = {
    index: number
    file: string
    title: string
    route: string
    viewport: { width: number; height: number; dpr: number }
    note?: string
}

type ShotError = { step: string; error: string }

const webDir = process.cwd()
const repoRoot = path.resolve(webDir, '..')
const runDir = (() => {
    const env = process.env.HERMES_SCREENSHOT_DIR
    if (env) return path.isAbsolute(env) ? env : path.resolve(repoRoot, env)
    const ts = new Date().toISOString().replace(/[:.]/g, '-')
    return path.join(repoRoot, 'artifacts', 'report-screenshots', ts)
})()
const shotsDir = path.join(runDir, 'screenshots')
fs.mkdirSync(shotsDir, {recursive: true})

const shots: Shot[] = []
const errors: ShotError[] = []
let counter = 0

function viewportMeta(page: Page): Shot['viewport'] {
    const width = page.viewportSize()?.width ?? 0
    const height = page.viewportSize()?.height ?? 0
    const dpr = Number(process.env.HERMES_SCREENSHOT_DPR ?? '2')
    return {width, height, dpr: Number.isFinite(dpr) ? dpr : 2}
}

function pad2(n: number) {
    return String(n).padStart(2, '0')
}

async function shotViewport(page: Page, fileBase: string, title: string, note?: string) {
    counter += 1
    const file = `${pad2(counter)}-${fileBase}.png`
    const fullPath = path.join(shotsDir, file)
    await page.screenshot({path: fullPath})
    shots.push({
        index: counter,
        file,
        title,
        route: page.url(),
        viewport: viewportMeta(page),
        note,
    })
}

async function shotElement(page: Page, locator: ReturnType<Page['locator']>, fileBase: string, title: string, note?: string) {
    counter += 1
    const file = `${pad2(counter)}-${fileBase}.png`
    const fullPath = path.join(shotsDir, file)
    await locator.screenshot({path: fullPath})
    shots.push({
        index: counter,
        file,
        title,
        route: page.url(),
        viewport: viewportMeta(page),
        note,
    })
}

async function safeStep(step: string, fn: () => Promise<void>) {
    try {
        await fn()
    } catch (e) {
        const error = e instanceof Error ? e.stack ?? e.message : String(e)
        errors.push({step, error})
    }
}

async function stabilizeUi(page: Page) {
    await page.addStyleTag({
        content: `
            *, *::before, *::after { 
              transition-duration: 0s !important;
              transition-delay: 0s !important;
              animation-duration: 0s !important;
              animation-delay: 0s !important;
              caret-color: transparent !important;
            }
        `,
    })
}

async function openSqlDrawerByShortcut(page: Page) {
    const mod = process.platform === 'darwin' ? 'Meta' : 'Control'
    await page.keyboard.down(mod)
    await page.keyboard.press('l')
    await page.keyboard.up(mod)
}

async function waitForMapStyleLoaded(page: Page) {
    await page.waitForFunction(
        () => {
            const map = (window as any).__hermes_map as any
            if (!map || typeof map.isStyleLoaded !== 'function') return false
            return map.isStyleLoaded() === true
        },
        null,
        {timeout: 45_000},
    )
}

async function waitForBasemapReady(page: Page) {
    const blankMap = (() => {
        const raw = process.env.HERMES_SCREENSHOT_BLANK_MAP
        if (!raw) return false
        return raw === '1' || raw.toLowerCase() === 'true' || raw.toLowerCase() === 'yes'
    })()
    if (blankMap) return

    await page.waitForFunction(
        () => {
            const map = (window as any).__hermes_map as any
            if (!map) return false
            if (typeof map.isStyleLoaded === 'function' && map.isStyleLoaded() !== true) return false

            try {
                const style = typeof map.getStyle === 'function' ? map.getStyle() : null
                const sources = (style?.sources ?? {}) as Record<string, unknown>
                if (Object.keys(sources).length === 0) return false
            } catch {
                return false
            }

            const tilesLoaded = typeof map.areTilesLoaded === 'function' ? (map.areTilesLoaded() as boolean) : true
            const loaded = typeof map.loaded === 'function' ? (map.loaded() as boolean) : true
            return tilesLoaded && loaded
        },
        null,
        {timeout: 90_000},
    )
}

async function findClickableRoutePoint(page: Page) {
    return await page
        .waitForFunction(() => {
            const map = (window as any).__hermes_map as any
            if (!map) return null

            const container = map.getContainer?.() as HTMLElement | undefined
            if (!container) return null
            const rect = container.getBoundingClientRect()

            try {
                const features = map.queryRenderedFeatures({layers: ['routes-line']})
                for (const f of features) {
                    const itemId = Number(f?.properties?.itemId)
                    if (!Number.isFinite(itemId)) continue

                    const coords = f?.geometry?.coordinates as unknown
                    if (!Array.isArray(coords) || coords.length < 2) continue

                    const step = Math.max(1, Math.floor((coords.length - 1) / 10))
                    for (let i = 0; i < coords.length - 1; i += step) {
                        const a = coords[i] as unknown
                        const b = coords[i + 1] as unknown
                        if (!Array.isArray(a) || a.length < 2) continue
                        if (!Array.isArray(b) || b.length < 2) continue

                        const aLng = a[0]
                        const aLat = a[1]
                        const bLng = b[0]
                        const bLat = b[1]
                        if (typeof aLng !== 'number' || typeof aLat !== 'number') continue
                        if (typeof bLng !== 'number' || typeof bLat !== 'number') continue

                        const lng = (aLng + bLng) / 2
                        const lat = (aLat + bLat) / 2

                        const projected = map.project([lng, lat])
                        const cx = Math.round(projected.x)
                        const cy = Math.round(projected.y)
                        const x = Math.round(rect.left + cx)
                        const y = Math.round(rect.top + cy)
                        const el = document.elementFromPoint(x, y)
                        if (!el || !container.contains(el)) continue

                        const blockers = map.queryRenderedFeatures([cx, cy], {layers: ['nodes-circle', 'vehicles-circle']})
                        if (blockers.length > 0) continue

                        const hits = map.queryRenderedFeatures([cx, cy], {layers: ['routes-line']})
                        if (!hits.some((hit: any) => Number(hit?.properties?.itemId) === itemId)) continue
                        return {x, y, itemId}
                    }
                }
                return null
            } catch {
                return null
            }
        }, null, {timeout: 45_000})
        .then((h) => h.jsonValue() as Promise<{ x: number; y: number; itemId: number }>)
}

async function findHoverVehiclePoint(page: Page) {
    return await page
        .waitForFunction(() => {
            const map = (window as any).__hermes_map as any
            if (!map) return null

            const container = map.getContainer?.() as HTMLElement | undefined
            if (!container) return null
            const rect = container.getBoundingClientRect()

            try {
                const features = map.queryRenderedFeatures({layers: ['vehicles-circle']})
                for (const f of features) {
                    const coords = f?.geometry?.coordinates as unknown
                    if (!Array.isArray(coords) || coords.length < 2) continue
                    const lng = coords[0]
                    const lat = coords[1]
                    if (typeof lng !== 'number' || typeof lat !== 'number') continue

                    const projected = map.project([lng, lat])
                    const x = Math.round(rect.left + projected.x)
                    const y = Math.round(rect.top + projected.y)
                    const el = document.elementFromPoint(x, y)
                    if (!el || !container.contains(el)) continue

                    const vehicleId = Number(f?.properties?.id)
                    if (!Number.isFinite(vehicleId)) continue
                    return {x, y, vehicleId}
                }
                return null
            } catch {
                return null
            }
        }, null, {timeout: 45_000})
        .then((h) => h.jsonValue() as Promise<{ x: number; y: number; vehicleId: number }>)
}

test.afterAll(() => {
    const manifest = {
        createdAt: new Date().toISOString(),
        runDir,
        shotsDir,
        env: {
            HERMES_BACKEND_URL: process.env.HERMES_BACKEND_URL ?? null,
            HERMES_SCREENSHOT_WIDTH: process.env.HERMES_SCREENSHOT_WIDTH ?? null,
            HERMES_SCREENSHOT_HEIGHT: process.env.HERMES_SCREENSHOT_HEIGHT ?? null,
            HERMES_SCREENSHOT_DPR: process.env.HERMES_SCREENSHOT_DPR ?? null,
        },
        shots,
        errors,
    }
    fs.writeFileSync(path.join(runDir, 'manifest.json'), JSON.stringify(manifest, null, 2), 'utf-8')

    const lines: string[] = []
    lines.push(`# Hermes UI 截图清单`)
    lines.push(``)
    lines.push(`- 目录：\`${shotsDir}\``)
    lines.push(`- 生成时间：${manifest.createdAt}`)
    if (errors.length > 0) lines.push(`- 警告：有 ${errors.length} 个步骤失败（见 manifest.json）`)
    lines.push(``)
    lines.push(`| # | 文件 | 标题 | 备注 |`)
    lines.push(`|---:|---|---|---|`)
    for (const s of shots) {
        lines.push(`| ${s.index} | ${s.file} | ${s.title} | ${s.note ?? ''} |`)
    }
    fs.writeFileSync(path.join(runDir, 'index.md'), lines.join('\n'), 'utf-8')
})

test.describe.configure({mode: 'serial'})

test('capture report screenshots', async ({page}) => {
    test.setTimeout(600_000)

    await page.goto('/sandbox')
    await expect(page.getByTestId('scenario-trigger')).toBeVisible({timeout: 30_000})
    await stabilizeUi(page)

    await safeStep('screenshot: sandbox initial', async () => {
        await shotViewport(page, 'sandbox-initial', '沙盘页（初始）', '未加载场景')
    })

    let scenarioLoaded = true
    await safeStep('load scenario', async () => {
        await page.getByTestId('scenario-trigger').click()
        await expect(page.getByTestId('scenario-picker')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'scenario-picker', '场景选择器（打开）')
        await page.getByTestId('scenario-item-1').click()
        await expect(page.getByTestId('btn-start-pause')).toBeEnabled({timeout: 60_000})
    })
    if (errors.some((e) => e.step === 'load scenario')) scenarioLoaded = false

    if (!scenarioLoaded) {
        await safeStep('offline-only: sql drawer', async () => {
            await openSqlDrawerByShortcut(page)
            await expect(page.getByTestId('sql-drawer')).toBeVisible({timeout: 10_000})
            await shotViewport(page, 'sql-drawer-offline', 'SQL 控制台（离线）', '后端不可用时的 UI 也可用于报告')
        })
        return
    }

    await safeStep('wait map ready', async () => {
        await waitForMapStyleLoaded(page)
        await waitForBasemapReady(page)
        await expect(page.getByTestId('kpi-row')).toBeVisible({timeout: 30_000})
    })

    await safeStep('screenshot: sandbox loaded', async () => {
        await shotViewport(page, 'sandbox-loaded', '沙盘页（场景已加载）')
    })

    await safeStep('open hud panels', async () => {
        await page.getByTestId('toggle-entities').click()
        await page.getByTestId('toggle-actions').click()
        await page.getByTestId('toggle-timeline').click()
        await expect(page.getByTestId('panel-entities')).toBeVisible({timeout: 10_000})
        await expect(page.getByTestId('actions-tabs')).toBeVisible({timeout: 10_000})
        await expect(page.getByText('时间线')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'hud-panels-open', 'HUD：实体/操作/时间线面板全开')
    })

    await safeStep('entities: items list + inspector', async () => {
        await page.getByTestId('entities-tab-items').click()
        await expect(page.getByTestId('entity-item-1001')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'entities-items', '实体面板：物品列表')

        await page.getByTestId('entity-item-1001').click()
        await expect(page.getByTestId('entity-inspector')).toContainText('物品 #1001', {timeout: 10_000})
        await shotViewport(page, 'entity-inspector-item', '实体检查器：物品 #1001')
    })

    await safeStep('entities: plan tree', async () => {
        await page.getByTestId('entities-tab-plans').click()
        await expect(page.getByTestId('plan-tree')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'plan-tree', '实体面板：运力/策略计划树')
    })

    await safeStep('actions: events tab + trigger', async () => {
        await page.getByTestId('actions-tab-events').click()
        await expect(page.getByTestId('event-card-2001')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'actions-events', '操作面板：事件列表')

        await page.getByTestId('event-trigger-2001').click()
        await expect(page.getByTestId('event-card-2001')).toHaveAttribute('data-active', 'true', {timeout: 10_000})
        await shotViewport(page, 'event-2001-active', '事件：触发 #2001（激活）')
    })

    await safeStep('actions: snapshots tab', async () => {
        await page.getByTestId('actions-tab-snapshots').click()
        await expect(page.getByTestId('snapshot-create')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'actions-snapshots', '操作面板：快照（时间旅行）')

        await page.getByTestId('snapshot-create').click()
        const snapshotRow = page.locator('[data-testid^="snapshot-row-"]').first()
        await expect(snapshotRow).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'snapshot-created', '快照：创建成功')
    })

    await safeStep('actions: demo tab', async () => {
        await page.getByTestId('actions-tab-demo').click()
        await expect(page.getByTestId('dispatch-settings')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'actions-demo', '操作面板：演示（预设/参数）')
        await shotElement(page, page.getByTestId('dispatch-settings'), 'dispatch-settings', '演示：派单参数（局部）')
    })

    await safeStep('sql drawer: query + result', async () => {
        await openSqlDrawerByShortcut(page)
        await expect(page.getByTestId('sql-drawer')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'sql-drawer', 'SQL 控制台（Drawer）')

        await page.getByTestId('sql-input').fill('SELECT id,title FROM items ORDER BY id LIMIT 5;')
        await page.getByTestId('sql-run').click()
        await expect(page.getByTestId('sql-result-table')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'sql-result', 'SQL 查询结果表格')

        await page.getByTestId('sql-close').click()
        await expect(page.locator('[data-testid="sql-drawer"]')).toHaveCount(0)
    })

    await safeStep('replay drawer: enter replay', async () => {
        for (let i = 0; i < 6; i++) {
            await page.getByTestId('btn-step').click()
        }

        await page.getByTestId('open-replay').click()
        await expect(page.getByTestId('replay-drawer')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'replay-drawer', '回放控制台（Drawer）')

        await page.getByTestId('replay-vehicle-trigger').click()
        await page.getByTestId('replay-vehicle-101').click()
        await page.getByTestId('replay-enter').click()
        await expect(page.getByTestId('replay-slider')).toBeEnabled({timeout: 15_000})
        await shotViewport(page, 'replay-entered', '回放：进入并出现时间轴')
        await page.getByTestId('replay-close').click()
        await expect(page.locator('[data-testid="replay-drawer"]')).toHaveCount(0)

        await expect(page.getByTestId('btn-exit-replay')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'replay-overlay', '回放：回放模式（地图覆盖层）')
        await page.getByTestId('btn-exit-replay').click()
        await expect(page.locator('[data-testid="btn-exit-replay"]')).toHaveCount(0, {timeout: 15_000})
    })

    await safeStep('speed menu', async () => {
        await page.getByTestId('speed-trigger').click()
        await shotViewport(page, 'speed-menu', '时间倍速菜单（打开）')
        await page.getByTestId('speed-option-2').click()
        await expect(page.getByTestId('last-event')).toContainText('已设置倍速', {timeout: 10_000})
    })

    await safeStep('map: click route selects item', async () => {
        await page.getByTestId('toggle-entities').click()
        await page.getByTestId('toggle-actions').click()
        await page.getByTestId('toggle-timeline').click()

        await expect(page.getByTestId('map-root')).toBeVisible({timeout: 10_000})
        const clickInfo = await findClickableRoutePoint(page)
        await page.mouse.click(clickInfo.x, clickInfo.y)
        await expect(page.getByTestId('entity-inspector')).toContainText(`物品 #${clickInfo.itemId}`, {timeout: 10_000})
        await shotViewport(page, 'map-click-route', '地图交互：点击路线 → 选中物品', `物品 #${clickInfo.itemId}`)
    })

    await safeStep('map: hover vehicle tooltip', async () => {
        const hoverInfo = await findHoverVehiclePoint(page)
        await page.mouse.move(hoverInfo.x, hoverInfo.y)
        await expect(page.getByTestId('map-hover-tooltip')).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'map-hover-tooltip', '地图交互：悬停车辆 → Tooltip', `车辆 #${hoverInfo.vehicleId}`)
    })

    await safeStep('map: box select road closure', async () => {
        await expect(page.getByTestId('btn-start-pause')).toBeEnabled({timeout: 10_000})
        await page.getByTestId('btn-start-pause').click()
        await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', {timeout: 10_000})

        await expect(page.getByTestId('map-root')).toBeVisible({timeout: 30_000})
        const mapBox = await page.getByTestId('map-root').boundingBox()
        if (!mapBox) throw new Error('Map root bounding box missing')

        const clamp = (value: number, min: number, max: number) => Math.max(min, Math.min(max, value))
        const sx = Math.round(mapBox.x + mapBox.width * 0.6)
        const sy = Math.round(mapBox.y + mapBox.height * 0.55)
        const ex = Math.round(clamp(sx + 240, mapBox.x + 30, mapBox.x + mapBox.width - 30))
        const ey = Math.round(clamp(sy + 180, mapBox.y + 30, mapBox.y + mapBox.height - 30))

        await page.getByTestId('toggle-box-closure').click()
        await expect(page.getByTestId('toggle-box-closure')).toHaveAttribute('aria-pressed', 'true')

        await page.mouse.move(sx, sy)
        await page.mouse.down()
        await page.mouse.move(ex, ey, {steps: 10})
        await expect(page.locator('[data-testid="map-box-select-rect"]')).toHaveCount(1, {timeout: 5_000})
        await shotViewport(page, 'map-box-select', '地图交互：框选封路（拖拽中）')
        await page.mouse.up()

        await expect(page.getByTestId('toggle-box-closure')).toHaveAttribute('aria-pressed', 'false', {timeout: 10_000})
        await shotViewport(page, 'map-box-select-created', '地图交互：框选封路（创建后）')
    })

    await safeStep('responsive: narrow viewport', async () => {
        await page.setViewportSize({width: 1100, height: 720})
        await expect(page.getByTestId('scenario-trigger')).toBeVisible({timeout: 10_000})
        await page.getByTestId('toggle-entities').click()
        await page.getByTestId('toggle-actions').click()
        await shotViewport(page, 'responsive-1100w', '响应式：窄屏（1100×720）')
    })

    await safeStep('not found page', async () => {
        await page.setViewportSize({width: 1920, height: 1080})
        await page.goto('/nope')
        await expect(page.getByRole('heading', {name: '页面不存在'})).toBeVisible({timeout: 10_000})
        await shotViewport(page, 'not-found', '404 页面')
    })
})
