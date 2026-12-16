import { screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'

vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))

import { api } from '../../../api/endpoints'
import { agentUser, makeTeam, makeTicketDetail, makeTicketSummary, paged, staffUser } from '../../../test/fixtures'
import { renderApp } from '../../../test/render'

const payroll = makeTicketSummary()
const vpn = makeTicketSummary({
  id: 1041,
  title: 'VPN drops every few minutes',
  priority: 'High',
  status: 'New',
  requester: { id: 'user-2', displayName: 'Daniel Okafor' },
  assignee: null,
})

function listPane() {
  return screen.getByRole('region', { name: 'Ticket list' })
}

/** The list pane's own query (the queue counts in the nav ask for pageSize 1). */
function listCalls() {
  return vi.mocked(api.listTickets).mock.calls.map(([query]) => query).filter((query) => query?.pageSize === 25)
}

describe('TicketListPane', () => {
  it('shows agents each ticket with its priority, requester and assignee', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([payroll, vpn]))

    renderApp('/tickets', { user: agentUser })

    const row = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(within(row).getByText('P1')).toBeInTheDocument()
    expect(within(row).getByText(/TL-1042 · Priya Shah/)).toBeInTheDocument()
    expect(within(row).getByText('Assigned to Tom Reid')).toBeInTheDocument()

    const vpnRow = within(listPane()).getByRole('link', { name: /VPN drops/ })
    expect(within(vpnRow).getByText('P2')).toBeInTheDocument()
    expect(within(vpnRow).getByText('Unassigned')).toBeInTheDocument()
    expect(within(listPane()).getByRole('heading', { name: /All open/ })).toHaveTextContent('2')
  })

  it("doesn't repeat the requester's own name to staff", async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([payroll]))

    renderApp('/tickets', { user: staffUser })

    const row = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(within(row).getByText(/TL-1042/)).toBeInTheDocument()
    expect(within(row).queryByText(/Priya Shah/)).not.toBeInTheDocument()
    expect(within(listPane()).getByRole('heading', { name: /My open tickets/ })).toBeInTheDocument()
  })

  it('marks the open ticket and keeps the view in row links', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([payroll, vpn]))
    vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail())

    renderApp('/tickets/1042?view=mine', { user: agentUser })

    const selected = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(selected).toHaveAttribute('aria-current', 'page')
    expect(selected).toHaveClass('ticket-row--selected')

    const other = within(listPane()).getByRole('link', { name: /VPN drops/ })
    expect(other).not.toHaveAttribute('aria-current')
    expect(other).toHaveAttribute('href', '/tickets/1041?view=mine')
    expect(listCalls()).toContainEqual(expect.objectContaining({ assignee: 'me' }))
  })

  it('says when a search finds nothing', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))

    renderApp('/tickets?q=printer', { user: agentUser })

    expect(await within(listPane()).findByText('No tickets match “printer”.')).toBeInTheDocument()
    expect(listCalls()).toContainEqual(expect.objectContaining({ search: 'printer' }))
    expect(within(listPane()).getByRole('link', { name: 'Clear search' })).toHaveAttribute('href', '/tickets')
  })

  it('offers staff with no open tickets a way to raise one', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))

    renderApp('/tickets', { user: staffUser })

    expect(await within(listPane()).findByText('You have no open tickets.')).toBeInTheDocument()
    expect(within(listPane()).getByRole('link', { name: 'Raise a ticket' })).toHaveAttribute(
      'href',
      '/tickets/new?view=open',
    )
  })

  it('sorts agents by priority by default and re-queries when the sort changes', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([payroll]))
    const { user, router } = renderApp('/tickets', { user: agentUser })

    await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(listCalls()).toContainEqual(expect.objectContaining({ sort: 'priority', page: 1 }))

    await user.selectOptions(within(listPane()).getByRole('combobox', { name: 'Sort' }), 'newest')

    await waitFor(() => expect(listCalls()).toContainEqual(expect.objectContaining({ sort: 'newest' })))
    expect(router.state.location.search).toContain('sort=newest')
  })

  it('pages through long lists', async () => {
    const items = Array.from({ length: 25 }, (_, index) =>
      makeTicketSummary({ id: 2000 + index, title: `Ticket number ${index + 1}` }),
    )
    vi.mocked(api.listTickets).mockResolvedValue({ items, page: 1, pageSize: 25, totalCount: 60 })
    const { user } = renderApp('/tickets', { user: agentUser })

    expect(await within(listPane()).findByText('1–25 of 60')).toBeInTheDocument()
    expect(within(listPane()).getByRole('button', { name: 'Previous' })).toBeDisabled()

    await user.click(within(listPane()).getByRole('button', { name: 'Next' }))

    await waitFor(() => expect(listCalls()).toContainEqual(expect.objectContaining({ page: 2 })))
  })

  it('lets you retry when the list fails to load', async () => {
    // Fail the list's own first request (not the nav counts), then succeed.
    let failed = false
    vi.mocked(api.listTickets).mockImplementation(async (query) => {
      if (query?.pageSize === 25 && !failed) {
        failed = true
        throw new Error('offline')
      }
      return paged([payroll])
    })
    const { user } = renderApp('/tickets', { user: agentUser })

    const retry = await within(listPane()).findByRole('button', { name: 'Try again' })
    await user.click(retry)

    expect(await within(listPane()).findByRole('link', { name: /Payroll system/ })).toBeInTheDocument()
  })

  it('shows a loading state, not the old rows, while another view loads', async () => {
    vi.mocked(api.listTickets).mockImplementation((query) =>
      query?.pageSize === 25 && query.status?.[0] === 'Closed' ? new Promise(() => {}) : Promise.resolve(paged([payroll])),
    )
    const { user } = renderApp('/tickets?view=open', { user: agentUser })
    await within(listPane()).findByRole('link', { name: /Payroll system/ })

    await user.click(screen.getByRole('link', { name: /^Closed/ }))

    expect(await within(listPane()).findByText('Loading tickets…')).toBeInTheDocument()
    expect(within(listPane()).queryByRole('link', { name: /Payroll system/ })).not.toBeInTheDocument()
  })

  it('keeps the rows on screen while a new sort order loads', async () => {
    vi.mocked(api.listTickets).mockImplementation((query) =>
      query?.pageSize === 25 && query.sort === 'newest' ? new Promise(() => {}) : Promise.resolve(paged([payroll])),
    )
    const { user } = renderApp('/tickets', { user: agentUser })
    await within(listPane()).findByRole('link', { name: /Payroll system/ })

    await user.selectOptions(within(listPane()).getByRole('combobox', { name: 'Sort' }), 'newest')

    await waitFor(() => expect(listCalls()).toContainEqual(expect.objectContaining({ sort: 'newest' })))
    expect(within(listPane()).getByRole('link', { name: /Payroll system/ })).toBeInTheDocument()
  })

  it('scrolls back to the top when the sort changes', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([payroll]))
    const { user } = renderApp('/tickets', { user: agentUser })
    await within(listPane()).findByRole('link', { name: /Payroll system/ })

    let scrollTop = 400
    Object.defineProperty(listPane(), 'scrollTop', {
      configurable: true,
      get: () => scrollTop,
      set: (value: number) => {
        scrollTop = value
      },
    })

    await user.selectOptions(within(listPane()).getByRole('combobox', { name: 'Sort' }), 'oldest')

    await waitFor(() => expect(scrollTop).toBe(0))
  })
})

describe('TicketListPane teams', () => {
  beforeEach(() => {
    vi.mocked(api.teams).mockResolvedValue([])
  })

  it('shows agents which team each ticket belongs to', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(
      paged([payroll, makeTicketSummary({ ...vpn, team: { id: 3, name: 'Infrastructure' } })]),
    )

    renderApp('/tickets', { user: agentUser })

    const row = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(within(row).getByText('Service Desk')).toHaveClass('ticket-row__team')
    const vpnRow = within(listPane()).getByRole('link', { name: /VPN drops/ })
    expect(within(vpnRow).getByText('Infrastructure')).toBeInTheDocument()
  })

  it("doesn't show staff the team", async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([payroll]))

    renderApp('/tickets', { user: staffUser })

    const row = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(within(row).queryByText('Service Desk')).not.toBeInTheDocument()
  })

  it("lists a team's open tickets in its view, without repeating the team on every row", async () => {
    vi.mocked(api.teams).mockResolvedValue([makeTeam({ id: 2, name: 'Desktop Support' })])
    vi.mocked(api.listTickets).mockResolvedValue(paged([makeTicketSummary({ team: { id: 2, name: 'Desktop Support' } })]))

    renderApp('/tickets?view=team-2', { user: agentUser })

    await waitFor(() =>
      expect(listCalls()).toContainEqual(expect.objectContaining({ status: ['New', 'Open', 'Pending'], teamId: 2 })),
    )
    expect(await within(listPane()).findByRole('heading', { name: /Desktop Support/ })).toBeInTheDocument()
    const row = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(row.querySelector('.ticket-row__team')).toBeNull()
  })

  it('says when a team has nothing open', async () => {
    vi.mocked(api.teams).mockResolvedValue([makeTeam({ id: 2, name: 'Desktop Support' })])
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))

    renderApp('/tickets?view=team-2', { user: agentUser })

    expect(await within(listPane()).findByText('Desktop Support has no open tickets right now.')).toBeInTheDocument()
  })

  it('gives staff their own open tickets for a team view in the URL', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))

    renderApp('/tickets?view=team-2', { user: staffUser })

    await waitFor(() => expect(listCalls()).toHaveLength(1))
    expect(listCalls()[0]).not.toHaveProperty('teamId', 2)
    expect(within(listPane()).getByRole('heading', { name: /My open tickets/ })).toBeInTheDocument()
  })
})
