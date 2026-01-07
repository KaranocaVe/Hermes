/** 沙盘页 E2E：覆盖加载场景、运行/暂停、事件触发与重算路线等链路。 */
import {expect, type Page, test} from '@playwright/test'

test.describe.configure({mode: 'serial'})

function installConsoleGuard(page: Page) {
    const problems: string[] = []
    const stripAnsi = (value: string) => value.replace(/\u001b\[[0-9;]*m/g, '')
    const isIgnorableWarning = (text: string) => {
        const plain = stripAnsi(text)
        if (plain.includes('[HeroUI]')) return true
        if (plain.includes('crbug.com/242999')) return true
        if (plain.includes('Automatic fallback to software WebGL has been deprecated')) return true
        if (plain.includes('GL Driver Message') && plain.includes('ReadPixels')) return true
        return false
    }

    page.on('pageerror', (e) => {
        problems.push(`pageerror: ${e.message}`)
    })
    page.on('console', (m) => {
        const text = m.text()
        if (m.type() === 'error') problems.push(`console.error: ${text}`)
        if (m.type() === 'warning' && !isIgnorableWarning(text)) problems.push(`console.warn: ${text}`)
        if (text.includes('If you do not provide a visible label')) problems.push(text)
        if (text.includes('cannot be a descendant')) problems.push(text)
        if (text.includes('hydration error')) problems.push(text)
    })
    return () => problems
}

async function openSqlDrawerByShortcut(page: Page) {
    const mod = process.platform === 'darwin' ? 'Meta' : 'Control'
    await page.keyboard.down(mod)
    await page.keyboard.press('l')
    await page.keyboard.up(mod)
}

async function loadChengduScenarioOrSkip(page: Page) {
    const scenarioTrigger = page.getByTestId('scenario-trigger')
    try {
        await expect(scenarioTrigger).toBeEnabled({timeout: 5_000})
    } catch {
        test.skip(true, 'Backend not running or /api/scenarios unavailable')
    }

    await scenarioTrigger.click()
    const scenarioItem = page.getByTestId('scenario-item-1')
    try {
        await expect(scenarioItem).toBeVisible({timeout: 5_000})
    } catch {
        test.skip(true, 'Backend not running or /api/scenarios unavailable')
    }

    await scenarioItem.click()

    await expect(page.getByTestId('btn-start-pause')).toBeEnabled({timeout: 30_000})
}

test('renders HUD and opens SQL drawer', async ({page}) => {
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')
    await expect(page.getByTestId('scenario-trigger')).toBeVisible()

    await openSqlDrawerByShortcut(page)
    await expect(page.getByTestId('sql-drawer')).toBeVisible()
    await page.getByTestId('sql-input').fill('SELECT 1;')
    await page.getByTestId('sql-close').click()
    await expect(page.locator('[data-testid="sql-drawer"]')).toHaveCount(0)

    await page.getByTestId('open-replay').click()
    await expect(page.getByTestId('replay-drawer')).toBeVisible()
    await page.getByTestId('replay-close').click()
    await expect(page.locator('[data-testid="replay-drawer"]')).toHaveCount(0)

    expect(getProblems()).toEqual([])
})

test('happy path (requires backend running)', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    const getRenderedLayerCounts = async () =>
        await page.evaluate(() => {
            const map = (window as any).__hermes_map as any
            if (!map) return {ready: false as const, reason: 'missing-map' as const}

            const layerIds = ['vehicles-circle', 'routes-line', 'eventAreas-fill'] as const
            const styleLoaded = typeof map.isStyleLoaded === 'function' ? (map.isStyleLoaded() as boolean) : null
            const counts: Record<string, number | string> = {}
            for (const layerId of layerIds) {
                try {
                    counts[layerId] = map.queryRenderedFeatures({layers: [layerId]}).length as number
                } catch (e) {
                    counts[layerId] = `error:${(e as any)?.message ?? String(e)}`
                }
            }

            return {
                ready: true as const,
                styleLoaded,
                zoom: typeof map.getZoom === 'function' ? map.getZoom() : null,
                center: typeof map.getCenter === 'function' ? map.getCenter() : null,
                layers: Object.fromEntries(layerIds.map((id) => [id, !!map.getLayer(id)])),
                sources: {
                    vehicles: !!map.getSource('vehicles'),
                    routes: !!map.getSource('routes'),
                    eventAreas: !!map.getSource('eventAreas'),
                },
                counts,
            }
        })

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map || typeof map.isStyleLoaded !== 'function') return 0
                    if (!map.isStyleLoaded()) return 0
                    try {
                        return map.queryRenderedFeatures({layers: ['nodes-circle']}).length as number
                    } catch {
                        return 0
                    }
                }),
            {timeout: 15_000, intervals: [200, 400, 800]},
        )
        .toBeGreaterThan(0)

    await expect(page.getByTestId('kpi-row')).toBeVisible({timeout: 20_000})

    const beforePositions = await page.evaluate(async () => {
        const res = await fetch('/api/vehicles')
        if (!res.ok) return null
        const list = (await res.json()) as Array<{ id: number; lng: number; lat: number }>
        return list.map((v) => ({id: v.id, lng: v.lng, lat: v.lat}))
    })

    await page.getByTestId('btn-start-pause').click()
    await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', {timeout: 10_000})

    const simTime = page.getByTestId('sim-time')
    await expect(simTime).toBeVisible({timeout: 10_000})
    const before = await simTime.innerText()
    await expect
        .poll(async () => await simTime.innerText(), {timeout: 10_000, intervals: [250, 500, 800]})
        .not.toBe(before)

    await expect(page.getByTestId('last-event')).toContainText('沙盘开始运行')

    if (beforePositions) {
        await expect
            .poll(
                async () => {
                    const after = await page.evaluate(async () => {
                        const res = await fetch('/api/vehicles')
                        if (!res.ok) return null
                        const list = (await res.json()) as Array<{ id: number; lng: number; lat: number }>
                        return list.map((v) => ({id: v.id, lng: v.lng, lat: v.lat}))
                    })
                    if (!after) return false

                    const map = new Map(beforePositions.map((v) => [v.id, v]))
                    return after.some((v) => {
                        const b = map.get(v.id)
                        if (!b) return false
                        const d = Math.abs(v.lng - b.lng) + Math.abs(v.lat - b.lat)
                        return d > 1e-5
                    })
                },
                {timeout: 15_000, intervals: [300, 600, 900]},
            )
            .toBe(true)
    }

    try {
        await expect
            .poll(async () => {
                const meta = await getRenderedLayerCounts()
                if (!meta.ready) return false
                const toCount = (value: unknown) => (typeof value === 'number' && Number.isFinite(value) ? value : 0)
                const vehicles = toCount(meta.counts['vehicles-circle'])
                const routes = toCount(meta.counts['routes-line'])
                const areas = toCount(meta.counts['eventAreas-fill'])
                return vehicles > 0 && routes > 0 && areas > 0
            }, {timeout: 30_000, intervals: [250, 500, 900]})
            .toBe(true)
    } catch (e) {
        const meta = await getRenderedLayerCounts()
        throw new Error(
            `Expected map layers to render (vehicles/routes/eventAreas).\n` +
            `Counts: ${JSON.stringify(meta, null, 2)}\n` +
            `Original: ${(e as Error).message}`,
        )
    }

    expect(getProblems()).toEqual([])
})

test('map interaction: click route selects item', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('btn-start-pause').click()
    await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', {timeout: 10_000})

    const clickInfo = await page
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
        }, null, {timeout: 30_000})
        .then((h) => h.jsonValue() as Promise<{ x: number; y: number; itemId: number }>)

    await page.mouse.click(clickInfo.x, clickInfo.y)

    await expect(page.getByTestId('entity-inspector')).toContainText(`物品 #${clickInfo.itemId}`, {timeout: 10_000})

    expect(getProblems()).toEqual([])
})

test('map interaction: box select creates road closure', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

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

    const beforeAreas = await page.evaluate(() => {
        const map = (window as any).__hermes_map as any
        if (!map) return 0
        try {
            return map.queryRenderedFeatures({layers: ['eventAreas-fill']}).length as number
        } catch {
            return 0
        }
    })

    const beforeClosures = await page.evaluate(async () => {
        const res = await fetch('/api/network-events')
        if (!res.ok) return 0
        const list = (await res.json()) as Array<{ name: string }>
        return list.filter((e) => typeof e?.name === 'string' && e.name.includes('框选封路')).length
    })

    await page.getByTestId('toggle-box-closure').click()
    await expect(page.getByTestId('toggle-box-closure')).toHaveAttribute('aria-pressed', 'true')

    const createResponse = page.waitForResponse(
        (res) =>
            res.request().method() === 'POST' &&
            res.url().includes('/api/network-events/box/road-closure') &&
            res.status() === 200,
        {timeout: 30_000},
    )

    await page.mouse.move(sx, sy)
    await page.mouse.down()
    await page.mouse.move(ex, ey, {steps: 10})
    await expect(page.locator('[data-testid="map-box-select-rect"]')).toHaveCount(1, {timeout: 5_000})
    const rectSize = await page.evaluate(() => {
        const el = document.querySelector('[data-testid="map-box-select-rect"]') as HTMLElement | null
        if (!el) return null
        const cs = window.getComputedStyle(el)
        return {width: Number.parseFloat(cs.width), height: Number.parseFloat(cs.height)}
    })
    expect(rectSize?.width ?? 0).toBeGreaterThan(8)
    expect(rectSize?.height ?? 0).toBeGreaterThan(8)
    await page.mouse.up()

    const createJson = await createResponse.then((r) => r.json())
    expect(createJson).toMatchObject({eventId: expect.any(Number)})

    await expect(page.locator('[data-testid="map-box-select-rect"]')).toHaveCount(0, {timeout: 5_000})
    await expect(page.getByTestId('toggle-box-closure')).toHaveAttribute('aria-pressed', 'false', {timeout: 10_000})

    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/network-events')
                    if (!res.ok) return 0
                    const list = (await res.json()) as Array<{ name: string }>
                    return list.filter((e) => typeof e?.name === 'string' && e.name.includes('框选封路')).length
                }),
            {timeout: 30_000, intervals: [250, 500, 900]},
        )
        .toBeGreaterThan(beforeClosures)

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map) return 0
                    try {
                        return map.queryRenderedFeatures({layers: ['eventAreas-fill']}).length as number
                    } catch {
                        return 0
                    }
                }),
            {timeout: 30_000, intervals: [250, 500, 900]},
        )
        .toBeGreaterThan(beforeAreas)

    const created = await page.evaluate(async () => {
        const res = await fetch('/api/network-events')
        if (!res.ok) return null
        return (await res.json()) as Array<{ id: number; name: string; eventType: string; active: boolean }>
    })

    expect(created?.some((e) => e.active && e.eventType === 'RoadClosure' && e.name.includes('框选封路'))).toBe(true)
    expect(getProblems()).toEqual([])
})

test('map interaction: pick start/end computes ad-hoc route', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map || typeof map.isStyleLoaded !== 'function') return 0
                    if (!map.isStyleLoaded()) return 0
                    try {
                        return map.queryRenderedFeatures({layers: ['nodes-circle']}).length as number
                    } catch {
                        return 0
                    }
                }),
            {timeout: 15_000, intervals: [200, 400, 800]},
        )
        .toBeGreaterThan(0)

    await page.getByTestId('toggle-ad-hoc-route').click()
    await expect(page.getByTestId('toggle-ad-hoc-route')).toHaveAttribute('aria-pressed', 'true')

    const clickPoints = await page
        .waitForFunction(() => {
            const map = (window as any).__hermes_map as any
            if (!map || typeof map.isStyleLoaded !== 'function' || !map.isStyleLoaded()) return null

            const container = map.getContainer?.() as HTMLElement | undefined
            if (!container) return null
            const rect = container.getBoundingClientRect()

            try {
                const features = map.queryRenderedFeatures({layers: ['nodes-circle']}) as any[]
                const candidates: Array<{ x: number; y: number; lng: number; lat: number }> = []
                const seen = new Set<string>()

                for (const f of features) {
                    const coords = f?.geometry?.coordinates as unknown
                    if (!Array.isArray(coords) || coords.length < 2) continue
                    const lng = coords[0]
                    const lat = coords[1]
                    if (typeof lng !== 'number' || typeof lat !== 'number') continue

                    const key = `${lng.toFixed(6)},${lat.toFixed(6)}`
                    if (seen.has(key)) continue
                    seen.add(key)

                    const projected = map.project([lng, lat])
                    const x = Math.round(rect.left + projected.x)
                    const y = Math.round(rect.top + projected.y)
                    const el = document.elementFromPoint(x, y)
                    if (!el || !container.contains(el)) continue

                    candidates.push({x, y, lng, lat})
                    if (candidates.length >= 20) break
                }

                if (candidates.length < 2) return null

                let bestA = candidates[0]
                let bestB = candidates[1]
                let bestDist = -1
                for (let i = 0; i < candidates.length; i++) {
                    for (let j = i + 1; j < candidates.length; j++) {
                        const a = candidates[i]
                        const b = candidates[j]
                        const dx = a.x - b.x
                        const dy = a.y - b.y
                        const d = dx * dx + dy * dy
                        if (d > bestDist) {
                            bestDist = d
                            bestA = a
                            bestB = b
                        }
                    }
                }

                return {start: bestA, end: bestB}
            } catch {
                return null
            }
        }, null, {timeout: 30_000})
        .then((h) => h.jsonValue() as Promise<{ start: { x: number; y: number }; end: { x: number; y: number } }>)

    await page.mouse.click(clickPoints.start.x, clickPoints.start.y)

    const routeResponse = page.waitForResponse(
        (res) => res.request().method() === 'POST' && res.url().includes('/api/sandbox/ad-hoc-route') && res.status() === 200,
        {timeout: 30_000},
    )
    await page.mouse.click(clickPoints.end.x, clickPoints.end.y)

    const routeJson = await routeResponse.then((r) => r.json())
    expect(routeJson).toMatchObject({planType: expect.any(String), polyline: expect.any(Array)})
    expect((routeJson as any).polyline.length).toBeGreaterThan(1)

    await expect(page.getByTestId('toggle-ad-hoc-route')).toHaveAttribute('aria-pressed', 'false', {timeout: 10_000})

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map) return 0
                    try {
                        return map.queryRenderedFeatures({layers: ['adHocRoute-line']}).length as number
                    } catch {
                        return 0
                    }
                }),
            {timeout: 20_000, intervals: [250, 500, 900]},
        )
        .toBeGreaterThan(0)

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map) return 0
                    try {
                        return map.queryRenderedFeatures({layers: ['adHocRoutePoints-circle']}).length as number
                    } catch {
                        return 0
                    }
                }),
            {timeout: 20_000, intervals: [250, 500, 900]},
        )
        .toBeGreaterThanOrEqual(2)

    expect(getProblems()).toEqual([])
})

test('entities: plan tree renders and selects item', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-entities').click()
    await expect(page.getByTestId('entities-card')).toBeVisible({timeout: 10_000})

    await page.getByTestId('entities-tab-plans').click()
    await expect(page.getByTestId('plan-tree')).toBeVisible({timeout: 15_000})

    await page.getByTestId('plan-node-FASTEST').click()
    await expect(page.getByTestId('plan-bucket-FASTEST-P0')).toBeVisible({timeout: 10_000})

    await page.getByTestId('plan-bucket-FASTEST-P0').click()
    await expect(page.getByTestId('plan-item-1001')).toBeVisible({timeout: 10_000})

    await page.getByTestId('plan-item-1001').click()
    await expect(page.getByTestId('entity-inspector')).toContainText('物品 #1001', {timeout: 10_000})

    expect(getProblems()).toEqual([])
})

test('map hover: shows tooltip for vehicle', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('btn-step').click()

    const hoverInfo = await page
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
        }, null, {timeout: 30_000})
        .then((h) => h.jsonValue() as Promise<{ x: number; y: number; vehicleId: number }>)

    await page.mouse.move(hoverInfo.x, hoverInfo.y)
    await expect(page.getByTestId('map-hover-tooltip')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('map-hover-tooltip')).toContainText(`车辆 #${hoverInfo.vehicleId}`)

    expect(getProblems()).toEqual([])
})

test('map camera: driver view applies first-person pitch/zoom', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('btn-step').click()

    const vehicleClick = await page
        .waitForFunction(() => {
            const map = (window as any).__hermes_map as any
            if (!map || typeof map.isStyleLoaded !== 'function' || !map.isStyleLoaded()) return null

            const container = map.getContainer?.() as HTMLElement | undefined
            if (!container) return null
            const rect = container.getBoundingClientRect()

            try {
                const features = map.queryRenderedFeatures({layers: ['vehicles-circle']}) as any[]
                for (const f of features) {
                    const coords = f?.geometry?.coordinates as unknown
                    if (!Array.isArray(coords) || coords.length < 2) continue
                    const lng = coords[0]
                    const lat = coords[1]
                    if (typeof lng !== 'number' || typeof lat !== 'number') continue

                    const projected = map.project([lng, lat])
                    const cx = Math.round(projected.x)
                    const cy = Math.round(projected.y)
                    const x = Math.round(rect.left + projected.x)
                    const y = Math.round(rect.top + projected.y)
                    const el = document.elementFromPoint(x, y)
                    if (!el || !container.contains(el)) continue

                    const vehicleId = Number(f?.properties?.id)
                    if (!Number.isFinite(vehicleId)) continue
                    const hits = map.queryRenderedFeatures([cx, cy], {layers: ['vehicles-circle']})
                    if (!hits.some((hit: any) => Number(hit?.properties?.id) === vehicleId)) continue
                    return {x, y, vehicleId}
                }
                return null
            } catch {
                return null
            }
        }, null, {timeout: 30_000})
        .then((h) => h.jsonValue() as Promise<{ x: number; y: number; vehicleId: number }>)

    await page.mouse.click(vehicleClick.x, vehicleClick.y)
    await expect(page.getByTestId('entity-inspector')).toContainText(`车辆 #${vehicleClick.vehicleId}`, {timeout: 10_000})

    await page.getByTestId('toggle-driver-view').click()

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map || typeof map.getPitch !== 'function') return 0
                    return map.getPitch() as number
                }),
            {timeout: 15_000, intervals: [200, 400, 800]},
        )
        .toBeGreaterThan(70)

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map || typeof map.getZoom !== 'function') return 0
                    return map.getZoom() as number
                }),
            {timeout: 15_000, intervals: [200, 400, 800]},
        )
        .toBeGreaterThan(16)

    expect(getProblems()).toEqual([])
})

test('layout: no horizontal overflow at narrow viewport', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)

    await page.setViewportSize({width: 1000, height: 720})
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-entities').click()
    await page.getByTestId('toggle-actions').click()
    await expect(page.getByTestId('actions-tabs')).toBeVisible({timeout: 10_000})

    const offenders = await page.evaluate(() => {
        const viewportWidth = window.innerWidth
        const epsilon = 4
        const bad: Array<{ testId: string | null; className: string; left: number; right: number; width: number }> = []

        const elements = Array.from(document.querySelectorAll('body *')) as HTMLElement[]
        for (const el of elements) {
            if (!(el instanceof HTMLElement)) continue
            const rect = el.getBoundingClientRect()
            if (rect.width < 1 || rect.height < 1) continue
            if (rect.left < -epsilon || rect.right > viewportWidth + epsilon) {
                bad.push({
                    testId: el.getAttribute('data-testid'),
                    className: typeof el.className === 'string' ? el.className : '',
                    left: Math.round(rect.left),
                    right: Math.round(rect.right),
                    width: Math.round(rect.width),
                })
                if (bad.length >= 8) break
            }
        }

        return bad
    })

    expect(offenders).toEqual([])
    expect(getProblems()).toEqual([])
})

test('layout: entities/actions panels have no horizontal overflow', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)

    await page.setViewportSize({width: 1280, height: 720})
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-entities').click()
    await page.getByTestId('toggle-actions').click()

    await expect(page.getByTestId('panel-entities')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('panel-actions')).toBeVisible({timeout: 10_000})

    const overflow = await page.evaluate(() => {
        const epsilon = 4
        const ids = ['panel-entities', 'panel-actions']
        const bad: Array<{ testId: string; clientWidth: number; scrollWidth: number }> = []

        for (const testId of ids) {
            const el = document.querySelector(`[data-testid="${testId}"]`) as HTMLElement | null
            if (!el) continue
            if (el.scrollWidth > el.clientWidth + epsilon) {
                bad.push({
                    testId,
                    clientWidth: Math.round(el.clientWidth),
                    scrollWidth: Math.round(el.scrollWidth),
                })
            }
        }

        return bad
    })

    expect(overflow).toEqual([])

    const actionsShell = await page.evaluate(() => {
        const el = document.querySelector('[data-testid="panel-actions"]') as HTMLElement | null
        if (!el) return null
        const cs = window.getComputedStyle(el)
        return {
            borderTopWidth: cs.borderTopWidth,
            borderLeftWidth: cs.borderLeftWidth,
            borderRightWidth: cs.borderRightWidth,
            borderBottomWidth: cs.borderBottomWidth,
            borderStyle: cs.borderTopStyle,
            borderRadius: cs.borderTopLeftRadius,
            overflow: cs.overflow,
        }
    })

    expect(actionsShell).not.toBeNull()
    expect(actionsShell?.borderStyle).not.toBe('none')
    expect(actionsShell?.borderTopWidth).not.toBe('0px')
    expect(actionsShell?.borderLeftWidth).not.toBe('0px')
    expect(actionsShell?.borderRightWidth).not.toBe('0px')
    expect(actionsShell?.borderBottomWidth).not.toBe('0px')
    expect(actionsShell?.borderRadius).not.toBe('0px')
    expect(actionsShell?.overflow).toBe('hidden')
    expect(getProblems()).toEqual([])
})

test('layout: HUD cards stay within viewport across widths', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)

    const checkHud = async () =>
        await page.evaluate(() => {
            const epsilon = 4
            const viewportWidth = window.innerWidth
            const viewportHeight = window.innerHeight
            const ids = ['hud-mission', 'hud-status', 'hud-controls'] as const
            const bad: Array<{
                testId: string
                reason: string
                left?: number
                top?: number
                right?: number
                bottom?: number
                clientWidth?: number
                scrollWidth?: number
            }> = []

            for (const testId of ids) {
                const el = document.querySelector(`[data-testid="${testId}"]`) as HTMLElement | null
                if (!el) {
                    bad.push({testId, reason: 'missing'})
                    continue
                }

                const rect = el.getBoundingClientRect()
                if (rect.left < -epsilon || rect.top < -epsilon || rect.right > viewportWidth + epsilon || rect.bottom > viewportHeight + epsilon) {
                    bad.push({
                        testId,
                        reason: 'out-of-viewport',
                        left: Math.round(rect.left),
                        top: Math.round(rect.top),
                        right: Math.round(rect.right),
                        bottom: Math.round(rect.bottom),
                    })
                }

                if (el.scrollWidth > el.clientWidth + epsilon) {
                    bad.push({
                        testId,
                        reason: 'horizontal-scroll',
                        clientWidth: Math.round(el.clientWidth),
                        scrollWidth: Math.round(el.scrollWidth),
                    })
                }
            }

            return bad
        })

    await page.setViewportSize({width: 1280, height: 720})
    await page.goto('/sandbox')
    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-entities').click()
    await page.getByTestId('toggle-actions').click()
    await page.getByTestId('toggle-timeline').click()

    await expect(page.getByTestId('hud-mission')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('hud-controls')).toBeVisible({timeout: 10_000})
    expect(await checkHud()).toEqual([])

    await page.setViewportSize({width: 920, height: 720})
    await expect(page.getByTestId('hud-mission')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('hud-controls')).toBeVisible({timeout: 10_000})
    expect(await checkHud()).toEqual([])

    await page.setViewportSize({width: 780, height: 720})
    await expect(page.getByTestId('hud-mission')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('hud-controls')).toBeVisible({timeout: 10_000})
    expect(await checkHud()).toEqual([])

    expect(getProblems()).toEqual([])
})

test('layout: status/KPI rows are nowrap scroll containers', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)

    await page.setViewportSize({width: 920, height: 720})
    await page.goto('/sandbox')
    await loadChengduScenarioOrSkip(page)

    const layout = await page.evaluate(() => {
        const status = document.querySelector('[data-testid="status-row"]') as HTMLElement | null
        const kpi = document.querySelector('[data-testid="kpi-row"]') as HTMLElement | null
        if (!status || !kpi) return null

        const pick = (el: HTMLElement) => {
            const cs = window.getComputedStyle(el)
            return {
                flexWrap: cs.flexWrap,
                overflowX: cs.overflowX,
                overflowY: cs.overflowY,
            }
        }

        return {status: pick(status), kpi: pick(kpi)}
    })

    expect(layout).not.toBeNull()
    expect(layout?.status.flexWrap).toBe('nowrap')
    expect(layout?.kpi.flexWrap).toBe('nowrap')
    expect(layout?.status.overflowX).toMatch(/auto|scroll/)
    expect(layout?.kpi.overflowX).toMatch(/auto|scroll/)
    expect(getProblems()).toEqual([])
})

test('layout: cards scroll internally (no panel/container overflow)', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)

    await page.setViewportSize({width: 1280, height: 720})
    await page.goto('/sandbox')
    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-entities').click()
    await page.getByTestId('toggle-actions').click()

    await expect(page.getByTestId('entities-card')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('panel-actions')).toBeVisible({timeout: 10_000})

    const layout = await page.evaluate(() => {
        const epsilon = 6

        const injectTall = (content: HTMLElement) => {
            const el = document.createElement('div')
            el.setAttribute('data-e2e-injected', 'true')
            el.style.height = '2200px'
            el.style.pointerEvents = 'none'
            content.appendChild(el)
        }

        const inspectCardContent = (panelTestId: string, cardTestId: string) => {
            const panel = document.querySelector(`[data-testid="${panelTestId}"]`) as HTMLElement | null
            const card = document.querySelector(`[data-testid="${cardTestId}"]`) as HTMLElement | null
            const content = card?.querySelector(`[data-slot="card-content"]`) as HTMLElement | null
            if (!panel || !card || !content) return {
                ok: false as const,
                panelTestId,
                cardTestId,
                reason: 'missing' as const
            }

            injectTall(content)

            const panelRect = panel.getBoundingClientRect()
            const cardRect = card.getBoundingClientRect()
            const contentRect = content.getBoundingClientRect()

            const withinPanel =
                cardRect.left >= panelRect.left - epsilon &&
                cardRect.top >= panelRect.top - epsilon &&
                cardRect.right <= panelRect.right + epsilon &&
                cardRect.bottom <= panelRect.bottom + epsilon

            const panelHasScroll = panel.scrollWidth > panel.clientWidth + epsilon || panel.scrollHeight > panel.clientHeight + epsilon
            const contentHasHorizontalScroll = content.scrollWidth > content.clientWidth + epsilon
            const contentHasScroll = content.scrollHeight > content.clientHeight + epsilon

            const horizontalOffenders: Array<{
                testId: string | null;
                tag: string;
                className: string;
                left: number;
                right: number;
                width: number
            }> = []
            if (contentHasHorizontalScroll) {
                const elements = Array.from(content.querySelectorAll('*')) as HTMLElement[]
                for (const el of elements) {
                    if (!(el instanceof HTMLElement)) continue
                    const rect = el.getBoundingClientRect()
                    if (rect.width < 1 || rect.height < 1) continue
                    if (rect.left < contentRect.left - epsilon || rect.right > contentRect.right + epsilon) {
                        horizontalOffenders.push({
                            testId: el.getAttribute('data-testid'),
                            tag: el.tagName.toLowerCase(),
                            className: typeof el.className === 'string' ? el.className : '',
                            left: Math.round(rect.left),
                            right: Math.round(rect.right),
                            width: Math.round(rect.width),
                        })
                        if (horizontalOffenders.length >= 8) break
                    }
                }
            }

            return {
                ok: true as const,
                withinPanel,
                panelHasScroll,
                contentHasHorizontalScroll,
                contentHasScroll,
                cardHasHorizontalScroll: card.scrollWidth > card.clientWidth + epsilon,
                horizontalOffenders,
                panel: {
                    clientWidth: panel.clientWidth,
                    scrollWidth: panel.scrollWidth,
                    clientHeight: panel.clientHeight,
                    scrollHeight: panel.scrollHeight
                },
                card: {
                    clientWidth: card.clientWidth,
                    scrollWidth: card.scrollWidth,
                    clientHeight: card.clientHeight,
                    scrollHeight: card.scrollHeight
                },
                content: {
                    clientWidth: content.clientWidth,
                    scrollWidth: content.scrollWidth,
                    clientHeight: content.clientHeight,
                    scrollHeight: content.scrollHeight,
                },
            }
        }

        const inspectActionsTabPanelScroll = (panelTestId: string) => {
            const panel = document.querySelector(`[data-testid="${panelTestId}"]`) as HTMLElement | null
            if (!panel) return {ok: false as const, panelTestId, reason: 'missing-panel' as const}

            const tabPanel =
                (Array.from(panel.querySelectorAll('[role="tabpanel"]')) as HTMLElement[]).find((el) => {
                    const cs = window.getComputedStyle(el)
                    if (cs.display === 'none' || cs.visibility === 'hidden') return false
                    const r = el.getBoundingClientRect()
                    return r.width > 0 && r.height > 0
                }) ?? null
            if (!tabPanel) return {ok: false as const, panelTestId, reason: 'missing-tabpanel' as const}

            injectTall(tabPanel)

            const panelRect = panel.getBoundingClientRect()
            const scrollRect = tabPanel.getBoundingClientRect()

            const withinPanel =
                scrollRect.left >= panelRect.left - epsilon &&
                scrollRect.top >= panelRect.top - epsilon &&
                scrollRect.right <= panelRect.right + epsilon &&
                scrollRect.bottom <= panelRect.bottom + epsilon

            const panelHasScroll = panel.scrollWidth > panel.clientWidth + epsilon || panel.scrollHeight > panel.clientHeight + epsilon
            const scrollHasScroll = tabPanel.scrollHeight > tabPanel.clientHeight + epsilon

            return {
                ok: true as const,
                withinPanel,
                panelHasScroll,
                scrollHasScroll,
                panel: {
                    clientWidth: panel.clientWidth,
                    scrollWidth: panel.scrollWidth,
                    clientHeight: panel.clientHeight,
                    scrollHeight: panel.scrollHeight
                },
                scroll: {
                    clientWidth: tabPanel.clientWidth,
                    scrollWidth: tabPanel.scrollWidth,
                    clientHeight: tabPanel.clientHeight,
                    scrollHeight: tabPanel.scrollHeight,
                },
            }
        }

        return {
            entities: inspectCardContent('panel-entities', 'entities-card'),
            actions: inspectActionsTabPanelScroll('panel-actions'),
        }
    })

    expect(layout.entities.ok).toBe(true)
    expect(layout.actions.ok).toBe(true)
    if (layout.entities.ok) {
        expect(layout.entities.withinPanel).toBe(true)
        expect(layout.entities.panelHasScroll).toBe(false)
        if (layout.entities.contentHasHorizontalScroll) {
            throw new Error(`Entities card has horizontal overflow: ${JSON.stringify(layout.entities, null, 2)}`)
        }
        expect(layout.entities.contentHasScroll).toBe(true)
        expect(layout.entities.cardHasHorizontalScroll).toBe(false)
    }
    if (layout.actions.ok) {
        expect(layout.actions.withinPanel).toBe(true)
        expect(layout.actions.panelHasScroll).toBe(false)
        expect(layout.actions.scrollHasScroll).toBe(true)
    }

    expect(getProblems()).toEqual([])
})

test('time travel: snapshot → trigger event → restore', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('btn-start-pause').click()
    await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', {timeout: 10_000})

    await page.getByTestId('toggle-actions').click()
    await expect(page.getByTestId('actions-tabs')).toBeVisible({timeout: 10_000})

    await page.getByTestId('actions-tab-snapshots').click()
    await page.getByTestId('snapshot-create').click()
    const snapshotRow = page.locator('[data-testid^="snapshot-row-"]').first()
    await expect(snapshotRow).toBeVisible({timeout: 10_000})
    const snapshotTestId = await snapshotRow.getAttribute('data-testid')
    if (!snapshotTestId) test.fail(true, 'Snapshot row missing data-testid')
    const snapshotId = snapshotTestId.replace('snapshot-row-', '')

    await page.getByTestId('actions-tab-events').click()
    const triggerEvent = page.getByTestId('event-trigger-2001')
    await expect(triggerEvent).toBeEnabled({timeout: 10_000})
    await triggerEvent.click()
    await expect(page.getByTestId('event-card-2001')).toHaveAttribute('data-active', 'true', {timeout: 10_000})

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map) return false
                    const isActive = (value: unknown) => value === true || value === 1 || value === 'true' || value === '1'
                    try {
                        const areas = map.queryRenderedFeatures({layers: ['eventAreas-fill']}) as Array<{
                            properties?: Record<string, unknown>
                        }>
                        return areas.some((f) => Number(f.properties?.id) === 2001 && isActive(f.properties?.active))
                    } catch {
                        return false
                    }
                }),
            {timeout: 30_000, intervals: [250, 500, 900]},
        )
        .toBe(true)

    await page.getByTestId('actions-tab-snapshots').click()
    await page.getByTestId(`snapshot-restore-${snapshotId}`).click()
    await page.getByTestId('actions-tab-events').click()
    await expect(page.getByTestId('event-card-2001')).toHaveAttribute('data-active', 'false', {timeout: 10_000})

    await expect
        .poll(
            async () =>
                await page.evaluate(() => {
                    const map = (window as any).__hermes_map as any
                    if (!map) return false
                    const isActive = (value: unknown) => value === true || value === 1 || value === 'true' || value === '1'
                    try {
                        const areas = map.queryRenderedFeatures({layers: ['eventAreas-fill']}) as Array<{
                            properties?: Record<string, unknown>
                        }>
                        return areas.some((f) => Number(f.properties?.id) === 2001 && !isActive(f.properties?.active))
                    } catch {
                        return false
                    }
                }),
            {timeout: 30_000, intervals: [250, 500, 900]},
        )
        .toBe(true)

    expect(getProblems()).toEqual([])
})

test('entities panel: select item and follow vehicle', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('btn-step').click()
    await expect(page.getByTestId('last-event')).toContainText('已单步推进', {timeout: 10_000})

    let assignedVehicleId: number | null = null
    await expect
        .poll(
            async () => {
                const vehicleId = await page.evaluate(async () => {
                    // 单步会推进 tick（派单在 tick 内执行）。若 1001 没抢到首批车辆，则多推进几次直到被派单。
                    await fetch('/api/sandbox/step', {method: 'POST'})
                    const res = await fetch('/api/items/1001')
                    if (!res.ok) return null
                    const item = (await res.json()) as { assignedVehicleId?: number | null }
                    return typeof item.assignedVehicleId === 'number' ? item.assignedVehicleId : null
                })
                assignedVehicleId = typeof vehicleId === 'number' ? vehicleId : null
                return vehicleId
            },
            {timeout: 30_000, intervals: [300, 600, 900]},
        )
        .not.toBeNull()

    await page.getByTestId('toggle-entities').click()
    await expect(page.getByTestId('entity-item-1001')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('entity-item-1007')).toBeVisible({timeout: 10_000})

    if (typeof assignedVehicleId === 'number') {
        await page.getByTestId('entities-tab-vehicles').click()
        await page.getByTestId(`entity-vehicle-${assignedVehicleId}`).click()
        await expect(page.getByTestId('entity-inspector')).toContainText(`车辆 #${assignedVehicleId}`)

        await page.getByTestId('vehicle-fault').click()
        await expect(page.getByTestId('last-event')).toContainText('故障', {timeout: 10_000})

        await expect(page.getByTestId('vehicle-recover')).toBeVisible({timeout: 10_000})
        await page.getByTestId('vehicle-recover').click()
        await expect(page.getByTestId('last-event')).toContainText('已恢复', {timeout: 10_000})
    }

    await page.getByTestId('entities-tab-items').click()
    await page.getByTestId('entity-item-1007').click()
    await expect(page.getByTestId('entity-inspector')).toContainText('物品 #1007')
    await expect(page.getByTestId('entity-inspector')).toContainText('航空优先')
    await expect(page.getByTestId('item-plan-picker')).toBeVisible()
    await expect(page.getByTestId('item-reroute')).toBeEnabled({timeout: 10_000})
    await page.getByTestId('item-reroute').click()
    await expect(page.getByText('已手动重算路线').first()).toBeVisible({timeout: 10_000})

    await page.getByTestId('entities-tab-items').click()
    await page.getByTestId('entity-item-1001').click()
    await expect(page.getByTestId('entity-inspector')).toContainText('物品 #1001')

    await page.getByTestId('item-plan-BEST').click()
    await expect(page.getByTestId('item-reroute')).toBeEnabled({timeout: 10_000})
    await page.getByTestId('item-reroute').click()
    await expect(page.getByText('已手动重算路线').first()).toBeVisible({timeout: 10_000})
    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/items/1001')
                    if (!res.ok) return null
                    const json = (await res.json()) as { planType?: string }
                    return json.planType ?? null
                }),
            {timeout: 15_000, intervals: [300, 600, 900]},
        )
        .toBe('BEST')
    await expect(page.getByTestId('entity-inspector')).toContainText('综合最优', {timeout: 10_000})

    await page.getByTestId('item-cancel').click()
    await expect(page.getByText('已取消运单')).toBeVisible({timeout: 10_000})

    await page.getByTestId('entity-clear').click()
    await expect(page.locator('[data-testid="entity-inspector"]')).toHaveCount(0)

    expect(getProblems()).toEqual([])
})

test('demo director: start and stop', async ({page}) => {
    test.setTimeout(180_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    const scenarioTrigger = page.getByTestId('scenario-trigger')
    try {
        await expect(scenarioTrigger).toBeEnabled({timeout: 5_000})
    } catch {
        test.skip(true, 'Backend not running or /api unavailable')
    }

    await page.getByTestId('toggle-actions').click()
    await expect(page.getByTestId('actions-tabs')).toBeVisible({timeout: 10_000})

    await page.getByTestId('actions-tab-demo').click()
    await expect(page.getByTestId('demo-start')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('routing-settings')).toBeVisible({timeout: 10_000})

    const initialBestPenalty = await page.evaluate(async () => {
        const res = await fetch('/api/sandbox/routing-settings')
        if (!res.ok) return null
        const json = (await res.json()) as { bestDistancePenaltySecondsPerKm?: number }
        return json.bestDistancePenaltySecondsPerKm ?? null
    })
    expect(typeof initialBestPenalty).toBe('number')

    const bestInput = page.getByRole('textbox', {name: 'BEST 距离惩罚（秒/公里）'})
    await expect(bestInput).toBeVisible({timeout: 10_000})

    const nextBestPenalty = initialBestPenalty === 30 ? 80 : 30
    await bestInput.fill(String(nextBestPenalty))
    await page.getByTestId('best-penalty-apply').click()
    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/sandbox/routing-settings')
                    if (!res.ok) return null
                    const json = (await res.json()) as { bestDistancePenaltySecondsPerKm?: number }
                    return json.bestDistancePenaltySecondsPerKm ?? null
                }),
            {timeout: 10_000, intervals: [250, 500, 900]},
        )
        .toBe(nextBestPenalty)

    await bestInput.fill(String(initialBestPenalty))
    await page.getByTestId('best-penalty-apply').click()
    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/sandbox/routing-settings')
                    if (!res.ok) return null
                    const json = (await res.json()) as { bestDistancePenaltySecondsPerKm?: number }
                    return json.bestDistancePenaltySecondsPerKm ?? null
                }),
            {timeout: 10_000, intervals: [250, 500, 900]},
        )
        .toBe(initialBestPenalty)

    await page.getByTestId('demo-start').click()
    await expect(page.getByTestId('demo-running-chip')).toContainText('运行中', {timeout: 60_000})

    await page.getByTestId('demo-stop').click()
    await expect(page.getByTestId('demo-running-chip')).not.toContainText('运行中', {timeout: 30_000})

    expect(getProblems()).toEqual([])
})

test('dispatch settings: recompute plan tree removes AIR_ONLY when max weight lowered', async ({page}) => {
    test.setTimeout(180_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-entities').click()
    await page.getByTestId('entities-tab-plans').click()
    await expect(page.getByTestId('plan-tree')).toBeVisible({timeout: 15_000})

    await expect(page.getByTestId('plan-node-AIR_ONLY')).toBeVisible({timeout: 10_000})

    await page.getByTestId('toggle-actions').click()
    await page.getByTestId('actions-tab-demo').click()
    await expect(page.getByTestId('dispatch-settings')).toBeVisible({timeout: 10_000})

    const initial = await page.evaluate(async () => {
        const res = await fetch('/api/sandbox/dispatch-settings')
        if (!res.ok) return null
        const json = (await res.json()) as {
            maxAirWeightKg?: number
            airOnlyMinDeclaredValue?: number
            airOnlyMinValueDensity?: number
        }
        return json
    })
    expect(initial).toBeTruthy()

    // Presets should be usable (1-click apply).
    await page.getByTestId('dispatch-preset-conservative').click()
    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/sandbox/dispatch-settings')
                    if (!res.ok) return null
                    const json = (await res.json()) as { maxAirWeightKg?: number }
                    return json.maxAirWeightKg ?? null
                }),
            {timeout: 10_000, intervals: [250, 500, 900]},
        )
        .toBe(2)

    await page.getByTestId('dispatch-preset-default').click()
    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/sandbox/dispatch-settings')
                    if (!res.ok) return null
                    const json = (await res.json()) as { maxAirWeightKg?: number }
                    return json.maxAirWeightKg ?? null
                }),
            {timeout: 10_000, intervals: [250, 500, 900]},
        )
        .toBe((initial as any).maxAirWeightKg as number)

    const maxAirInput = page.getByTestId('air-max-weight-input')
    await maxAirInput.fill('1')
    await page.getByTestId('dispatch-settings-apply').click()

    await expect
        .poll(
            async () =>
                await page.evaluate(async () => {
                    const res = await fetch('/api/sandbox/dispatch-settings')
                    if (!res.ok) return null
                    const json = (await res.json()) as { maxAirWeightKg?: number }
                    return json.maxAirWeightKg ?? null
                }),
            {timeout: 10_000, intervals: [250, 500, 900]},
        )
        .toBe(1)

    await expect(page.getByTestId('plan-node-AIR_ONLY')).toHaveCount(0, {timeout: 20_000})

    const maxAir = (initial as any).maxAirWeightKg as number
    const minValue = (initial as any).airOnlyMinDeclaredValue as number
    const minDensity = (initial as any).airOnlyMinValueDensity as number

    // Restore to the original settings via preset when possible, otherwise fall back to manual fill.
    const isDefaultPreset =
        Math.abs(maxAir - 4.5) < 1e-6 && Math.abs(minValue - 8000) < 1e-6 && Math.abs(minDensity - 2500) < 1e-6
    if (isDefaultPreset) {
        await page.getByTestId('dispatch-preset-default').click()
    } else {
        await maxAirInput.fill(String(maxAir))
        await page.getByTestId('air-min-value-input').fill(String(minValue))
        await page.getByTestId('air-min-density-input').fill(String(minDensity))
        await page.getByTestId('dispatch-settings-apply').click()
    }

    await expect(page.getByTestId('plan-node-AIR_ONLY')).toBeVisible({timeout: 20_000})

    expect(getProblems()).toEqual([])
})

test('sql console executes query', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await openSqlDrawerByShortcut(page)
    await expect(page.getByTestId('sql-drawer')).toBeVisible({timeout: 10_000})

    await page.getByTestId('sql-input').fill('SELECT id,title FROM items ORDER BY id LIMIT 1;')
    await page.getByTestId('sql-run').click()

    await expect(page.getByTestId('sql-result-table')).toBeVisible({timeout: 10_000})
    await expect(page.getByTestId('sql-result-table')).toContainText('1001')

    expect(getProblems()).toEqual([])
})

test('replay: loads vehicle positions', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    for (let i = 0; i < 6; i++) {
        await page.getByTestId('btn-step').click()
    }

    await page.getByTestId('open-replay').click()
    await expect(page.getByTestId('replay-drawer')).toBeVisible({timeout: 10_000})

    await page.getByTestId('replay-vehicle-trigger').click()
    await page.getByTestId('replay-vehicle-101').click()

    await page.getByTestId('replay-enter').click()
    await expect(page.getByTestId('replay-slider')).toBeEnabled({timeout: 15_000})

    const max = await page.getByTestId('replay-slider').getAttribute('max')
    expect(Number(max ?? '0')).toBeGreaterThan(0)

    expect(getProblems()).toEqual([])
})

test('events: trigger and deactivate works', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.getByTestId('toggle-actions').click()
    await page.getByTestId('actions-tab-events').click()

    await page.getByTestId('event-duration-2002-120000').click()
    await page.getByTestId('event-trigger-2002').click()
    await expect(page.getByTestId('event-card-2002')).toHaveAttribute('data-active', 'true', {timeout: 10_000})

    await page.getByTestId('event-deactivate-2002').click()
    await expect(page.getByTestId('event-card-2002')).toHaveAttribute('data-active', 'false', {timeout: 10_000})

    expect(getProblems()).toEqual([])
})

test('keyboard shortcuts: space/mod keys + speed apply', async ({page}) => {
    test.setTimeout(120_000)
    const getProblems = installConsoleGuard(page)
    await page.goto('/sandbox')

    await loadChengduScenarioOrSkip(page)

    await page.keyboard.press('Space')
    await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', {timeout: 10_000})

    await page.keyboard.press('Space')
    await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'paused', {timeout: 10_000})

    await page.getByTestId('speed-trigger').click()
    await page.getByTestId('speed-option-2').click()
    await expect(page.getByTestId('last-event')).toContainText('已设置倍速', {timeout: 10_000})

    await page.keyboard.press('Control+L')
    await expect(page.getByTestId('sql-drawer')).toBeVisible({timeout: 10_000})
    await page.keyboard.press('Escape')
    await expect(page.locator('[data-testid="sql-drawer"]')).toHaveCount(0)

    await page.keyboard.press('Control+R')
    await expect(page.getByTestId('replay-drawer')).toBeVisible({timeout: 10_000})
    await page.keyboard.press('Escape')
    await expect(page.locator('[data-testid="replay-drawer"]')).toHaveCount(0)

    await page.keyboard.press('Control+K')
    await expect(page.getByTestId('scenario-picker')).toBeVisible({timeout: 10_000})
    await page.keyboard.press('Escape')
    await expect(page.locator('[data-testid="scenario-picker"]')).toHaveCount(0)

    await page.keyboard.press('Control+A')
    await expect(page.getByTestId('actions-tabs')).toBeVisible({timeout: 10_000})
    await page.keyboard.press('Control+A')
    await expect(page.locator('[data-testid="actions-tabs"]')).toHaveCount(0)

    await page.keyboard.press('Control+E')
    await expect(page.getByTestId('entity-item-1001')).toBeVisible({timeout: 10_000})
    await page.keyboard.press('Control+E')
    await expect(page.locator('[data-testid="entity-item-1001"]')).toHaveCount(0)

    expect(getProblems()).toEqual([])
})
