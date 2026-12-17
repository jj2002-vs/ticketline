import { act, screen, waitFor, within } from '@testing-library/react'
import { focusManager } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../api/client'
import { adminUser, agentUser, makeEscalation, makeTicketDetail, staffUser } from '../../test/fixtures'
import { renderApp } from '../../test/render'
import { ESCALATION_POLL_MS } from './queries'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
import { api } from '../../api/endpoints'

const breach = makeEscalation()
const risk = makeEscalation({
  id: 2,
  kind: 'AtRisk',
  clockKind: 'FirstResponse',
  priorityBefore: null,
  priorityAfter: null,
  ticket: { id: 1041, reference: 'TL-1041', title: 'VPN drops every few minutes', priority: 'High' },
})

beforeEach(() => {
  vi.mocked(api.escalations).mockResolvedValue([breach, risk])
  vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail())
})

afterEach(() => {
  vi.useRealTimers()
  focusManager.setFocused(undefined)
})

function header() {
  return screen.getByRole('banner')
}

async function bell(name: string | RegExp = /^Notifications/) {
  return within(header()).findByRole('button', { name })
}

function panel() {
  return screen.getByRole('region', { name: 'Notifications' })
}

describe('EscalationsBell', () => {
  it('shows agents how many are waiting', async () => {
    renderApp('/tickets', { user: agentUser })

    const button = await bell('Notifications, 2 unread')
    expect(button).toHaveAttribute('aria-expanded', 'false')
    expect(within(button).getByText('2')).toBeInTheDocument()
    expect(api.escalations).toHaveBeenCalledWith({ unacknowledged: true })
  })

  it('gives admins the bell too', async () => {
    renderApp('/tickets', { user: adminUser })
    expect(await bell('Notifications, 2 unread')).toBeInTheDocument()
  })

  it("doesn't give staff a bell or ask for escalations", async () => {
    renderApp('/tickets', { user: staffUser })

    await screen.findByRole('region', { name: 'Ticket list' })
    expect(within(header()).queryByRole('button', { name: /^Notifications/ })).not.toBeInTheDocument()
    expect(api.escalations).not.toHaveBeenCalled()
  })

  it('lists each one with a link to its ticket and what happened', async () => {
    const { user } = renderApp('/tickets', { user: agentUser })

    await user.click(await bell('Notifications, 2 unread'))
    expect(await bell('Notifications, 2 unread')).toHaveAttribute('aria-expanded', 'true')

    const items = within(panel()).getAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(within(items[0]!).getByRole('link', { name: /TL-1042 Payroll system/ })).toHaveAttribute('href', '/tickets/1042')
    expect(within(items[0]!).getByText('Missed its resolution target')).toBeInTheDocument()
    expect(within(items[0]!).getByText(/Priority raised P2 → P1/)).toBeInTheDocument()
    expect(within(items[0]!).getByText('5 minutes ago')).toBeInTheDocument()

    expect(within(items[1]!).getByRole('link', { name: /TL-1041 VPN drops/ })).toHaveAttribute('href', '/tickets/1041')
    expect(within(items[1]!).getByText('First response at risk')).toBeInTheDocument()
    expect(items[1]).not.toHaveTextContent(/Priority raised/)
  })

  it('says when there is nothing waiting', async () => {
    vi.mocked(api.escalations).mockResolvedValue([])
    const { user } = renderApp('/tickets', { user: agentUser })

    const button = await bell('Notifications, none unread')
    expect(button.querySelector('.bell__count')).toBeNull()
    await user.click(button)

    expect(within(panel()).getByText("You're all caught up.")).toBeInTheDocument()
  })

  it('acknowledges one, drops it from the list and keeps focus in the panel', async () => {
    const { user } = renderApp('/tickets', { user: agentUser })
    await user.click(await bell('Notifications, 2 unread'))
    vi.mocked(api.escalations).mockResolvedValue([risk])

    await user.click(within(panel()).getByRole('button', { name: 'Acknowledge TL-1042: Missed its resolution target' }))

    expect(api.acknowledgeEscalation).toHaveBeenCalledWith(1)
    await waitFor(() => expect(within(panel()).getAllByRole('listitem')).toHaveLength(1))
    expect(await bell('Notifications, 1 unread')).toBeInTheDocument()
    expect(within(panel()).getByRole('heading', { name: 'Notifications' })).toHaveFocus()
  })

  it('shows why an acknowledgement failed and keeps the item', async () => {
    vi.mocked(api.acknowledgeEscalation).mockRejectedValue(new ApiError(404, 'Not Found', 'That notification no longer exists.'))
    const { user } = renderApp('/tickets', { user: agentUser })
    await user.click(await bell('Notifications, 2 unread'))

    await user.click(within(panel()).getByRole('button', { name: 'Acknowledge TL-1041: First response at risk' }))

    expect(await within(panel()).findByRole('alert')).toHaveTextContent('That notification no longer exists.')
    expect(within(panel()).getAllByRole('listitem')).toHaveLength(2)
  })

  it('closes with Escape and puts focus back on the bell', async () => {
    const { user } = renderApp('/tickets', { user: agentUser })
    const button = await bell('Notifications, 2 unread')
    await user.click(button)

    await user.keyboard('{Escape}')

    expect(screen.queryByRole('region', { name: 'Notifications' })).not.toBeInTheDocument()
    expect(button).toHaveFocus()
    expect(button).toHaveAttribute('aria-expanded', 'false')
  })

  it('closes when you press outside it', async () => {
    const { user } = renderApp('/tickets', { user: agentUser })
    await user.click(await bell('Notifications, 2 unread'))

    await user.click(screen.getByRole('region', { name: 'Ticket list' }))

    expect(screen.queryByRole('region', { name: 'Notifications' })).not.toBeInTheDocument()
  })

  it('stays open while you tab through it and closes when you tab past the end', async () => {
    const { user } = renderApp('/tickets', { user: agentUser })
    await user.click(await bell('Notifications, 2 unread'))
    const acknowledgeButtons = await within(panel()).findAllByRole('button', { name: /^Acknowledge/ })

    // Bell → first ticket link → its Acknowledge → second link → its Acknowledge.
    for (let i = 0; i < 4; i++) await user.tab()
    expect(acknowledgeButtons.at(-1)).toHaveFocus()
    expect(panel()).toBeInTheDocument()

    await user.tab()

    expect(screen.queryByRole('region', { name: 'Notifications' })).not.toBeInTheDocument()
  })

  it('opens the ticket and closes the panel', async () => {
    const { user, router } = renderApp('/tickets', { user: agentUser })
    await user.click(await bell('Notifications, 2 unread'))

    await user.click(within(panel()).getByRole('link', { name: /TL-1042/ }))

    expect(router.state.location.pathname).toBe('/tickets/1042')
    expect(screen.queryByRole('region', { name: 'Notifications' })).not.toBeInTheDocument()
  })

  it('checks again every minute', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    renderApp('/tickets', { user: agentUser })
    await bell('Notifications, 2 unread')
    expect(api.escalations).toHaveBeenCalledTimes(1)
    vi.mocked(api.escalations).mockResolvedValue([breach, risk, makeEscalation({ id: 3 })])

    await act(() => vi.advanceTimersByTimeAsync(ESCALATION_POLL_MS))

    await waitFor(() => expect(api.escalations).toHaveBeenCalledTimes(2))
    expect(await bell('Notifications, 3 unread')).toBeInTheDocument()
  })

  it('checks again when you come back to the tab', async () => {
    renderApp('/tickets', { user: agentUser })
    await bell('Notifications, 2 unread')
    vi.mocked(api.escalations).mockResolvedValue([risk])

    act(() => {
      focusManager.setFocused(false)
      focusManager.setFocused(true)
    })

    expect(await bell('Notifications, 1 unread')).toBeInTheDocument()
  })
})
