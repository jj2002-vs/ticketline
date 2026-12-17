import { act, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { agentUser, makeTicketDetail, staffUser } from '../../../test/fixtures'
import { installFakeEventSource, latestSource, liveEvent } from '../../../test/fakeEventSource'
import { openTicket } from '../../../test/screens'
import { INVALIDATE_DEBOUNCE_MS } from '../../../live/useLiveEvents'
import { LIVE_NOTE_MS } from './TicketDetailPane'

vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))
import { api } from '../../../api/endpoints'

async function openLive(user = agentUser, ticket = makeTicketDetail()) {
  const rendered = openTicket(user, ticket)
  await screen.findByRole('heading', { level: 1, name: ticket.title })
  act(() => latestSource().open())
  return rendered
}

describe('the open ticket and live updates', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    installFakeEventSource()
  })

  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('says who changed it and refreshes it', async () => {
    await openLive()
    vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail({ status: 'Pending', version: 8 }))

    act(() => latestSource().send(liveEvent('ticket.updated', { ticketId: 1042, actorId: 'admin-1', actorName: 'Alex Morgan', fields: ['status'] })))

    expect(await screen.findByText('Updated by Alex Morgan')).toBeInTheDocument()
    expect(screen.getByText('Updated by Alex Morgan').closest('[role="status"]')).not.toBeNull()
    await act(() => vi.advanceTimersByTimeAsync(INVALIDATE_DEBOUNCE_MS))
    await waitFor(() => expect(api.getTicket).toHaveBeenCalledTimes(2))
  })

  it("stays quiet about the viewer's own changes, other tickets and SLA ticks", async () => {
    await openLive()

    act(() => {
      latestSource().send(liveEvent('comment.added', { ticketId: 1042, actorId: agentUser.id, actorName: 'Tom Reid' }))
      latestSource().send(liveEvent('comment.added', { ticketId: 99, actorId: 'admin-1', actorName: 'Alex Morgan' }))
      latestSource().send(liveEvent('sla.changed', { ticketId: 1042, actorName: 'Ticketline' }))
    })

    expect(screen.queryByText(/Updated by/)).not.toBeInTheDocument()
  })

  it('fades after a while, and can be dismissed', async () => {
    const { user } = await openLive(staffUser)

    act(() => latestSource().send(liveEvent('comment.added', { ticketId: 1042, actorId: 'agent-1', actorName: 'Tom Reid' })))
    expect(await screen.findByText('Updated by Tom Reid')).toBeInTheDocument()
    await act(() => vi.advanceTimersByTimeAsync(LIVE_NOTE_MS))
    expect(screen.queryByText('Updated by Tom Reid')).not.toBeInTheDocument()

    act(() => latestSource().send(liveEvent('ticket.closed', { ticketId: 1042, actorName: 'Ticketline' })))
    await user.click(await screen.findByRole('button', { name: 'Dismiss' }))
    expect(screen.queryByText('Updated by Ticketline')).not.toBeInTheDocument()
  })

  it('keeps an edit in progress, and saves it against the version editing began from', async () => {
    const { user } = await openLive()
    await user.click(screen.getByRole('button', { name: 'Edit details' }))
    const title = screen.getByRole('textbox', { name: 'Title' })
    await user.clear(title)
    await user.type(title, 'Payroll app blank for Finance')

    // Someone else edits the description meanwhile; the page refreshes underneath.
    vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail({ description: 'Alex rewrote this.', version: 8 }))
    act(() => latestSource().send(liveEvent('ticket.updated', { ticketId: 1042, actorId: 'admin-1', actorName: 'Alex Morgan', fields: ['details'] })))
    await act(() => vi.advanceTimersByTimeAsync(INVALIDATE_DEBOUNCE_MS))
    await waitFor(() => expect(api.getTicket).toHaveBeenCalledTimes(2))
    expect(screen.getByRole('textbox', { name: 'Title' })).toHaveValue('Payroll app blank for Finance')

    vi.mocked(api.updateTicket).mockResolvedValue(makeTicketDetail({ title: 'Payroll app blank for Finance', version: 9 }))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    // Only the title changed since editing began, and the old version means Alex's edit can't be overwritten unseen.
    expect(api.updateTicket).toHaveBeenCalledWith(1042, { version: 7, title: 'Payroll app blank for Finance' })
  })
})
