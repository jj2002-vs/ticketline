import { expect, test } from '@playwright/test'
import { AGENT, STAFF, escapeRegExp, raiseTicket, signInAndWait, uniqueTitle } from './helpers'

// Two people at once, each in their own browser context: changes one makes show up for the other
// without a reload, through the live stream (Server-Sent Events).

const reply = 'Thanks, we can see the flicker too. Swapping the cable now.'

test('the queue and the open ticket update live for the other person', async ({ browser }) => {
  const agentContext = await browser.newContext()
  const staffContext = await browser.newContext()
  try {
    const agent = await agentContext.newPage()
    const staff = await staffContext.newPage()
    const title = uniqueTitle('Monitor flickers when the laptop is docked')

    await signInAndWait(agent, AGENT.email)
    await expect(agent.getByRole('banner').getByText('Live', { exact: true })).toBeVisible()
    // The agent's queue is filtered to a ticket that doesn't exist yet.
    await agent.getByRole('searchbox', { name: 'Search tickets' }).fill(title)
    const list = agent.getByRole('region', { name: 'Ticket list' })
    await expect(list.getByText(/^No tickets match/)).toBeVisible()

    await signInAndWait(staff, STAFF.email)
    await expect(staff.getByRole('banner').getByText('Live', { exact: true })).toBeVisible()
    await raiseTicket(staff, title)

    // It appears in the agent's queue without a reload.
    await expect(list.getByRole('link', { name: new RegExp(escapeRegExp(title)) })).toBeVisible()

    // The agent replies; the requester, still looking at the ticket, sees it arrive.
    await list.getByRole('link', { name: new RegExp(escapeRegExp(title)) }).click()
    await expect(agent.getByRole('heading', { level: 1, name: title })).toBeVisible()
    await agent.getByRole('group', { name: 'Message type' }).getByRole('button', { name: /^Reply to/ }).click()
    await agent.getByLabel(/^Reply to/).fill(reply)
    await agent.getByRole('button', { name: /^Send reply/ }).click()

    await expect(staff.getByText(reply)).toBeVisible()
    await expect(staff.getByRole('status').filter({ hasText: `Updated by ${AGENT.name}` })).toBeVisible()
  } finally {
    await agentContext.close()
    await staffContext.close()
  }
})
