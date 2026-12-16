import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../../api/client'
import { agentUser, makeTicketDetail, staffUser } from '../../../test/fixtures'
import { renderApp } from '../../../test/render'

vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))
import { api } from '../../../api/endpoints'

function openTicket(user = agentUser, ticket = makeTicketDetail()) {
  vi.mocked(api.getTicket).mockResolvedValue(ticket)
  return renderApp(`/tickets/${ticket.id}`, { user })
}

describe('TicketDetailPane', () => {
  it('shows the header and the ticket facts', async () => {
    openTicket()

    expect(await screen.findByRole('heading', { level: 1, name: "Payroll system won't load for anyone in Finance" })).toBeInTheDocument()
    expect(screen.getByText(/TL-1042 · raised 12 minutes ago/)).toBeInTheDocument()
    expect(screen.getByText('P1 Critical')).toBeInTheDocument()
    expect(screen.getByText('Open', { selector: '.status' })).toBeInTheDocument()

    const facts = document.querySelector<HTMLElement>('dl.meta-grid')!
    expect(within(facts).getByText('Priya Shah')).toBeInTheDocument()
    expect(within(facts).getByText('Finance')).toBeInTheDocument()
    expect(within(facts).getByText('Floor 3, east wing')).toBeInTheDocument()
    expect(screen.getByText(/blank screen after signing in/)).toBeInTheDocument()
  })

  it('says when a ticket is not found (or not yours)', async () => {
    vi.mocked(api.getTicket).mockRejectedValue(new ApiError(404, 'Not Found'))
    renderApp('/tickets/9999', { user: staffUser })

    expect(await screen.findByRole('heading', { name: 'Ticket not found' })).toBeInTheDocument()
  })

  it('gives staff no editing controls', async () => {
    openTicket(staffUser)

    await screen.findByRole('heading', { level: 1 })
    expect(screen.queryByRole('combobox', { name: 'Assignee' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'Impact' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Resolve…' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Withdraw ticket' })).toBeInTheDocument()
  })

  it('lets staff reopen a resolved ticket', async () => {
    const resolved = makeTicketDetail({ status: 'Resolved', resolution: 'Supplier fixed it.', resolvedAt: new Date().toISOString() })
    vi.mocked(api.changeStatus).mockResolvedValue(makeTicketDetail({ status: 'Open', version: 8 }))
    const { user } = openTicket(staffUser, resolved)

    expect(await screen.findByText('Supplier fixed it.')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Still broken, reopen' }))

    expect(api.changeStatus).toHaveBeenCalledWith(1042, 7, 'Open', undefined)
  })

  it('asks staff to confirm before withdrawing a ticket', async () => {
    vi.mocked(api.changeStatus).mockResolvedValue(makeTicketDetail({ status: 'Closed' }))
    const { user } = openTicket(staffUser)

    await user.click(await screen.findByRole('button', { name: 'Withdraw ticket' }))
    const dialog = screen.getByRole('dialog', { name: 'Withdraw this ticket?' })
    expect(api.changeStatus).not.toHaveBeenCalled()

    await user.click(within(dialog).getByRole('button', { name: 'Withdraw ticket' }))
    expect(api.changeStatus).toHaveBeenCalledWith(1042, 7, 'Closed', undefined)
  })

  it('makes agents give a note to resolve', async () => {
    vi.mocked(api.changeStatus).mockResolvedValue(makeTicketDetail({ status: 'Resolved', version: 8 }))
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Resolve…' }))
    const dialog = screen.getByRole('dialog', { name: 'Resolve TL-1042' })

    await user.click(within(dialog).getByRole('button', { name: 'Resolve ticket' }))
    expect(within(dialog).getByText('Add a note first.')).toBeInTheDocument()
    expect(api.changeStatus).not.toHaveBeenCalled()

    await user.type(within(dialog).getByRole('textbox', { name: 'How was it fixed?' }), 'Supplier pushed a fix')
    await user.click(within(dialog).getByRole('button', { name: 'Resolve ticket' }))

    expect(api.changeStatus).toHaveBeenCalledWith(1042, 7, 'Resolved', 'Supplier pushed a fix')
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('only offers moves the workflow allows', async () => {
    openTicket(agentUser, makeTicketDetail({ status: 'Pending' }))

    const actions = await screen.findByRole('group', { name: 'Ticket actions' })
    const labels = within(actions).getAllByRole('button').map((button) => button.textContent)
    expect(labels).toEqual(['Back to Open', 'Close without resolving…', 'Resolve…'])
  })

  it('offers no status moves on a closed ticket', async () => {
    openTicket(agentUser, makeTicketDetail({ status: 'Closed', resolution: 'Duplicate of TL-1040.', closedAt: new Date().toISOString() }))

    await screen.findByRole('heading', { level: 1 })
    expect(screen.queryByRole('group', { name: 'Ticket actions' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'Assignee' })).not.toBeInTheDocument()
  })

  it('assigns with the version the agent was looking at', async () => {
    vi.mocked(api.assignTicket).mockResolvedValue(makeTicketDetail({ assignee: { id: 'admin-1', displayName: 'Alex Morgan' }, version: 8 }))
    const { user } = openTicket()

    const assignee = await screen.findByRole('combobox', { name: 'Assignee' })
    await screen.findByRole('option', { name: 'Alex Morgan' })
    await user.selectOptions(assignee, 'Alex Morgan')

    expect(api.assignTicket).toHaveBeenCalledWith(1042, 7, 'admin-1')
  })

  it('changes impact through the API and shows the new priority', async () => {
    vi.mocked(api.updateTicket).mockResolvedValue(makeTicketDetail({ impact: 'Low', priority: 'Medium', version: 8 }))
    const { user } = openTicket()

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Impact' }), 'Low')

    expect(api.updateTicket).toHaveBeenCalledWith(1042, { version: 7, impact: 'Low' })
    expect(await screen.findByText('P3 Medium')).toBeInTheDocument()
  })

  it('reloads and explains when someone else changed the ticket first', async () => {
    vi.mocked(api.assignTicket).mockRejectedValue(new ApiError(409, 'Ticket changed', 'Someone else updated this ticket.'))
    const { user } = openTicket()

    await screen.findByRole('option', { name: 'Alex Morgan' })
    await user.selectOptions(screen.getByRole('combobox', { name: 'Assignee' }), 'Alex Morgan')

    expect(await screen.findByText(/someone else changed this ticket/i)).toBeInTheDocument()
    await waitFor(() => expect(vi.mocked(api.getTicket).mock.calls.length).toBeGreaterThanOrEqual(2))
  })

  it('shows other errors without pretending it saved', async () => {
    vi.mocked(api.updateTicket).mockRejectedValue(new ApiError(400, 'Bad request', undefined, { categoryId: ['Choose a category from the list.'] }))
    const { user } = openTicket()

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Urgency' }), 'Low')

    expect(await screen.findByText('Choose a category from the list.')).toBeInTheDocument()
  })
})
