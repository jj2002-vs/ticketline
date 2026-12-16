import { expect, test, type Page } from '@playwright/test'
import { ADMIN, AGENT, escapeRegExp, raiseTicket, signInAndWait, uniqueTitle } from './helpers'

// An admin sets up a team, an agent works its queue, then the admin retires it.
// Each step needs the one before it.
test.describe.configure({ mode: 'serial' })

const teamName = uniqueTitle('Field Engineers')
const ticketTitle = uniqueTitle('Docking station drops the second monitor')

async function openTeamsAdmin(page: Page) {
  await page.getByRole('link', { name: 'Admin settings' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Teams' })).toBeVisible()
}

function teamCard(page: Page) {
  return page.getByRole('region', { name: teamName, exact: true })
}

function teamViewLink(page: Page) {
  return page
    .getByRole('navigation', { name: 'Ticket views' })
    .getByRole('link', { name: new RegExp(`^${escapeRegExp(teamName)}`) })
}

test('an admin adds a team, puts an agent in it and makes them lead', async ({ page }) => {
  await signInAndWait(page, ADMIN.email)
  await openTeamsAdmin(page)

  await page.getByLabel('Team name').fill(teamName)
  await page.getByRole('button', { name: 'Add team' }).click()
  const card = teamCard(page)
  await expect(card).toBeVisible()
  await expect(card.getByText('Nobody is in this team yet.')).toBeVisible()

  await card.getByLabel(`Agent to add to ${teamName}`).selectOption({ label: AGENT.name })
  await card.getByRole('button', { name: 'Add to team' }).click()
  await expect(card.getByRole('button', { name: `Remove ${AGENT.name} from ${teamName}` })).toBeVisible()

  // The lead saves itself a moment after it's chosen.
  await card.getByLabel('Team lead').selectOption({ label: AGENT.name })
  await expect(card.getByRole('list', { name: 'Members' }).getByText('Lead', { exact: true })).toBeVisible()

  await page.reload()
  await expect(teamCard(page).getByLabel('Team lead').locator('option:checked')).toHaveText(AGENT.name)
})

test("an agent sees the team's queue and moves a ticket into it", async ({ page }) => {
  await signInAndWait(page, AGENT.email)
  await expect(teamViewLink(page)).toBeVisible()

  const ticketId = await raiseTicket(page, ticketTitle)

  // The team saves itself a moment after it's chosen.
  const saved = page.waitForResponse(
    (response) => response.request().method() === 'PATCH' && response.url().endsWith(`/api/tickets/${ticketId}`),
  )
  await page.getByLabel('Team', { exact: true }).selectOption({ label: teamName })
  expect((await saved).ok()).toBe(true)
  await page.reload()
  await expect(page.getByRole('heading', { level: 1, name: ticketTitle })).toBeVisible()
  await expect(page.getByLabel('Team', { exact: true }).locator('option:checked')).toHaveText(teamName)

  await teamViewLink(page).click()
  await expect(teamViewLink(page)).toHaveAttribute('aria-current', 'page')
  await expect(
    page.getByRole('region', { name: 'Ticket list' }).getByRole('link', { name: new RegExp(escapeRegExp(ticketTitle)) }),
  ).toBeVisible()
})

test("an admin makes the team inactive and it leaves the agents' views", async ({ browser }) => {
  const adminContext = await browser.newContext()
  const admin = await adminContext.newPage()
  await signInAndWait(admin, ADMIN.email)
  await openTeamsAdmin(admin)
  await teamCard(admin).getByRole('button', { name: 'Make inactive' }).click()
  await expect(teamCard(admin).getByRole('button', { name: 'Make active' })).toBeVisible()
  await adminContext.close()

  const agentContext = await browser.newContext()
  const agent = await agentContext.newPage()
  await signInAndWait(agent, AGENT.email)
  await expect(agent.getByRole('navigation', { name: 'Ticket views' }).getByRole('link', { name: /^All open/ })).toBeVisible()
  await expect(teamViewLink(agent)).toHaveCount(0)
  await agentContext.close()
})
