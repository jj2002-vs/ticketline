import { expect, test, type Page } from '@playwright/test'
import { ADMIN, AGENT, STAFF, signInAndWait } from './helpers'

// What the bell lists depends on missed and at-risk targets, so these tests check the bell itself.
const bell = (page: Page) => page.getByRole('banner').getByRole('button', { name: /^Notifications, / })

for (const account of [
  { role: 'Agent', ...AGENT },
  { role: 'Admin', ...ADMIN },
]) {
  test(`${account.role} can open the notifications and close them with Escape`, async ({ page }) => {
    await signInAndWait(page, account.email)

    const button = bell(page)
    await expect(button).toBeVisible()
    await expect(button).toHaveAccessibleName(/^Notifications, (none|\d+) unread$/)
    await expect(button).toHaveAttribute('aria-expanded', 'false')

    await button.click()
    const panel = page.getByRole('region', { name: 'Notifications' })
    await expect(panel).toBeVisible()
    await expect(button).toHaveAttribute('aria-expanded', 'true')

    await page.keyboard.press('Escape')
    await expect(panel).toHaveCount(0)
    await expect(button).toHaveAttribute('aria-expanded', 'false')
    await expect(button).toBeFocused()
  })
}

test('staff have no notifications bell', async ({ page }) => {
  await signInAndWait(page, STAFF.email)

  // The banner has loaded (their name is there), so the bell's absence is meaningful.
  await expect(page.getByRole('banner').getByText(STAFF.name)).toBeVisible()
  await expect(page.getByRole('button', { name: /^Notifications/ })).toHaveCount(0)
})
