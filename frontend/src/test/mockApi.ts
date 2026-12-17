import { vi } from 'vitest'
import type { api as realApi } from '../api/endpoints'
import { makeCalendar, makeMailStatus, seededPolicies } from './fixtures'

/**
 * A stand-in for the `api` object where every call is a vi.fn with a harmless default.
 * Use it in a test file like this:
 *
 *   vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))
 *   import { api } from '../../../api/endpoints'
 *   vi.mocked(api.listTickets).mockResolvedValue(paged([makeTicketSummary()]))
 */
export function createMockApi(): typeof realApi {
  return {
    login: vi.fn(),
    logout: vi.fn().mockResolvedValue(undefined),
    me: vi.fn(),
    categories: vi.fn().mockResolvedValue([
      { id: 1, name: 'Hardware' },
      { id: 2, name: 'Software' },
      { id: 3, name: 'Network' },
      { id: 4, name: 'Accounts & access' },
      { id: 5, name: 'Email' },
      { id: 6, name: 'Printing' },
      { id: 7, name: 'Other' },
    ]),
    agents: vi.fn().mockResolvedValue([
      { id: 'agent-1', displayName: 'Tom Reid' },
      { id: 'admin-1', displayName: 'Alex Morgan' },
    ]),
    listTickets: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 25, totalCount: 0 }),
    getTicket: vi.fn(),
    createTicket: vi.fn(),
    updateTicket: vi.fn(),
    assignTicket: vi.fn(),
    changeStatus: vi.fn(),
    comments: vi.fn().mockResolvedValue([]),
    addComment: vi.fn(),
    editComment: vi.fn(),
    deleteComment: vi.fn().mockResolvedValue(undefined),
    teams: vi.fn().mockResolvedValue([]),
    team: vi.fn(),
    createTeam: vi.fn(),
    updateTeam: vi.fn(),
    addTeamMember: vi.fn(),
    removeTeamMember: vi.fn().mockResolvedValue(undefined),
    escalations: vi.fn().mockResolvedValue([]),
    acknowledgeEscalation: vi.fn().mockResolvedValue(undefined),
    slaPolicies: vi.fn().mockResolvedValue(seededPolicies),
    updateSlaPolicy: vi.fn(),
    calendars: vi.fn().mockResolvedValue([makeCalendar()]),
    createCalendar: vi.fn(),
    updateCalendar: vi.fn(),
    calendarHolidays: vi.fn().mockResolvedValue([]),
    mailStatus: vi.fn().mockResolvedValue(makeMailStatus()),
  }
}
