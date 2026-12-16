import { expect, test } from '@playwright/test'
import { AGENT, STAFF, escapeRegExp, raiseTicket, signInAndWait, statusPill, uniqueTitle } from './helpers'

// One ticket's life, from three points of view. Each step needs the one before it.
test.describe.configure({ mode: 'serial' })

const title = uniqueTitle('Floor 2 printer jams on double-sided')
const internalNote = `Toner drum looks worn, ordering a replacement (${title})`
const publicReply = 'Thanks for reporting this. We have ordered a part and will fit it tomorrow.'
const resolution = 'Replaced the worn drum unit; double-sided printing works again.'
let ticketId = 0

test('staff raise a ticket and it appears in their open tickets', async ({ page }) => {
  await signInAndWait(page, STAFF.email)

  ticketId = await raiseTicket(page, title)

  await expect(page.locator('.detail__ref')).toContainText(`TL-${ticketId}`)
  await expect(statusPill(page)).toHaveText('New')

  const nav = page.getByRole('navigation', { name: 'Ticket views' })
  await nav.getByRole('link', { name: /^My open tickets/ }).click()
  await expect(
    page.getByRole('region', { name: 'Ticket list' }).getByRole('link', { name: new RegExp(escapeRegExp(title)) }),
  ).toBeVisible()
})

test('an agent finds it, starts work, adds an internal note, replies and resolves it', async ({ page }) => {
  await signInAndWait(page, AGENT.email)

  await page.getByRole('searchbox', { name: 'Search tickets' }).fill(title)
  const list = page.getByRole('region', { name: 'Ticket list' })
  await list.getByRole('link', { name: new RegExp(escapeRegExp(title)) }).click()
  await expect(page).toHaveURL(new RegExp(`/tickets/${ticketId}`))
  await expect(statusPill(page)).toHaveText('New')

  // New tickets are handed out round-robin and stay New until someone starts work. If it came to
  // Tom he starts work; if it went to someone else (or nobody), taking it opens it.
  const startWork = page.getByRole('button', { name: 'Start work' })
  const assignToMe = page.getByRole('button', { name: 'Assign to me' })
  await expect(startWork.or(assignToMe)).toBeVisible()
  if (await startWork.isVisible()) {
    await startWork.click()
  } else {
    await assignToMe.click()
  }
  await expect(statusPill(page)).toHaveText('Open')
  await expect(page.getByLabel('Assignee').locator('option:checked')).toHaveText(AGENT.name)

  const messageType = page.getByRole('group', { name: 'Message type' })
  await messageType.getByRole('button', { name: 'Internal note' }).click()
  await page.getByLabel('Internal note (only agents can see this)').fill(internalNote)
  await page.getByRole('button', { name: 'Add internal note' }).click()
  await expect(page.getByRole('article', { name: `Internal note from ${AGENT.name}` })).toContainText(internalNote)

  await messageType.getByRole('button', { name: /^Reply to/ }).click()
  await page.getByLabel(/^Reply to/).fill(publicReply)
  await page.getByRole('button', { name: /^Send reply/ }).click()
  await expect(
    page.getByRole('article', { name: `Reply from ${AGENT.name}` }).filter({ hasText: publicReply }),
  ).toBeVisible()

  await page.getByRole('button', { name: 'Resolve…' }).click()
  const dialog = page.getByRole('dialog', { name: `Resolve TL-${ticketId}` })
  await dialog.getByLabel('How was it fixed?').fill(resolution)
  await dialog.getByRole('button', { name: 'Resolve ticket' }).click()
  await expect(statusPill(page)).toHaveText('Resolved')
  await expect(page.getByText(resolution)).toBeVisible()
})

test('staff see the reply but never the internal note, and can reopen', async ({ page }) => {
  await signInAndWait(page, STAFF.email)
  await page.goto(`/tickets/${ticketId}`)

  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  await expect(statusPill(page)).toHaveText('Resolved')
  await expect(page.getByText(publicReply)).toBeVisible()
  await expect(page.getByText(resolution)).toBeVisible()
  // The conversation has loaded (the reply is there), so the note's absence is meaningful.
  await expect(page.getByText(internalNote)).toHaveCount(0)
  await expect(page.getByRole('article', { name: /^Internal note/ })).toHaveCount(0)

  await page.getByRole('button', { name: 'Still broken, reopen' }).click()
  await expect(statusPill(page)).toHaveText('Open')
})
