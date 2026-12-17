import { request, toQueryString, type RequestOptions } from './client'
import type {
  CalendarInput,
  Category,
  CreateTeamInput,
  CreateTicketInput,
  CurrentUser,
  Escalation,
  Holiday,
  MailStatus,
  Paged,
  PersonRef,
  Priority,
  SlaPolicy,
  SlaPolicyInput,
  Team,
  TicketComment,
  TicketDetail,
  TicketListQuery,
  TicketStatus,
  TicketSummary,
  UpdateTeamInput,
  UpdateTicketInput,
  WorkingCalendar,
} from './types'

/** Every call the frontend makes to the API, in one place (and one place to mock in tests). */
export const api = {
  login: (email: string, password: string, rememberMe = false) =>
    request<CurrentUser>('POST', '/api/auth/login', { email, password, rememberMe }),
  logout: () => request<void>('POST', '/api/auth/logout'),
  me: () => request<CurrentUser>('GET', '/api/auth/me'),

  categories: () => request<Category[]>('GET', '/api/categories'),
  agents: () => request<PersonRef[]>('GET', '/api/agents'),

  listTickets: (query: TicketListQuery = {}, options?: RequestOptions) =>
    request<Paged<TicketSummary>>(
      'GET',
      `/api/tickets${toQueryString({
        status: query.status,
        priority: query.priority,
        categoryId: query.categoryId,
        assignee: query.assignee,
        teamId: query.teamId,
        sla: query.sla,
        search: query.search,
        sort: query.sort,
        page: query.page,
        pageSize: query.pageSize,
      })}`,
      undefined,
      options,
    ),
  getTicket: (id: number) => request<TicketDetail>('GET', `/api/tickets/${id}`),
  createTicket: (input: CreateTicketInput) => request<TicketDetail>('POST', '/api/tickets', input),
  updateTicket: (id: number, input: UpdateTicketInput, options?: RequestOptions) =>
    request<TicketDetail>('PATCH', `/api/tickets/${id}`, input, options),
  assignTicket: (id: number, version: number, assigneeId: string | null, options?: RequestOptions) =>
    request<TicketDetail>('POST', `/api/tickets/${id}/assign`, { version, assigneeId }, options),
  changeStatus: (id: number, version: number, status: TicketStatus, resolution?: string) =>
    request<TicketDetail>('POST', `/api/tickets/${id}/status`, { version, status, resolution }),

  comments: (ticketId: number) => request<TicketComment[]>('GET', `/api/tickets/${ticketId}/comments`),
  addComment: (ticketId: number, body: string, isInternal: boolean) =>
    request<TicketComment>('POST', `/api/tickets/${ticketId}/comments`, { body, isInternal }),
  editComment: (ticketId: number, commentId: number, body: string) =>
    request<TicketComment>('PATCH', `/api/tickets/${ticketId}/comments/${commentId}`, { body }),
  deleteComment: (ticketId: number, commentId: number) =>
    request<void>('DELETE', `/api/tickets/${ticketId}/comments/${commentId}`),

  teams: () => request<Team[]>('GET', '/api/teams'),
  team: (id: number) => request<Team>('GET', `/api/teams/${id}`),
  createTeam: (input: CreateTeamInput) => request<Team>('POST', '/api/teams', input),
  updateTeam: (id: number, input: UpdateTeamInput) => request<Team>('PATCH', `/api/teams/${id}`, input),
  addTeamMember: (teamId: number, userId: string) => request<Team>('PUT', `/api/teams/${teamId}/members/${userId}`),
  removeTeamMember: (teamId: number, userId: string) => request<void>('DELETE', `/api/teams/${teamId}/members/${userId}`),

  /** This person's own notifications: missed or nearly-missed targets on the teams they lead, newest first. */
  escalations: (options: { unacknowledged?: boolean } = {}) =>
    request<Escalation[]>(
      'GET',
      `/api/escalations${toQueryString({ unacknowledged: options.unacknowledged ? 'true' : undefined })}`,
      undefined,
      // The bell can wait for the page's own data.
      { priority: 'low' },
    ),
  acknowledgeEscalation: (id: number) => request<void>('POST', `/api/escalations/${id}/acknowledge`),

  // Admin settings: SLA targets and working hours.
  slaPolicies: () => request<SlaPolicy[]>('GET', '/api/sla/policies'),
  updateSlaPolicy: (priority: Priority, input: SlaPolicyInput) =>
    request<SlaPolicy>('PUT', `/api/sla/policies/${priority}`, input),
  calendars: () => request<WorkingCalendar[]>('GET', '/api/calendars'),
  createCalendar: (input: CalendarInput) => request<WorkingCalendar>('POST', '/api/calendars', input),
  /** Fields left out stay as they are. */
  updateCalendar: (id: number, input: Partial<CalendarInput>) =>
    request<WorkingCalendar>('PATCH', `/api/calendars/${id}`, input),
  /** Defaults to the next 12 months; from/to are yyyy-MM-dd, inclusive. */
  calendarHolidays: (id: number, range: { from?: string; to?: string } = {}) =>
    request<Holiday[]>('GET', `/api/calendars/${id}/holidays${toQueryString(range)}`),

  /** Admins: whether notification emails are going out. */
  mailStatus: () => request<MailStatus>('GET', '/api/admin/mail/status'),
}
