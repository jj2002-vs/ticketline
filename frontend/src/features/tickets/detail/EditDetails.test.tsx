import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../../api/client'
import { agentUser, makeTicketDetail, staffUser } from '../../../test/fixtures'
import { renderApp } from '../../../test/render'

vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))
import { api } from '../../../api/endpoints'

const TITLE = "Payroll system won't load for anyone in Finance"

function openTicket(user = agentUser, ticket = makeTicketDetail()) {
  vi.mocked(api.getTicket).mockResolvedValue(ticket)
  return renderApp(`/tickets/${ticket.id}`, { user })
}

async function startEditing(ticket = makeTicketDetail()) {
  const rendered = openTicket(agentUser, ticket)
  await rendered.user.click(await screen.findByRole('button', { name: 'Edit details' }))
  return rendered
}

describe('Edit details', () => {
  it('lets agents edit the title and device, sending only what changed with the version', async () => {
    vi.mocked(api.updateTicket).mockResolvedValue(
      makeTicketDetail({ title: 'Payroll app blank for Finance', affectedDevice: 'LAPTOP-0142', version: 8 }),
    )
    const { user } = await startEditing()

    const title = screen.getByRole('textbox', { name: 'Title' })
    expect(title).toHaveFocus()
    await user.clear(title)
    await user.type(title, 'Payroll app blank for Finance')
    await user.type(screen.getByRole('textbox', { name: 'Affected device' }), 'LAPTOP-0142')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(api.updateTicket).toHaveBeenCalledWith(1042, {
      version: 7,
      title: 'Payroll app blank for Finance',
      affectedDevice: 'LAPTOP-0142',
    })
    expect(await screen.findByRole('heading', { level: 1, name: 'Payroll app blank for Finance' })).toBeInTheDocument()
    expect(screen.queryByRole('textbox', { name: 'Title' })).not.toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Edit details' })).toHaveFocus())
  })

  it('clears the device with an empty string', async () => {
    vi.mocked(api.updateTicket).mockResolvedValue(makeTicketDetail({ affectedDevice: null, version: 8 }))
    const { user } = await startEditing(makeTicketDetail({ affectedDevice: 'LAPTOP-0142' }))

    await user.clear(screen.getByRole('textbox', { name: 'Affected device' }))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(api.updateTicket).toHaveBeenCalledWith(1042, { version: 7, affectedDevice: '' })
  })

  it('blocks an empty title before calling the API', async () => {
    const { user } = await startEditing()

    const title = screen.getByRole('textbox', { name: 'Title' })
    await user.clear(title)
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(screen.getByText('Give the ticket a title.')).toBeInTheDocument()
    expect(title).toHaveAttribute('aria-invalid', 'true')
    expect(title).toHaveFocus()
    expect(api.updateTicket).not.toHaveBeenCalled()
  })

  it("shows the server's field errors next to the field", async () => {
    vi.mocked(api.updateTicket).mockRejectedValue(
      new ApiError(400, 'One or more validation errors occurred.', undefined, {
        location: ['Keep this to 100 characters or fewer.'],
      }),
    )
    const { user } = await startEditing()

    const location = screen.getByRole('textbox', { name: 'Location' })
    await user.clear(location)
    await user.type(location, 'Ward 7')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(await screen.findByText('Keep this to 100 characters or fewer.')).toBeInTheDocument()
    expect(location).toHaveAttribute('aria-invalid', 'true')
    expect(location).toHaveValue('Ward 7')
  })

  it('closes without a request when nothing changed', async () => {
    const { user } = await startEditing()

    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(api.updateTicket).not.toHaveBeenCalled()
    expect(screen.queryByRole('textbox', { name: 'Title' })).not.toBeInTheDocument()
  })

  it('restores the original values on Cancel, and Escape cancels too', async () => {
    const { user } = await startEditing()

    await user.type(screen.getByRole('textbox', { name: 'Title' }), ' (draft)')
    await user.click(screen.getByRole('button', { name: 'Cancel' }))

    expect(screen.getByRole('heading', { level: 1, name: TITLE })).toBeInTheDocument()
    expect(api.updateTicket).not.toHaveBeenCalled()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Edit details' })).toHaveFocus())

    await user.click(screen.getByRole('button', { name: 'Edit details' }))
    expect(screen.getByRole('textbox', { name: 'Title' })).toHaveValue(TITLE)
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('textbox', { name: 'Title' })).not.toBeInTheDocument()
  })

  it('keeps what was typed after a conflict and shows the conflict notice', async () => {
    vi.mocked(api.updateTicket).mockRejectedValue(new ApiError(409, 'Ticket changed', 'Someone else updated this ticket.'))
    const { user } = await startEditing()

    const description = screen.getByRole('textbox', { name: 'Description' })
    await user.clear(description)
    await user.type(description, 'Blank screen after sign-in for the whole team.')
    vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail({ version: 9 }))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(await screen.findByText(/Someone else changed this ticket/)).toBeInTheDocument()
    expect(screen.getByRole('textbox', { name: 'Description' })).toHaveValue('Blank screen after sign-in for the whole team.')
    await waitFor(() => expect(api.getTicket).toHaveBeenCalledTimes(2))

    // Saving again goes out with the reloaded version.
    vi.mocked(api.updateTicket).mockResolvedValue(makeTicketDetail({ version: 10 }))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))
    expect(api.updateTicket).toHaveBeenLastCalledWith(1042, {
      version: 9,
      description: 'Blank screen after sign-in for the whole team.',
    })
  })

  it("isn't offered to staff", async () => {
    openTicket(staffUser)

    await screen.findByRole('heading', { level: 1, name: TITLE })
    expect(screen.queryByRole('button', { name: 'Edit details' })).not.toBeInTheDocument()
  })

  it("isn't offered on a closed ticket", async () => {
    openTicket(agentUser, makeTicketDetail({ status: 'Closed', closedAt: new Date().toISOString(), resolution: 'Fixed.' }))

    const heading = await screen.findByRole('heading', { level: 1, name: TITLE })
    expect(within(heading.parentElement!).queryByRole('button', { name: 'Edit details' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Edit details' })).not.toBeInTheDocument()
  })
})
