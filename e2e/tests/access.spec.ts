import { expect, test } from '@playwright/test'
import { AGENT, STAFF, raiseTicket, signInAndWait, uniqueTitle } from './helpers'

test("staff can't open a ticket somebody else raised", async ({ browser }) => {
  // The agent raises a ticket as themselves, so it belongs to someone other than Priya.
  const agentContext = await browser.newContext()
  const agentPage = await agentContext.newPage()
  await signInAndWait(agentPage, AGENT.email)
  const ticketId = await raiseTicket(agentPage, uniqueTitle('Meeting room screen has no signal'), { impact: 'Low' })
  await agentContext.close()

  const staffContext = await browser.newContext()
  const staffPage = await staffContext.newPage()
  await signInAndWait(staffPage, STAFF.email)
  await staffPage.goto(`/tickets/${ticketId}`)

  await expect(staffPage.getByRole('heading', { name: 'Ticket not found' })).toBeVisible()
  await expect(staffPage.getByText('Meeting room screen has no signal')).toHaveCount(0)
  await staffContext.close()
})
