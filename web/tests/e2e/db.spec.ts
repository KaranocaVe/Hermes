/** 数据库页 E2E：覆盖表列表、SQL 执行与结果展示等关键链路。 */
import {expect, type Page, test} from '@playwright/test'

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

test('renders DB admin page and opens SQL drawer', async ({page}) => {
    const backendUrl = process.env.HERMES_BACKEND_URL ?? 'http://localhost:5289'
    try {
        const health = await page.request.get(`${backendUrl}/health`, {timeout: 2_000})
        if (!health.ok()) test.skip(true, 'Backend not running')
    } catch {
        test.skip(true, 'Backend not running')
    }

    const getProblems = installConsoleGuard(page)

    // Ensure there is at least one row to edit.
    await page.request.post(`${backendUrl}/api/db/ensure-schema`, {data: {}})
    await page.request.post(`${backendUrl}/api/sql`, {
        data: {
            sql: "INSERT INTO scenarios (id, name) VALUES (1, 'demo');",
        },
    })

    await page.goto('/db')
    await expect(page.getByTestId('database-page')).toBeVisible()
    await expect(page.getByTestId('db-tables-list')).toBeVisible()
    await expect(page.getByTestId('db-details-card')).toBeVisible()

    const tableButtons = page.getByTestId('db-tables-list').locator('button')
    if ((await tableButtons.count()) === 0) {
        await page.getByTestId('db-init-schema').click()
        await expect.poll(async () => await tableButtons.count(), {
            timeout: 15_000,
            intervals: [200, 500, 1000]
        }).toBeGreaterThan(0)
    }

    await page.getByRole('button', {name: 'scenarios'}).click()
    await expect(page.getByTestId('db-details-card').getByText('当前表：scenarios')).toBeVisible()
    await expect(page.getByTestId('db-rows-table')).toBeVisible()

    await page.getByTestId('db-rows-table').getByRole('button', {name: '编辑'}).first().click()
    await expect(page.getByTestId('db-row-editor-backdrop')).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(page.getByTestId('db-row-editor-backdrop')).toHaveCount(0)

    await page.getByTestId('open-sql').click()
    await expect(page.getByTestId('sql-drawer')).toBeVisible()
    await page.getByTestId('sql-input').fill('SELECT 1;')
    await page.getByTestId('sql-close').click()
    await expect(page.locator('[data-testid="sql-drawer"]')).toHaveCount(0)

    expect(getProblems()).toEqual([])
})
