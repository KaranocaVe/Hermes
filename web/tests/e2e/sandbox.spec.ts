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

async function loadChengduScenarioOrSkip(page: Page) {
  const scenarioTrigger = page.getByTestId('scenario-trigger')
  try {
    await expect(scenarioTrigger).toBeEnabled({ timeout: 5_000 })
  } catch {
    test.skip(true, 'Backend not running or /api/scenarios unavailable')
  }

  await scenarioTrigger.click()
  const scenarioItem = page.getByTestId('scenario-item-1')
  try {
    await expect(scenarioItem).toBeVisible({ timeout: 5_000 })
  } catch {
    test.skip(true, 'Backend not running or /api/scenarios unavailable')
  }

  await scenarioItem.click()

  await expect(page.getByTestId('btn-start-pause')).toBeEnabled({ timeout: 30_000 })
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

  await loadChengduScenarioOrSkip(page)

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

  await loadChengduScenarioOrSkip(page)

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

test('entities panel: select item and follow vehicle', async ({ page }) => {
  test.setTimeout(120_000)
  const getProblems = installConsoleGuard(page)
  await page.goto('/sandbox')

  await loadChengduScenarioOrSkip(page)

  await page.getByTestId('toggle-entities').click()
  await expect(page.getByTestId('entity-item-1001')).toBeVisible({ timeout: 10_000 })

  await page.getByTestId('entity-item-1001').click()
  await expect(page.getByTestId('entity-inspector')).toContainText('物品 #1001')

  await page.getByTestId('entity-vehicle-101').click()
  await expect(page.getByTestId('entity-inspector')).toContainText('车辆 #101')

  await page.getByTestId('entity-follow').click()
  await expect(page.getByTestId('entity-follow')).toContainText('已跟随')

  await page.getByTestId('entity-clear').click()
  await expect(page.locator('[data-testid="entity-inspector"]')).toHaveCount(0)

  expect(getProblems()).toEqual([])
})

test('sql console executes query', async ({ page }) => {
  test.setTimeout(120_000)
  const getProblems = installConsoleGuard(page)
  await page.goto('/sandbox')

  await loadChengduScenarioOrSkip(page)

  await page.getByTestId('open-sql').click()
  await expect(page.getByTestId('sql-drawer')).toBeVisible({ timeout: 10_000 })

  await page.getByTestId('sql-input').fill('SELECT id,title FROM items ORDER BY id LIMIT 1;')
  await page.getByTestId('sql-run').click()

  await expect(page.getByTestId('sql-result-table')).toBeVisible({ timeout: 10_000 })
  await expect(page.getByTestId('sql-result-table')).toContainText('1001')

  expect(getProblems()).toEqual([])
})

test('replay: loads vehicle positions', async ({ page }) => {
  test.setTimeout(120_000)
  const getProblems = installConsoleGuard(page)
  await page.goto('/sandbox')

  await loadChengduScenarioOrSkip(page)

  for (let i = 0; i < 6; i++) {
    await page.getByTestId('btn-step').click()
  }

  await page.getByTestId('open-replay').click()
  await expect(page.getByTestId('replay-drawer')).toBeVisible({ timeout: 10_000 })

  await page.getByTestId('replay-vehicle-trigger').click()
  await page.getByTestId('replay-vehicle-101').click()

  await page.getByTestId('replay-enter').click()
  await expect(page.getByTestId('replay-slider')).toBeEnabled({ timeout: 15_000 })

  const max = await page.getByTestId('replay-slider').getAttribute('max')
  expect(Number(max ?? '0')).toBeGreaterThan(0)

  expect(getProblems()).toEqual([])
})
