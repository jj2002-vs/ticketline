import { screen, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'

vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))

import { ApiError } from '../../../api/client'
import { api } from '../../../api/endpoints'
import { agentUser, makeTicketDetail, staffUser } from '../../../test/fixtures'
import { renderApp } from '../../../test/render'
import { previewPriority } from './priority'

async function fillRequiredFields(user: ReturnType<typeof renderApp>['user']) {
  await user.type(screen.getByLabelText('Title'), 'Laptop will not charge')
  await user.type(screen.getByLabelText("What's happening?"), 'The charging light stays off.')
  await screen.findByRole('option', { name: 'Hardware' })
  await user.selectOptions(screen.getByLabelText('Category'), 'Hardware')
  await user.click(screen.getByRole('radio', { name: /High/ }))
}

describe('NewTicketPane', () => {
  it('blocks an empty form and explains what is missing', async () => {
    const { user } = renderApp('/tickets/new?view=open', { user: staffUser })

    await user.click(await screen.findByRole('button', { name: 'Raise ticket' }))

    expect(screen.getByText('Give the ticket a short title.')).toBeInTheDocument()
    expect(screen.getByText("Describe what's happening.")).toBeInTheDocument()
    expect(screen.getByText('Choose a category.')).toBeInTheDocument()
    expect(screen.getByText('Choose how urgent this is.')).toBeInTheDocument()
    expect(screen.getByLabelText('Title')).toHaveAttribute('aria-invalid', 'true')
    expect(api.createTicket).not.toHaveBeenCalled()
  })

  it('raises a staff ticket without impact and opens it', async () => {
    vi.mocked(api.createTicket).mockResolvedValue(makeTicketDetail({ id: 1050, title: 'Laptop will not charge' }))
    vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail({ id: 1050, title: 'Laptop will not charge' }))
    const { user, router } = renderApp('/tickets/new?view=open', { user: staffUser })

    expect(screen.queryByLabelText('Impact')).not.toBeInTheDocument()
    await fillRequiredFields(user)
    await user.type(screen.getByLabelText('Affected device (optional)'), 'LAPTOP-0142')
    await user.click(screen.getByRole('button', { name: 'Raise ticket' }))

    await waitFor(() => expect(router.state.location.pathname).toBe('/tickets/1050'))
    expect(router.state.location.search).toBe('?view=open')
    expect(vi.mocked(api.createTicket).mock.calls[0]![0]).toEqual({
      title: 'Laptop will not charge',
      description: 'The charging light stays off.',
      categoryId: 1,
      urgency: 'High',
      affectedDevice: 'LAPTOP-0142',
      location: undefined,
    })
  })

  it('lets agents set impact and previews the priority', async () => {
    vi.mocked(api.createTicket).mockResolvedValue(makeTicketDetail({ id: 1051 }))
    const { user } = renderApp('/tickets/new', { user: agentUser })

    expect(await screen.findByText('Choose an urgency to see the priority.')).toBeInTheDocument()
    await user.click(screen.getByRole('radio', { name: /High/ }))
    expect(screen.getByText('P3 Medium')).toBeInTheDocument()

    await user.selectOptions(screen.getByLabelText('Impact'), 'High')
    expect(screen.getByText('P1 Critical')).toBeInTheDocument()

    await user.type(screen.getByLabelText('Title'), 'Payroll down')
    await user.type(screen.getByLabelText("What's happening?"), 'Blank screen for everyone.')
    await screen.findByRole('option', { name: 'Software' })
    await user.selectOptions(screen.getByLabelText('Category'), 'Software')
    await user.click(screen.getByRole('button', { name: 'Raise ticket' }))

    await waitFor(() =>
      expect(api.createTicket).toHaveBeenCalledWith(expect.objectContaining({ impact: 'High', urgency: 'High' })),
    )
  })

  it("shows the API's validation message next to the field", async () => {
    vi.mocked(api.createTicket).mockRejectedValue(
      new ApiError(400, 'One or more validation errors occurred.', undefined, {
        title: ['Keep this to 200 characters or fewer.'],
      }),
    )
    const { user } = renderApp('/tickets/new', { user: staffUser })

    await screen.findByRole('button', { name: 'Raise ticket' })
    await fillRequiredFields(user)
    await user.click(screen.getByRole('button', { name: 'Raise ticket' }))

    const message = await screen.findByText('Keep this to 200 characters or fewer.')
    const title = screen.getByLabelText('Title')
    expect(title).toHaveAttribute('aria-invalid', 'true')
    expect(title.getAttribute('aria-describedby')).toBe(message.id)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('shows a banner for errors that belong to no field', async () => {
    vi.mocked(api.createTicket).mockRejectedValue(new ApiError(500, 'Server error', 'Something broke.'))
    const { user } = renderApp('/tickets/new', { user: staffUser })

    await screen.findByRole('button', { name: 'Raise ticket' })
    await fillRequiredFields(user)
    await user.click(screen.getByRole('button', { name: 'Raise ticket' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Something broke.')
  })

  it('cancels back to the same view', async () => {
    renderApp('/tickets/new?view=resolved', { user: staffUser })

    expect(await screen.findByRole('link', { name: 'Cancel' })).toHaveAttribute('href', '/tickets?view=resolved')
  })
})

describe('previewPriority', () => {
  it.each([
    ['High', 'High', 'Critical'],
    ['High', 'Medium', 'High'],
    ['Medium', 'High', 'High'],
    ['High', 'Low', 'Medium'],
    ['Medium', 'Medium', 'Medium'],
    ['Low', 'High', 'Medium'],
    ['Medium', 'Low', 'Low'],
    ['Low', 'Medium', 'Low'],
    ['Low', 'Low', 'Planning'],
  ] as const)('impact %s × urgency %s is %s, like the API', (impact, urgency, expected) => {
    expect(previewPriority(impact, urgency)).toBe(expected)
  })
})
