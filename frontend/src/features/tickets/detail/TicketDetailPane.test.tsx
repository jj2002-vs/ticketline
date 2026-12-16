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

    await waitFor(() => expect(api.assignTicket).toHaveBeenCalledWith(1042, 7, 'admin-1'), { timeout: 2000 })
  })

  it('changes impact through the API and shows the new priority', async () => {
    vi.mocked(api.updateTicket).mockResolvedValue(makeTicketDetail({ impact: 'Low', priority: 'Medium', version: 8 }))
    const { user } = openTicket()

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Impact' }), 'Low')

    await waitFor(() => expect(api.updateTicket).toHaveBeenCalledWith(1042, { version: 7, impact: 'Low' }), { timeout: 2000 })
    expect(await screen.findByText('P3 Medium')).toBeInTheDocument()
  })

  it('reloads and explains when someone else changed the ticket first', async () => {
    vi.mocked(api.assignTicket).mockRejectedValue(new ApiError(409, 'Ticket changed', 'Someone else updated this ticket.'))
    const { user } = openTicket()

    await screen.findByRole('option', { name: 'Alex Morgan' })
    await user.selectOptions(screen.getByRole('combobox', { name: 'Assignee' }), 'Alex Morgan')

    expect(await screen.findByText(/someone else changed this ticket/i, undefined, { timeout: 2000 })).toBeInTheDocument()
    await waitFor(() => expect(vi.mocked(api.getTicket).mock.calls.length).toBeGreaterThanOrEqual(2))
  })

  it('shows other errors without pretending it saved', async () => {
    vi.mocked(api.updateTicket).mockRejectedValue(new ApiError(400, 'Bad request', undefined, { categoryId: ['Choose a category from the list.'] }))
    const { user } = openTicket()

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Urgency' }), 'Low')

    expect(await screen.findByText('Choose a category from the list.', undefined, { timeout: 2000 })).toBeInTheDocument()
  })

  it('saves an inline select once, after the last change, and keeps it usable meanwhile', async () => {
    vi.mocked(api.updateTicket).mockResolvedValue(makeTicketDetail({ impact: 'Medium', priority: 'High', version: 8 }))
    const { user } = openTicket()

    const impact = await screen.findByRole('combobox', { name: 'Impact' })
    // Like arrow-keying through a closed select on Windows: a change event per option.
    await user.selectOptions(impact, 'Medium')
    await user.selectOptions(impact, 'Low')
    await user.selectOptions(impact, 'Medium')

    expect(impact).not.toBeDisabled()
    expect(impact).toHaveAttribute('aria-busy', 'true')
    expect(impact).toHaveValue('Medium')

    await waitFor(() => expect(api.updateTicket).toHaveBeenCalledTimes(1), { timeout: 2000 })
    expect(api.updateTicket).toHaveBeenCalledWith(1042, { version: 7, impact: 'Medium' })
    expect(await screen.findByText('P2 High')).toBeInTheDocument()
  })

  it('shows a failed status change inside the dialog, where it can be seen', async () => {
    vi.mocked(api.changeStatus).mockRejectedValue(new ApiError(400, 'Bad request', undefined, { status: ["A Resolved ticket can't be moved to Resolved."] }))
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Resolve…' }))
    const dialog = screen.getByRole('dialog', { name: 'Resolve TL-1042' })
    await user.type(within(dialog).getByRole('textbox', { name: 'How was it fixed?' }), 'Restarted the service')
    await user.click(within(dialog).getByRole('button', { name: 'Resolve ticket' }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent("A Resolved ticket can't be moved to Resolved.")
    expect(screen.getByRole('dialog', { name: 'Resolve TL-1042' })).toBeInTheDocument()
    expect(document.querySelector('.error-banner')).toBeNull()
  })

  it('closes the dialog and explains when someone else changed the ticket meanwhile', async () => {
    vi.mocked(api.changeStatus).mockRejectedValue(new ApiError(409, 'Ticket changed'))
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Resolve…' }))
    const dialog = screen.getByRole('dialog', { name: 'Resolve TL-1042' })
    await user.type(within(dialog).getByRole('textbox', { name: 'How was it fixed?' }), 'Restarted the service')
    await user.click(within(dialog).getByRole('button', { name: 'Resolve ticket' }))

    expect(await screen.findByText(/someone else changed this ticket/i)).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('limits the resolution note to what the API accepts and shows the count', async () => {
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Resolve…' }))
    const note = screen.getByRole('textbox', { name: 'How was it fixed?' })
    expect(note).toHaveAttribute('maxLength', '2000')
    await user.type(note, 'Fixed')
    expect(screen.getByText('5 / 2000 characters')).toBeInTheDocument()
  })

  it('asks before closing a resolved ticket, because closing is final', async () => {
    vi.mocked(api.changeStatus).mockResolvedValue(makeTicketDetail({ status: 'Closed', version: 8, closedAt: new Date().toISOString() }))
    const resolved = makeTicketDetail({ status: 'Resolved', resolution: 'Supplier fixed it.', resolvedAt: new Date().toISOString() })
    const { user } = openTicket(staffUser, resolved)

    await user.click(await screen.findByRole('button', { name: "It's fixed, close it" }))
    const dialog = screen.getByRole('dialog', { name: 'Close this ticket?' })
    expect(api.changeStatus).not.toHaveBeenCalled()

    await user.click(within(dialog).getByRole('button', { name: 'Close ticket' }))
    expect(api.changeStatus).toHaveBeenCalledWith(1042, 7, 'Closed', undefined)
  })

  it('asks agents too before closing a resolved ticket', async () => {
    const { user } = openTicket(agentUser, makeTicketDetail({ status: 'Resolved', resolution: 'Done.', resolvedAt: new Date().toISOString() }))

    await user.click(await screen.findByRole('button', { name: 'Close ticket' }))
    expect(screen.getByRole('dialog', { name: 'Close TL-1042?' })).toBeInTheDocument()
    expect(api.changeStatus).not.toHaveBeenCalled()
  })

  it('keeps the ticket and an unsent reply on screen when a background refresh fails', async () => {
    const { user, queryClient } = openTicket()

    const reply = await screen.findByRole('textbox', { name: 'Reply to Priya' })
    await user.type(reply, 'Half-written reply')

    vi.mocked(api.getTicket).mockRejectedValue(new ApiError(502, 'Bad Gateway'))
    await queryClient.refetchQueries({ queryKey: ['tickets', 'detail', 1042] })

    expect(await screen.findByText(/couldn't check for updates/i)).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 1, name: "Payroll system won't load for anyone in Finance" })).toBeInTheDocument()
    expect(screen.getByRole('textbox', { name: 'Reply to Priya' })).toHaveValue('Half-written reply')
    expect(screen.queryByText(/couldn't be loaded/i)).not.toBeInTheDocument()
  })

  it('moves focus to the ticket title and names the page after the ticket', async () => {
    openTicket()

    const title = await screen.findByRole('heading', { level: 1 })
    await waitFor(() => expect(title).toHaveFocus())
    await waitFor(() => expect(document.title).toBe("TL-1042 Payroll system won't load for anyone in Finance · Ticketline"))
  })

  it('puts focus on the title when the button that opened a dialog is gone', async () => {
    vi.mocked(api.changeStatus).mockResolvedValue(makeTicketDetail({ status: 'Resolved', version: 8, resolution: 'Restarted', resolvedAt: new Date().toISOString() }))
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Resolve…' }))
    const dialog = screen.getByRole('dialog', { name: 'Resolve TL-1042' })
    await user.type(within(dialog).getByRole('textbox', { name: 'How was it fixed?' }), 'Restarted')
    await user.click(within(dialog).getByRole('button', { name: 'Resolve ticket' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(screen.queryByRole('button', { name: 'Resolve…' })).not.toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('heading', { level: 1 })).toHaveFocus())
  })

  it('offers agents "Assign to me" when the ticket is someone else’s', async () => {
    vi.mocked(api.assignTicket).mockResolvedValue(makeTicketDetail({ version: 8 }))
    const { user } = openTicket(agentUser, makeTicketDetail({ assignee: { id: 'admin-1', displayName: 'Alex Morgan' } }))

    await user.click(await screen.findByRole('button', { name: 'Assign to me' }))

    expect(api.assignTicket).toHaveBeenCalledWith(1042, 7, agentUser.id)
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Assign to me' })).not.toBeInTheDocument())
  })

  it('keeps a way back from "Ticket not found"', async () => {
    vi.mocked(api.getTicket).mockRejectedValue(new ApiError(404, 'Not Found'))
    renderApp('/tickets/9999?view=open', { user: staffUser })

    await screen.findByRole('heading', { name: 'Ticket not found' })
    const back = document.querySelector('.empty .detail__back')
    expect(back).toHaveAccessibleName('Back to tickets')
    expect(back).toHaveAttribute('href', '/tickets?view=open')
  })
})
