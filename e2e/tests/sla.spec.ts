import { expect, test, type Page } from '@playwright/test'
import { ADMIN, AGENT, STAFF, escapeRegExp, raiseTicket, signInAndWait, statusPill, uniqueTitle } from './helpers'

// Due times depend on when the suite runs (business hours, evenings, weekends, bank holidays),
// so these tests check that targets are shown and move with the ticket, not exact times.

/** What a list row's SLA chip says to a screen reader, whatever the time of day. */
const CHIP_SPOKEN = /(First response|Resolution) (due in|at risk|overdue|target breached)/

function servicePanel(page: Page) {
  return page.getByRole('region', { name: 'Service targets' })
}

/** The state and detail lines under one clock ("First response" or "Resolution") in the agent's panel. */
function clock(page: Page, name: 'First response' | 'Resolution') {
  return servicePanel(page).locator('.sla-clock').filter({ has: page.getByRole('term').filter({ hasText: name }) })
}

test.describe("a ticket's service targets", () => {
  // One ticket followed from raising to Pending. Each step needs the one before it.
  test.describe.configure({ mode: 'serial' })

  const title = uniqueTitle('Laptop fan is very loud')
  let ticketId = 0

  test('staff see when IT aim to fix their ticket, with no talk of breaches', async ({ page }) => {
    await signInAndWait(page, STAFF.email)

    ticketId = await raiseTicket(page, title)

    await expect(page.getByText(/^We aim to fix this by \w{3} \d{1,2} \w{3}( \d{4})?, \d{2}:\d{2}$/)).toBeVisible()
    await expect(page.getByRole('main').getByText(/breach|overdue|at risk/i)).toHaveCount(0)
    // Staff never see the agents' panel.
    await expect(servicePanel(page)).toHaveCount(0)
  })

  test('agents see an SLA chip in the queue, can sort by due time and see both targets', async ({ page }) => {
    await signInAndWait(page, AGENT.email)

    await page.getByRole('searchbox', { name: 'Search tickets' }).fill(title)
    const list = page.getByRole('region', { name: 'Ticket list' })
    await list.getByLabel('Sort').selectOption({ label: 'Due soonest' })
    await expect(page).toHaveURL(/[?&]sort=due(&|$)/)

    const row = list.getByRole('link', { name: new RegExp(escapeRegExp(title)) })
    await expect(row).toBeVisible()
    await expect(row).toHaveAccessibleName(CHIP_SPOKEN)

    await row.click()
    await expect(page).toHaveURL(new RegExp(`/tickets/${ticketId}`))
    await expect(servicePanel(page)).toBeVisible()
    for (const name of ['First response', 'Resolution'] as const) {
      await expect(clock(page, name)).toContainText('On track')
      await expect(clock(page, name)).toContainText(/Due \w{3} \d{1,2} \w{3}( \d{4})?, \d{2}:\d{2} · .+ left/)
      await expect(clock(page, name)).toContainText(/Target: /)
    }
    await expect(servicePanel(page)).toContainText("Counts the team's working hours only, excluding bank holidays.")
  })

  test('a public reply meets the first response, and Pending pauses the resolution', async ({ page }) => {
    await signInAndWait(page, AGENT.email)
    await page.goto(`/tickets/${ticketId}`)
    await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()

    // New tickets are handed out round-robin: start work if it's Tom's, otherwise take it.
    const startWork = page.getByRole('button', { name: 'Start work' })
    const assignToMe = page.getByRole('button', { name: 'Assign to me' })
    await expect(startWork.or(assignToMe)).toBeVisible()
    if (await startWork.isVisible()) {
      await startWork.click()
    } else {
      await assignToMe.click()
    }
    await expect(statusPill(page)).toHaveText('Open')

    // An internal note never counts as a first response.
    const messageType = page.getByRole('group', { name: 'Message type' })
    await messageType.getByRole('button', { name: 'Internal note' }).click()
    await page.getByLabel('Internal note (only agents can see this)').fill('Checked the asset record: still under warranty.')
    await page.getByRole('button', { name: 'Add internal note' }).click()
    await expect(page.getByRole('article', { name: `Internal note from ${AGENT.name}` })).toBeVisible()
    await expect(clock(page, 'First response')).toContainText('On track')

    await messageType.getByRole('button', { name: /^Reply to/ }).click()
    await page.getByLabel(/^Reply to/).fill('Thanks. Could you tell us whether it happens on battery as well?')
    await page.getByRole('button', { name: /^Send reply/ }).click()
    await expect(page.getByRole('article', { name: `Reply from ${AGENT.name}` })).toBeVisible()

    await expect(clock(page, 'First response')).toContainText(/Met( late)?/)
    await expect(clock(page, 'First response')).toContainText(/Met at /)
    await expect(clock(page, 'Resolution')).toContainText('On track')

    await page.getByRole('button', { name: 'Set Pending' }).click()
    await expect(statusPill(page)).toHaveText('Pending')
    await expect(clock(page, 'Resolution')).toContainText('Paused')
    await expect(clock(page, 'Resolution')).toContainText('Paused while waiting for the requester')
  })

  test('staff see that the clock is paused while IT wait for them', async ({ page }) => {
    await signInAndWait(page, STAFF.email)
    await page.goto(`/tickets/${ticketId}`)

    await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
    await expect(statusPill(page)).toHaveText('Pending')
    await expect(page.getByText('Paused while we wait for your reply')).toBeVisible()
    await expect(page.getByText(/^We aim to fix this by/)).toHaveCount(0)
  })
})

test.describe('SLA settings', () => {
  async function openAdminSection(page: Page, section: 'SLA targets' | 'Working hours') {
    await page.getByRole('link', { name: 'Admin settings' }).click()
    await page.getByRole('navigation', { name: 'Admin settings' }).getByRole('link', { name: section }).click()
    await expect(page.getByRole('heading', { level: 1, name: section })).toBeVisible()
  }

  test('an admin changes the P5 at-risk share and puts it back', async ({ page }) => {
    await signInAndWait(page, ADMIN.email)
    await openAdminSection(page, 'SLA targets')
    await expect(page.getByText('Changes apply to tickets created after you save. Existing tickets keep their targets.')).toBeVisible()

    const row = page.getByRole('form', { name: 'P5 Planning' })
    const atRisk = row.getByLabel('At risk at')
    const save = row.getByRole('button', { name: 'Save' })
    const saved = row.getByRole('status')

    await expect(atRisk).not.toHaveValue('')
    const original = await atRisk.inputValue()
    const changed = original === '80' ? '85' : '80'

    try {
      await expect(save).toBeDisabled()
      await atRisk.fill(changed)
      await save.click()
      await expect(saved).toHaveText('Saved. New P5 Planning tickets use these targets.')

      // The saved value survives a reload.
      await page.reload()
      await expect(page.getByRole('form', { name: 'P5 Planning' }).getByLabel('At risk at')).toHaveValue(changed)
    } finally {
      const current = page.getByRole('form', { name: 'P5 Planning' })
      if ((await current.getByLabel('At risk at').inputValue()) !== original) {
        await current.getByLabel('At risk at').fill(original)
        await current.getByRole('button', { name: 'Save' }).click()
        await expect(current.getByRole('status')).toHaveText('Saved. New P5 Planning tickets use these targets.')
      }
    }
    await page.reload()
    await expect(page.getByRole('form', { name: 'P5 Planning' }).getByLabel('At risk at')).toHaveValue(original)
  })

  test('an admin sees the upcoming bank holidays for the UK working hours', async ({ page }) => {
    await signInAndWait(page, ADMIN.email)
    await openAdminSection(page, 'Working hours')

    const card = page.getByRole('region', { name: 'UK – England & Wales', exact: true })
    await expect(card).toBeVisible()
    await expect(card).toContainText('Mon–Fri, 09:00–17:00')

    await card.getByText('Upcoming bank holidays').click()
    const holidays = card.getByRole('list', { name: 'Bank holidays for UK – England & Wales' })
    await expect(holidays).toBeVisible()
    // Christmas Day falls in every 12-month window, whenever the suite runs.
    await expect(holidays.getByRole('listitem').filter({ hasText: 'Christmas Day' })).toHaveCount(1)
  })

  test('agents have no admin settings', async ({ page }) => {
    await signInAndWait(page, AGENT.email)
    await expect(page.getByRole('link', { name: 'Admin settings' })).toHaveCount(0)
    await page.goto('/admin/sla')
    await expect(page.getByRole('heading', { level: 1, name: 'SLA targets' })).toHaveCount(0)
    await expect(page.getByRole('heading', { level: 1, name: 'Page not found' })).toBeVisible()
  })
})
