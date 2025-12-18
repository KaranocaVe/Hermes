import { expect, test, type Page } from '@playwright/test'

test.describe.configure({ mode: 'serial' })

function installConsoleGuard(page: Page) {
  const problems: string[] = []
  page.on('console', (m) => {
    const text = m.text()
    if (text.includes('If you do not provide a visible label')) problems.push(text)
    if (text.includes('cannot be a descendant')) problems.push(text)
    if (text.includes('hydration error')) problems.push(text)
  })
  return () => problems
}

test('renders HUD and opens SQL drawer', async ({ page }) => {
  const getProblems = installConsoleGuard(page)
  await page.goto('/sandbox')
  await expect(page.getByTestId('scenario-trigger')).toBeVisible()

  await page.getByTestId('open-sql').click()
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

test('happy path (requires backend running)', async ({ page }) => {
  test.setTimeout(120_000)
  const getProblems = installConsoleGuard(page)
  await page.goto('/sandbox')

  const scenarioTrigger = page.getByTestId('scenario-trigger')
  await expect(scenarioTrigger).toBeEnabled({ timeout: 5_000 })
  await scenarioTrigger.click()
  const scenarioName = page.getByText('成都-暴雨夜')
  try {
    await expect(scenarioName).toBeVisible({ timeout: 2_000 })
  } catch {
    test.skip(true, 'Backend not running or /api/scenarios unavailable')
  }

  await scenarioName.click()
  await expect(page.getByTestId('btn-start-pause')).toBeEnabled({ timeout: 30_000 })

  await page.getByTestId('btn-start-pause').click()
  await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', { timeout: 10_000 })

  const simTime = page.getByTestId('sim-time')
  await expect(simTime).toBeVisible({ timeout: 10_000 })
  const before = await simTime.innerText()
  await expect
    .poll(async () => await simTime.innerText(), { timeout: 10_000, intervals: [250, 500, 800] })
    .not.toBe(before)

  await expect(page.getByTestId('last-event')).toContainText('沙盘开始运行')

  expect(getProblems()).toEqual([])
})

test('time travel: snapshot → trigger event → restore', async ({ page }) => {
  test.setTimeout(120_000)
  const getProblems = installConsoleGuard(page)
  await page.goto('/sandbox')

  const scenarioTrigger = page.getByTestId('scenario-trigger')
  await expect(scenarioTrigger).toBeEnabled({ timeout: 5_000 })
  await scenarioTrigger.click()
  const scenarioName = page.getByText('成都-暴雨夜')
  try {
    await expect(scenarioName).toBeVisible({ timeout: 2_000 })
  } catch {
    test.skip(true, 'Backend not running or /api/scenarios unavailable')
  }

  await scenarioName.click()
  await expect(page.getByTestId('btn-start-pause')).toBeEnabled({ timeout: 30_000 })

  await page.getByTestId('btn-start-pause').click()
  await expect(page.getByTestId('sandbox-run-state')).toHaveAttribute('data-state', 'running', { timeout: 10_000 })

  await page.getByTestId('toggle-actions').click()

  await page.getByTestId('snapshot-create').click()
  const snapshotRow = page.locator('[data-testid^="snapshot-row-"]').first()
  await expect(snapshotRow).toBeVisible({ timeout: 10_000 })
  const snapshotTestId = await snapshotRow.getAttribute('data-testid')
  if (!snapshotTestId) test.fail(true, 'Snapshot row missing data-testid')
  const snapshotId = snapshotTestId.replace('snapshot-row-', '')

  const triggerEvent = page.getByTestId('event-trigger-2001')
  await expect(triggerEvent).toBeEnabled({ timeout: 10_000 })
  await triggerEvent.click()
  await expect(page.getByTestId('event-card-2001')).toHaveAttribute('data-active', 'true', { timeout: 10_000 })

  await page.getByTestId(`snapshot-restore-${snapshotId}`).click()
  await expect(page.getByTestId('event-card-2001')).toHaveAttribute('data-active', 'false', { timeout: 10_000 })

  expect(getProblems()).toEqual([])
})
