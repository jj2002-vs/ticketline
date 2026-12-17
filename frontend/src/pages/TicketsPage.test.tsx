import { screen } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { makeTicketDetail, paged, staffUser } from '../test/fixtures'
import { renderApp } from '../test/render'

vi.mock('../api/endpoints', async () => ({ api: (await import('../test/mockApi')).createMockApi() }))
import { api } from '../api/endpoints'

beforeEach(() => {
  vi.mocked(api.listTickets).mockResolvedValue(paged([], 0))
})

describe('tickets page landmarks', () => {
  it('puts the list and the ticket in the main landmark, with a page heading when no ticket is open', async () => {
    renderApp('/tickets', { user: staffUser })

    const main = screen.getByRole('main')
    expect(main).toContainElement(screen.getByRole('region', { name: 'Ticket list' }))
    expect(screen.getByRole('heading', { level: 1, name: 'Tickets' })).toBeInTheDocument()
  })

  it("uses the open ticket's title as the only page heading", async () => {
    vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail({ id: 7, title: 'Monitor flickers' }))
    renderApp('/tickets/7', { user: staffUser })

    expect(await screen.findByRole('heading', { level: 1, name: 'Monitor flickers' })).toBeInTheDocument()
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })
})
