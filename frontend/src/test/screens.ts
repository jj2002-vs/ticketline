import { screen } from '@testing-library/react'
import { vi } from 'vitest'
import { api } from '../api/endpoints'
import type { CurrentUser, TicketDetail } from '../api/types'
import { PAGE_SIZE } from '../features/tickets/list/TicketListPane'
import { agentUser, makeTicketDetail } from './fixtures'
import { renderApp } from './render'

// Helpers for screens tested through the whole app. Mock the api module in the test file first (see mockApi.ts).

export function listPane() {
  return screen.getByRole('region', { name: 'Ticket list' })
}

/** The list pane's own queries (the queue counts in the nav ask for pageSize 1). */
export function listCalls() {
  return vi.mocked(api.listTickets).mock.calls.map(([query]) => query).filter((query) => query?.pageSize === PAGE_SIZE)
}

/** Opens `ticket` in the detail pane as `user`. */
export function openTicket(user: CurrentUser = agentUser, ticket: TicketDetail = makeTicketDetail()) {
  vi.mocked(api.getTicket).mockResolvedValue(ticket)
  return renderApp(`/tickets/${ticket.id}`, { user })
}
