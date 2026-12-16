import { expect, test } from '@playwright/test'
import { ADMIN, AGENT, STAFF, signIn, signInAndWait } from './helpers'

const accounts = [
  { role: 'Staff', ...STAFF, firstView: 'My open tickets' },
  { role: 'Agent', ...AGENT, firstView: 'All open' },
  { role: 'Admin', ...ADMIN, firstView: 'All open' },
]

for (const account of accounts) {
  test(`${account.role} signs in and lands on their queue`, async ({ page }) => {
    await signInAndWait(page, account.email)

    const banner = page.getByRole('banner')
    await expect(banner.getByText(account.name)).toBeVisible()
    await expect(banner.getByText(account.role, { exact: true })).toBeVisible()
    await expect(
      page.getByRole('navigation', { name: 'Ticket views' }).getByRole('link', { name: new RegExp(`^${account.firstView}`) }),
    ).toHaveAttribute('aria-current', 'page')
  })
}

test('a wrong password is rejected with a message', async ({ page }) => {
  // Admin, so a failed attempt never counts towards locking the staff or agent account other tests use.
  await signIn(page, ADMIN.email, 'not-the-password')

  await expect(page.getByRole('alert')).toContainText('incorrect')
  await expect(page).toHaveURL(/\/login/)
})

test('signing out returns to the sign-in page and ends the session', async ({ page }) => {
  await signInAndWait(page, STAFF.email)

  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()

  // The session really ended: going back to the queue asks for sign-in again.
  await page.goto('/tickets')
  await expect(page).toHaveURL(/\/login/)
})
