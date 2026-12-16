import { request, toQueryString } from './client'
import type {
  Category,
  CreateTicketInput,
  CurrentUser,
  Paged,
  PersonRef,
  TicketComment,
  TicketDetail,
  TicketListQuery,
  TicketStatus,
  TicketSummary,
  UpdateTicketInput,
} from './types'

/** Every call the frontend makes to the API, in one place (and one place to mock in tests). */
export const api = {
  login: (email: string, password: string, rememberMe = false) =>
    request<CurrentUser>('POST', '/api/auth/login', { email, password, rememberMe }),
  logout: () => request<void>('POST', '/api/auth/logout'),
  me: () => request<CurrentUser>('GET', '/api/auth/me'),

  categories: () => request<Category[]>('GET', '/api/categories'),
  agents: () => request<PersonRef[]>('GET', '/api/agents'),

  listTickets: (query: TicketListQuery = {}) =>
    request<Paged<TicketSummary>>(
      'GET',
      `/api/tickets${toQueryString({
        status: query.status,
        priority: query.priority,
        categoryId: query.categoryId,
        assignee: query.assignee,
        search: query.search,
        sort: query.sort,
        page: query.page,
        pageSize: query.pageSize,
      })}`,
    ),
  getTicket: (id: number) => request<TicketDetail>('GET', `/api/tickets/${id}`),
  createTicket: (input: CreateTicketInput) => request<TicketDetail>('POST', '/api/tickets', input),
  updateTicket: (id: number, input: UpdateTicketInput) =>
    request<TicketDetail>('PATCH', `/api/tickets/${id}`, input),
  assignTicket: (id: number, version: number, assigneeId: string | null) =>
    request<TicketDetail>('POST', `/api/tickets/${id}/assign`, { version, assigneeId }),
  changeStatus: (id: number, version: number, status: TicketStatus, resolution?: string) =>
    request<TicketDetail>('POST', `/api/tickets/${id}/status`, { version, status, resolution }),

  comments: (ticketId: number) => request<TicketComment[]>('GET', `/api/tickets/${ticketId}/comments`),
  addComment: (ticketId: number, body: string, isInternal: boolean) =>
    request<TicketComment>('POST', `/api/tickets/${ticketId}/comments`, { body, isInternal }),
  editComment: (ticketId: number, commentId: number, body: string) =>
    request<TicketComment>('PATCH', `/api/tickets/${ticketId}/comments/${commentId}`, { body }),
  deleteComment: (ticketId: number, commentId: number) =>
    request<void>('DELETE', `/api/tickets/${ticketId}/comments/${commentId}`),
}
