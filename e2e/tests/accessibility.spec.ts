import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'
import { ADMIN, AGENT, STAFF, signInAndWait } from './helpers'

// Every main screen is checked with axe against WCAG 2.1 levels A and AA, in light and dark mode
// and at phone width. A violation fails the test and the report lists each rule and element.
//
// Allowed exceptions: none. If one is ever needed, add the rule id to `disabledRules` with a
// comment saying why it is a false positive, not a real problem.
const WCAG_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']
const disabledRules: string[] = []

async function expectNoViolations(page: Page, screen: string) {
  // Let entrance transitions and data loading settle, so colours are measured at their final values.
  await page.waitForLoadState('networkidle')
  await page.evaluate(() => document.fonts.ready)
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).disableRules(disabledRules).analyze()
  const summary = results.violations.map(
    (violation) =>
      `${violation.id} (${violation.impact}): ${violation.help}\n` +
      violation.nodes.map((node) => `    ${node.target.join(' ')} — ${node.failureSummary?.split('\n')[1]?.trim() ?? ''}`).join('\n'),
  )
  expect(summary, `Accessibility violations on ${screen}`).toEqual([])
}

const PHONE = { width: 390, height: 844 }

function sampleEscalations() {
  const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString()
  return [
    {
      id: 9001,
      kind: 'Breached',
      clockKind: 'FirstResponse',
      occurredAt: minutesAgo(26),
      acknowledgedAt: null,
      priorityBefore: 'Medium',
      priorityAfter: 'High',
      ticket: { id: 1007, reference: 'TL-1007', title: 'Floor 2 printer jams on double-sided', priority: 'High' },
    },
    {
      id: 9002,
      kind: 'AtRisk',
      clockKind: 'Resolution',
      occurredAt: minutesAgo(5),
      acknowledgedAt: null,
      priorityBefore: null,
      priorityAfter: null,
      ticket: { id: 1012, reference: 'TL-1012', title: 'VPN drops every few minutes', priority: 'High' },
    },
  ]
}

/** The first row in the ticket list. */
function firstTicket(page: Page) {
  return page.getByRole('region', { name: 'Ticket list' }).getByRole('link').first()
}

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`in ${colorScheme} mode`, () => {
    test.beforeEach(async ({ page }) => {
      await page.emulateMedia({ colorScheme })
    })

    test('sign-in and not-found pages', async ({ page }) => {
      await page.goto('/login')
      await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
      await expectNoViolations(page, 'sign-in')

      // A failed sign-in shows an error message, which must be readable too.
      await page.getByLabel('Email').fill('nobody@ticketline.test')
      await page.getByLabel('Password').fill('wrong password')
      await page.getByRole('button', { name: 'Sign in', exact: true }).click()
      await expect(page.getByRole('alert')).toBeVisible()
      await expectNoViolations(page, 'sign-in with an error')

      await page.goto('/no-such-page')
      await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible()
      await expectNoViolations(page, 'not found')
    })

    test('agent queue, ticket detail and notifications', async ({ page }) => {
      await signInAndWait(page, AGENT.email)
      await expect(firstTicket(page)).toBeVisible()
      await expectNoViolations(page, 'agent queue')

      // The top ticket is open and assigned: its actions, the resolve dialog and the edit form.
      await firstTicket(page).click()
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      const resolve = page.getByRole('button', { name: /^Resolve/ })
      if (await resolve.isVisible()) {
        await resolve.click()
        await expect(page.getByRole('dialog')).toBeVisible()
        await expectNoViolations(page, 'resolve dialog')
        await page.keyboard.press('Escape')
        await expect(page.getByRole('dialog')).toHaveCount(0)
      }
      await page.getByRole('button', { name: 'Edit details' }).click()
      await expectNoViolations(page, 'agent ticket detail, editing details')
      await page.getByRole('button', { name: 'Cancel' }).click()

      // An unassigned New ticket: Assign to me, the details form and the Service targets panel.
      await page.getByRole('navigation', { name: 'Ticket views' }).getByRole('link', { name: /^Unassigned/ }).click()
      await firstTicket(page).click()
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      await expect(page.getByRole('region', { name: 'Service targets' })).toBeVisible()
      await expectNoViolations(page, 'agent ticket detail')

      // The internal note composer has its own colours.
      const messageType = page.getByRole('group', { name: 'Message type' })
      if (await messageType.isVisible()) {
        await messageType.getByRole('button', { name: /internal note/i }).click()
        await expectNoViolations(page, 'agent ticket detail, internal note composer')
      }

      // Who gets notified depends on team leads and timing, so the bell is filled with two
      // escalations in the API's real shape, to check the panel as a team lead sees it.
      await page.route('**/api/escalations?*', (route) => route.fulfill({ json: sampleEscalations() }))
      await page.reload()
      const bell = page.getByRole('button', { name: 'Notifications, 2 unread' })
      await bell.click()
      await expect(page.getByRole('button', { name: /^Acknowledge/ })).toHaveCount(2)
      await expect(page.getByRole('region', { name: 'Notifications' })).toBeVisible()
      await expectNoViolations(page, 'notifications open')
      await page.keyboard.press('Escape')
    })

    test('raising a ticket, including validation errors', async ({ page }) => {
      await signInAndWait(page, STAFF.email)
      await page.getByRole('link', { name: 'New ticket' }).click()
      await expect(page.getByRole('heading', { name: 'Raise a ticket' })).toBeVisible()
      await expectNoViolations(page, 'new ticket form')

      await page.getByRole('button', { name: 'Raise ticket' }).click()
      await expect(page.locator('[aria-invalid="true"]').first()).toBeVisible()
      await expectNoViolations(page, 'new ticket form with errors')
    })

    test('staff list and ticket view', async ({ page }) => {
      await signInAndWait(page, STAFF.email)
      await expect(firstTicket(page)).toBeVisible()
      await expectNoViolations(page, 'staff list')

      await firstTicket(page).click()
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      await expectNoViolations(page, 'staff ticket view')

      // Resolved tickets show the confirm-or-reopen choice, when this staff member has one.
      await page.getByRole('navigation', { name: 'Ticket views' }).getByRole('link', { name: /^Resolved/ }).click()
      // Wait for the Resolved list itself (its heading carries the count), not the list it replaced.
      const heading = page.getByRole('region', { name: 'Ticket list' }).getByRole('heading', { level: 2, name: /^Resolved \d+$/ })
      await expect(heading).toBeVisible()
      await page.waitForLoadState('networkidle')
      const count = Number(/(\d+)\s*$/.exec((await heading.textContent()) ?? '')?.[1] ?? 0)
      if (count > 0) {
        await firstTicket(page).click()
        await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
        await expectNoViolations(page, 'staff resolved ticket')
      }
    })

    test('admin settings', async ({ page }) => {
      await signInAndWait(page, ADMIN.email)
      await page.getByRole('link', { name: 'Admin settings' }).click()
      const tabs = page.getByRole('navigation', { name: 'Admin settings' })

      await expect(page.getByRole('heading', { level: 1, name: 'Teams' })).toBeVisible()
      await expectNoViolations(page, 'admin teams')

      await page.getByRole('button', { name: /^Remove / }).first().click()
      await expect(page.getByRole('dialog')).toBeVisible()
      await expectNoViolations(page, 'admin teams, remove member dialog')
      await page.keyboard.press('Escape')
      await expect(page.getByRole('dialog')).toHaveCount(0)

      await tabs.getByRole('link', { name: 'SLA targets' }).click()
      await expect(page.getByRole('heading', { level: 1, name: 'SLA targets' })).toBeVisible()
      await expectNoViolations(page, 'admin SLA targets')

      await tabs.getByRole('link', { name: 'Working hours' }).click()
      await expect(page.getByRole('heading', { level: 1, name: 'Working hours' })).toBeVisible()
      await page.getByText('Upcoming bank holidays').first().click()
      await expect(page.getByText('Christmas Day').first()).toBeVisible()
      await expectNoViolations(page, 'admin working hours')
    })
  })
}

test.describe('on a phone', () => {
  test.use({ viewport: PHONE })

  test('agent queue and ticket detail', async ({ page }) => {
    await signInAndWait(page, AGENT.email)
    await expect(firstTicket(page)).toBeVisible()
    await expectNoViolations(page, 'agent queue on a phone')

    await firstTicket(page).click()
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expectNoViolations(page, 'agent ticket detail on a phone')
  })

  test('staff ticket view', async ({ page }) => {
    await signInAndWait(page, STAFF.email)
    await firstTicket(page).click()
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expectNoViolations(page, 'staff ticket view on a phone')
  })
})
