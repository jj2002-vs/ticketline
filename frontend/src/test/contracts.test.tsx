// The API's real responses (contracts/*.json, written by the backend's ContractSampleTests) against the frontend:
// - when TypeScript compiles (npm test runs tsc -p tsconfig.contracts.json first), every sample must fit its type
//   in src/api/types.ts, with no field missing, renamed or unknown;
// - at run time, every enum value must be one the frontend knows, and the main screens must render the samples.
// If the API changes on purpose: run the backend tests with UPDATE_CONTRACTS=1, then fix the types until this passes.

import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, request, type ProblemDetails } from '../api/client'
import type {
  Category,
  CurrentUser,
  Escalation,
  EscalationKind,
  Holiday,
  HolidayDivision,
  MailStatus,
  Impact,
  Paged,
  PersonRef,
  Priority,
  Role,
  SlaClockKind,
  SlaClockView,
  SlaPolicy,
  SlaState,
  Team,
  TicketComment,
  TicketDetail,
  TicketStatus,
  TicketSummary,
  WorkingCalendar,
} from '../api/types'
import { contract } from './contractTypes'
import { renderApp } from './render'

import mailStatusJson from '../../../contracts/admin-mail-status.json'
import agentsJson from '../../../contracts/agents.json'
import meAdminJson from '../../../contracts/auth-me-admin.json'
import meAgentJson from '../../../contracts/auth-me-agent.json'
import meStaffJson from '../../../contracts/auth-me-staff.json'
import calendarsJson from '../../../contracts/calendars.json'
import categoriesJson from '../../../contracts/categories.json'
import commentsJson from '../../../contracts/comments.json'
import escalationsJson from '../../../contracts/escalations.json'
import holidaysJson from '../../../contracts/holidays.json'
import problemJson from '../../../contracts/problem-validation.json'
import policiesJson from '../../../contracts/sla-policies.json'
import teamsJson from '../../../contracts/teams.json'
import ticketAgentJson from '../../../contracts/ticket-agent.json'
import ticketStaffJson from '../../../contracts/ticket-staff.json'
import ticketsAgentJson from '../../../contracts/tickets-agent.json'
import ticketsStaffJson from '../../../contracts/tickets-staff.json'

vi.mock('../api/endpoints', async () => ({ api: (await import('./mockApi')).createMockApi() }))
import { api } from '../api/endpoints'

const samples = {
  mailStatus: contract<MailStatus>()(mailStatusJson),
  agents: contract<PersonRef[]>()(agentsJson),
  meAdmin: contract<CurrentUser>()(meAdminJson),
  meAgent: contract<CurrentUser>()(meAgentJson),
  meStaff: contract<CurrentUser>()(meStaffJson),
  calendars: contract<WorkingCalendar[]>()(calendarsJson),
  categories: contract<Category[]>()(categoriesJson),
  comments: contract<TicketComment[]>()(commentsJson),
  escalations: contract<Escalation[]>()(escalationsJson),
  holidays: contract<Holiday[]>()(holidaysJson),
  problem: contract<ProblemDetails>()(problemJson),
  policies: contract<SlaPolicy[]>()(policiesJson),
  teams: contract<Team[]>()(teamsJson),
  ticketAgent: contract<TicketDetail>()(ticketAgentJson),
  ticketStaff: contract<TicketDetail>()(ticketStaffJson),
  ticketsAgent: contract<Paged<TicketSummary>>()(ticketsAgentJson),
  ticketsStaff: contract<Paged<TicketSummary>>()(ticketsStaffJson),
}

// Each list must name every member of its type and nothing else, so a new enum value fails tsc here too.
const known = <T extends string>(values: Record<T, true>) => new Set<string>(Object.keys(values))
const STATUSES = known<TicketStatus>({ New: true, Open: true, Pending: true, Resolved: true, Closed: true })
const PRIORITIES = known<Priority>({ Critical: true, High: true, Medium: true, Low: true, Planning: true })
const LEVELS = known<Impact>({ Low: true, Medium: true, High: true })
const SLA_STATES = known<SlaState>({ Running: true, Paused: true, AtRisk: true, Breached: true, Met: true, Stopped: true })
const ESCALATION_KINDS = known<EscalationKind>({ AtRisk: true, Breached: true })
const CLOCK_KINDS = known<SlaClockKind>({ FirstResponse: true, Resolution: true })
const ROLES = known<Role>({ Staff: true, Agent: true, Admin: true })
const DIVISIONS = known<HolidayDivision>({ 'england-and-wales': true, scotland: true, 'northern-ireland': true })
const HOLIDAY_SOURCES = known<Holiday['source']>({ GovUk: true, Manual: true })

/** When the samples were captured: Thursday 14 January 2027, 09:30 in London. */
const CAPTURED_AT = new Date('2027-01-14T09:30:00Z')

describe('API contract samples', () => {
  it('only use enum values the frontend knows', () => {
    const wrong: string[] = []
    const check = (where: string, value: string | null | undefined, allowed: Set<string>) => {
      if (value != null && !allowed.has(value)) wrong.push(`${where}: ${value}`)
    }
    const checkClock = (where: string, clock: SlaClockView | null) => check(`${where}.state`, clock?.state, SLA_STATES)
    const checkTicket = (where: string, ticket: TicketSummary | TicketDetail) => {
      check(`${where}.status`, ticket.status, STATUSES)
      check(`${where}.priority`, ticket.priority, PRIORITIES)
      if ('impact' in ticket) {
        check(`${where}.impact`, ticket.impact, LEVELS)
        check(`${where}.urgency`, ticket.urgency, LEVELS)
      }
      checkClock(`${where}.sla.firstResponse`, ticket.sla?.firstResponse ?? null)
      checkClock(`${where}.sla.resolution`, ticket.sla?.resolution ?? null)
    }

    for (const [name, page] of [['tickets-agent', samples.ticketsAgent], ['tickets-staff', samples.ticketsStaff]] as const) {
      page.items.forEach((ticket, i) => checkTicket(`${name}.items[${i}]`, ticket))
    }
    checkTicket('ticket-agent', samples.ticketAgent)
    checkTicket('ticket-staff', samples.ticketStaff)
    samples.escalations.forEach((e, i) => {
      check(`escalations[${i}].kind`, e.kind, ESCALATION_KINDS)
      check(`escalations[${i}].clockKind`, e.clockKind, CLOCK_KINDS)
      check(`escalations[${i}].priorityBefore`, e.priorityBefore, PRIORITIES)
      check(`escalations[${i}].priorityAfter`, e.priorityAfter, PRIORITIES)
      check(`escalations[${i}].ticket.priority`, e.ticket.priority, PRIORITIES)
    })
    for (const me of [samples.meStaff, samples.meAgent, samples.meAdmin]) {
      me.roles.forEach((role) => check(`auth-me(${me.email}).roles`, role, ROLES))
    }
    samples.policies.forEach((p, i) => check(`sla-policies[${i}].priority`, p.priority, PRIORITIES))
    samples.calendars.forEach((c, i) => check(`calendars[${i}].holidayDivision`, c.holidayDivision, DIVISIONS))
    samples.holidays.forEach((h, i) => check(`holidays[${i}].source`, h.source, HOLIDAY_SOURCES))

    expect(wrong).toEqual([])
  })

  it('turns a validation error into field messages', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(new Response(JSON.stringify(samples.problem), { status: 400, statusText: 'Bad Request' })),
    )
    try {
      const error = await request('POST', '/api/tickets', {}).catch((caught: unknown) => caught)

      expect(error).toBeInstanceOf(ApiError)
      const apiError = error as ApiError
      expect(apiError.status).toBe(400)
      expect(apiError.title).toBe(samples.problem.title)
      expect(Object.keys(apiError.fieldErrors)).toEqual(Object.keys(samples.problem.errors ?? {}))
      expect(apiError.summary).toBe(Object.values(samples.problem.errors ?? {})[0][0])
    } finally {
      vi.unstubAllGlobals()
    }
  })
})

describe('screens with the API contract samples', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(CAPTURED_AT)
    vi.mocked(api.categories).mockResolvedValue(samples.categories)
    vi.mocked(api.agents).mockResolvedValue(samples.agents)
    vi.mocked(api.teams).mockResolvedValue(samples.teams)
    vi.mocked(api.escalations).mockResolvedValue(samples.escalations.filter((e) => e.acknowledgedAt === null))
    vi.mocked(api.calendars).mockResolvedValue(samples.calendars)
    vi.mocked(api.slaPolicies).mockResolvedValue(samples.policies)
    vi.mocked(api.calendarHolidays).mockResolvedValue(samples.holidays)
    vi.mocked(api.mailStatus).mockResolvedValue(samples.mailStatus)
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  const listPane = () => screen.getByRole('region', { name: 'Ticket list' })
  const ticket = (id: number) => samples.ticketsAgent.items.find((t) => t.id === id)!

  it('shows the agent queue with SLA chips and team tags', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(samples.ticketsAgent)
    renderApp('/tickets', { user: samples.meAgent })

    const breached = ticket(1002)
    const row = await within(listPane()).findByRole('link', { name: new RegExp(breached.title) })
    expect(within(row).getByText('Breached')).toBeInTheDocument()
    expect(within(row).getByText(breached.team!.name)).toBeInTheDocument()
    for (const other of samples.ticketsAgent.items) {
      expect(within(listPane()).getByRole('link', { name: new RegExp(other.title) })).toBeInTheDocument()
    }
  })

  it("shows staff their own tickets, without the agents' SLA chips", async () => {
    vi.mocked(api.listTickets).mockResolvedValue(samples.ticketsStaff)
    renderApp('/tickets', { user: samples.meStaff })

    for (const own of samples.ticketsStaff.items) {
      const row = await within(listPane()).findByRole('link', { name: new RegExp(own.title) })
      expect(row.querySelector('.sla-chip')).toBeNull()
    }
  })

  it('shows an agent the ticket with its Service targets and the whole conversation', async () => {
    vi.mocked(api.getTicket).mockResolvedValue(samples.ticketAgent)
    vi.mocked(api.comments).mockResolvedValue(samples.comments)
    renderApp(`/tickets/${samples.ticketAgent.id}`, { user: samples.meAgent })

    expect(await screen.findByRole('heading', { name: samples.ticketAgent.title })).toBeInTheDocument()
    const targets = await screen.findByRole('region', { name: 'Service targets' })
    expect(within(targets).getByText(/Met at/)).toBeInTheDocument()
    const internal = samples.comments.find((c) => c.isInternal)!
    expect(await screen.findByText(internal.body!)).toBeInTheDocument()
    expect(screen.getByText('This comment was deleted.')).toBeInTheDocument()
  })

  it('shows the requester when their ticket should be fixed, and none of the internal detail', async () => {
    vi.mocked(api.getTicket).mockResolvedValue(samples.ticketStaff)
    vi.mocked(api.comments).mockResolvedValue(samples.comments.filter((c) => !c.isInternal))
    renderApp(`/tickets/${samples.ticketStaff.id}`, { user: samples.meStaff })

    expect(await screen.findByText(/We aim to fix this by/)).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Service targets' })).not.toBeInTheDocument()
  })

  it("lists the team lead's escalations in the notifications bell", async () => {
    const unread = samples.escalations.filter((e) => e.acknowledgedAt === null)
    const { user } = renderApp('/tickets', { user: samples.meAdmin })

    await user.click(await screen.findByRole('button', { name: `Notifications, ${unread.length} unread` }))

    const panel = screen.getByRole('region', { name: 'Notifications' })
    const breach = unread[0]
    expect(within(panel).getByRole('link', { name: new RegExp(breach.ticket.reference) })).toBeInTheDocument()
    expect(within(panel).getByText(new RegExp(breach.ticket.title))).toBeInTheDocument()
    expect(within(panel).getByText(/Priority raised P4 → P3/)).toBeInTheDocument()
  })

  it('shows admins every team with its lead and members', async () => {
    renderApp('/admin/teams', { user: samples.meAdmin })

    const page = await screen.findByRole('main', { name: 'Teams' })
    for (const team of samples.teams) {
      const card = await within(page).findByRole('region', { name: team.name })
      if (team.lead) {
        expect(within(card).getByRole('combobox', { name: 'Team lead' })).toHaveValue(team.lead.id)
      }
      const members = within(card).getByRole('list', { name: 'Members' })
      for (const member of team.members.filter((m) => m.isActive)) {
        expect(within(members).getByText(member.displayName)).toBeInTheDocument()
      }
    }
  })

  it('shows admins the SLA target for every priority', async () => {
    renderApp('/admin/sla', { user: samples.meAdmin })

    for (const policy of samples.policies) {
      expect(await screen.findByRole('form', { name: policy.priorityLabel })).toBeInTheDocument()
    }
  })

  it('shows admins whether email is going out', async () => {
    renderApp('/admin/email', { user: samples.meAdmin })

    const server = await screen.findByRole('region', { name: 'Mail server' })
    expect(within(server).getByText(`${samples.mailStatus.smtpHost}:${samples.mailStatus.smtpPort}`)).toBeInTheDocument()
    const outbox = screen.getByRole('region', { name: 'Outbox' })
    expect(within(outbox).getByText(samples.mailStatus.lastFailure!.error)).toBeInTheDocument()
  })

  it("shows admins each calendar's working hours and upcoming bank holidays", async () => {
    const { user } = renderApp('/admin/calendars', { user: samples.meAdmin })

    const calendar = samples.calendars[0]
    const card = await screen.findByRole('region', { name: calendar.name })
    expect(within(card).getByText(new RegExp(`${calendar.opensAt}–${calendar.closesAt}`))).toBeInTheDocument()
    await user.click(within(card).getByText('Upcoming bank holidays'))
    const list = await within(card).findByRole('list', { name: `Bank holidays for ${calendar.name}` })
    expect(within(list).getByText(new RegExp(samples.holidays[0].title))).toBeInTheDocument()
  })
})
