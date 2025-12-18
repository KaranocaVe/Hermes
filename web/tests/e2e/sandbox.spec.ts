import { expect, test } from '@playwright/test'

test('renders HUD and opens SQL drawer', async ({ page }) => {
  await page.goto('/sandbox')
  await expect(page.getByText('Hermes Sandbox')).toBeVisible()

  await page.getByRole('button', { name: 'SQL Drawer' }).click()
  await expect(page.getByText('SQL Console')).toBeVisible()
})

test('happy path (requires backend running)', async ({ page }) => {
  await page.goto('/sandbox')

  const loadButtons = page.getByRole('button', { name: /^Load:/ })
  try {
    await expect(loadButtons.first()).toBeVisible({ timeout: 2_000 })
  } catch {
    test.skip(true, 'Backend not running or /api/scenarios unavailable')
  }

  await loadButtons.first().click()
  await expect(page.getByRole('button', { name: 'Start' })).toBeEnabled({ timeout: 10_000 })

  await page.getByRole('button', { name: 'Start' }).click()
  await expect(page.getByText('running', { exact: true })).toBeVisible({ timeout: 10_000 })
})

