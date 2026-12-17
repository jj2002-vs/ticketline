import { screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client'
import type { TicketListQuery } from '../api/types'
import { adminUser, agentUser, makeTeam, paged, staffUser } from '../test/fixtures'
import { renderApp } from '../test/render'
import { PAGE_SIZE } from '../features/tickets/list/TicketListPane'

vi.mock('../api/endpoints', async () => ({ api: (await import('../test/mockApi')).createMockApi() }))
import { api } from '../api/endpoints'

/** Pretend counts per view, so we can check each link shows its own number. */
function countFor(query: TicketListQuery = {}): number {
  if (query.teamId !== undefined) return 10 + query.teamId
  if (query.sla === 'atRisk') return 6
  if (query.sla === 'breached') return 1
  if (query.assignee === 'me') return 3
  if (query.assignee === 'unassigned') return 2
  if (query.status?.length === 3) return 7
  if (query.status?.[0] === 'Pending') return 4
  if (query.status?.[0] === 'Resolved') return 5
  if (query.status?.[0] === 'Closed') return 41
  return 0
}

beforeEach(() => {
  vi.mocked(api.listTickets).mockImplementation(async (query) => paged([], countFor(query)))
  vi.mocked(api.me).mockRejectedValue(new ApiError(401, 'Unauthorized'))
  vi.mocked(api.teams).mockResolvedValue([])
})

function queueLinks() {
  return within(screen.getByRole('navigation', { name: 'Ticket views' })).getAllByRole('link')
}

describe('AppShell', () => {
  it("shows agents all eight queue views with each view's count", async () => {
    renderApp('/tickets', { user: agentUser })

    const nav = screen.getByRole('navigation', { name: 'Ticket views' })
    const expected: [string, string][] = [
      ['All open', '7'],
      ['Assigned to me', '3'],
      ['Unassigned', '2'],
      ['At risk', '6'],
      ['Breached', '1'],
      ['Pending', '4'],
      ['Resolved', '5'],
      ['Closed', '41'],
    ]
    for (const [label, count] of expected) {
      const link = within(nav).getByRole('link', { name: new RegExp(`^${label}`) })
      await waitFor(() => expect(link).toHaveTextContent(`${label}${count}`))
    }
    expect(within(nav).getAllByRole('listitem')).toHaveLength(8)
    // The SLA views ask for open tickets only.
    expect(api.listTickets).toHaveBeenCalledWith({ status: ['New', 'Open', 'Pending'], sla: 'atRisk', pageSize: 1 }, { priority: 'low' })
    expect(api.listTickets).toHaveBeenCalledWith({ status: ['New', 'Open', 'Pending'], sla: 'breached', pageSize: 1 }, { priority: 'low' })
  })

  it("asks for the queue itself before the views' counts, and the counts at low priority", async () => {
    renderApp('/tickets', { user: agentUser })

    await waitFor(() => expect(api.listTickets).toHaveBeenCalledTimes(9))
    const calls = vi.mocked(api.listTickets).mock.calls
    expect(calls[0]![0]?.pageSize).toBe(PAGE_SIZE)
    expect(calls[0]![1]).toBeUndefined()
    for (const [query, options] of calls.slice(1)) {
      expect(query?.pageSize).toBe(1)
      expect(options).toEqual({ priority: 'low' })
    }
  })

  it('marks the view in the URL as the current one', async () => {
    renderApp('/tickets?view=unassigned', { user: agentUser })

    const current = queueLinks().find((link) => link.getAttribute('aria-current') === 'page')
    expect(current).toHaveTextContent(/^Unassigned/)
  })

  it('shows staff only their three views', () => {
    renderApp('/tickets', { user: staffUser })

    const nav = screen.getByRole('navigation', { name: 'Ticket views' })
    const labels = within(nav)
      .getAllByRole('listitem')
      .map((item) => item.textContent?.replace(/\d+$/, ''))
    expect(labels).toEqual(['My open tickets', 'Resolved', 'Closed'])
  })

  it("shows who's signed in and their role", () => {
    renderApp('/tickets', { user: adminUser })

    const header = screen.getByRole('banner')
    expect(within(header).getByText('Alex Morgan')).toBeInTheDocument()
    expect(within(header).getByText('Admin')).toBeInTheDocument()
  })

  it('gives admins a link to the admin screens, and nobody else', () => {
    renderApp('/tickets', { user: adminUser })
    expect(within(screen.getByRole('banner')).getByRole('link', { name: 'Admin settings' })).toHaveAttribute('href', '/admin/teams')
  })

  it.each([
    ['agents', agentUser],
    ['staff', staffUser],
  ])('shows no admin link to %s', (_, signedIn) => {
    renderApp('/tickets', { user: signedIn })
    expect(within(screen.getByRole('banner')).queryByRole('link', { name: 'Admin settings' })).not.toBeInTheDocument()
  })

  it("gives agents a view per active team, with each team's open count", async () => {
    vi.mocked(api.teams).mockResolvedValue([
      makeTeam({ id: 1, name: 'Service Desk' }),
      makeTeam({ id: 2, name: 'Desktop Support' }),
      makeTeam({ id: 4, name: 'Old Team', isActive: false }),
    ])
    renderApp('/tickets', { user: agentUser })

    const teams = await screen.findByRole('list', { name: 'Teams' })
    const links = within(teams).getAllByRole('link')
    expect(links.map((link) => link.getAttribute('href'))).toEqual(['/tickets?view=team-1', '/tickets?view=team-2'])
    await waitFor(() => expect(links[0]).toHaveTextContent('Service Desk11'))
    await waitFor(() => expect(links[1]).toHaveTextContent('Desktop Support12'))
    expect(api.listTickets).toHaveBeenCalledWith({ status: ['New', 'Open', 'Pending'], teamId: 2, pageSize: 1 }, { priority: 'low' })
  })

  it("marks a team's view as current when it's in the URL", async () => {
    vi.mocked(api.teams).mockResolvedValue([makeTeam({ id: 2, name: 'Desktop Support' })])
    renderApp('/tickets?view=team-2', { user: agentUser })

    const teams = await screen.findByRole('list', { name: 'Teams' })
    expect(within(teams).getByRole('link', { name: /^Desktop Support/ })).toHaveAttribute('aria-current', 'page')
  })

  it("doesn't ask staff for teams", () => {
    renderApp('/tickets', { user: staffUser })
    expect(api.teams).not.toHaveBeenCalled()
    expect(screen.queryByRole('list', { name: 'Teams' })).not.toBeInTheDocument()
  })

  it('marks no view as current on the admin screens', async () => {
    renderApp('/admin/teams', { user: adminUser })

    expect(await screen.findByRole('heading', { level: 1, name: 'Teams' })).toBeInTheDocument()
    expect(queueLinks().some((link) => link.hasAttribute('aria-current'))).toBe(false)
  })

  it('signs out and returns to the sign-in page', async () => {
    const { user, router } = renderApp('/tickets', { user: agentUser })

    await user.click(screen.getByRole('button', { name: 'Sign out' }))

    expect(api.logout).toHaveBeenCalledTimes(1)
    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })

  it('stays signed in, and says so, when signing out fails', async () => {
    vi.mocked(api.logout).mockRejectedValue(new TypeError('Failed to fetch'))
    const { user, router } = renderApp('/tickets', { user: agentUser })

    await user.click(screen.getByRole('button', { name: 'Sign out' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't sign you out")
    expect(router.state.location.pathname).toBe('/tickets')
    expect(screen.getByText(agentUser.displayName)).toBeInTheDocument()
  })

  it('goes to sign-in if the session had already ended', async () => {
    vi.mocked(api.logout).mockRejectedValue(new ApiError(401, 'Unauthorized'))
    const { user, router } = renderApp('/tickets', { user: agentUser })

    await user.click(screen.getByRole('button', { name: 'Sign out' }))

    await waitFor(() => expect(router.state.location.pathname).toBe('/login'))
  })

  it('puts the search into the URL after a short pause in typing', async () => {
    const { user, router } = renderApp('/tickets?view=open', { user: agentUser })

    await user.type(screen.getByRole('searchbox', { name: 'Search tickets' }), 'printer')

    await waitFor(() => expect(router.state.location.search).toBe('?view=open&q=printer'))
  })

  it('removes the search from the URL when the box is cleared', async () => {
    const { user, router } = renderApp('/tickets?view=open&q=vpn', { user: agentUser })

    const box = screen.getByRole('searchbox', { name: 'Search tickets' })
    expect(box).toHaveValue('vpn')
    await user.clear(box)

    await waitFor(() => expect(router.state.location.search).toBe('?view=open'))
  })

  it('links New ticket to the form, keeping the current view', () => {
    renderApp('/tickets?view=pending', { user: agentUser })

    expect(screen.getByRole('link', { name: 'New ticket' })).toHaveAttribute('href', '/tickets/new?view=pending')
  })
})
