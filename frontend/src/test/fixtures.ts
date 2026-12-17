import type {
  CurrentUser,
  Escalation,
  Holiday,
  MailStatus,
  Paged,
  SlaClockView,
  SlaPolicy,
  Team,
  TeamMember,
  TicketComment,
  TicketDetail,
  TicketSla,
  TicketSummary,
  WorkingCalendar,
} from '../api/types'

export const staffUser: CurrentUser = {
  id: 'staff-1',
  email: 'staff@ticketline.test',
  displayName: 'Priya Shah',
  department: 'Finance',
  roles: ['Staff'],
}

export const agentUser: CurrentUser = {
  id: 'agent-1',
  email: 'agent@ticketline.test',
  displayName: 'Tom Reid',
  department: 'IT Service Desk',
  roles: ['Agent'],
}

export const adminUser: CurrentUser = {
  id: 'admin-1',
  email: 'admin@ticketline.test',
  displayName: 'Alex Morgan',
  department: 'IT Service Desk',
  roles: ['Admin'],
}

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString()
export const minutesFromNow = (minutes: number) => new Date(Date.now() + minutes * 60_000).toISOString()

/** No clocks (e.g. a ticket raised before targets existed). The default, so older tests are unaffected. */
export const NO_SLA: TicketSla = { firstResponse: null, resolution: null }

/** One clock: running, due in 3 hours, on a 4-hour business-hours target, unless overridden. */
export function makeClock(overrides: Partial<SlaClockView> = {}): SlaClockView {
  return {
    state: 'Running',
    dueAt: minutesFromNow(180),
    metAt: null,
    breachedAt: null,
    targetMinutes: 240,
    usesBusinessHours: true,
    ...overrides,
  }
}

/** Both clocks; pass null to leave one out. */
export function makeSla(
  firstResponse: Partial<SlaClockView> | null = {},
  resolution: Partial<SlaClockView> | null = { targetMinutes: 1440, dueAt: minutesFromNow(1200) },
): TicketSla {
  return {
    firstResponse: firstResponse ? makeClock({ targetMinutes: 60, ...firstResponse }) : null,
    resolution: resolution ? makeClock(resolution) : null,
  }
}

/** What staff get: the resolution clock's state and due time only. */
export function makeStaffSla(resolution: Partial<SlaClockView> = {}): TicketSla {
  return {
    firstResponse: null,
    resolution: makeClock({ metAt: null, breachedAt: null, ...resolution }),
  }
}

export function makeEscalation(overrides: Partial<Escalation> = {}): Escalation {
  return {
    id: 1,
    kind: 'Breached',
    clockKind: 'Resolution',
    occurredAt: minutesAgo(5),
    acknowledgedAt: null,
    priorityBefore: 'High',
    priorityAfter: 'Critical',
    ticket: { id: 1042, reference: 'TL-1042', title: "Payroll system won't load for anyone in Finance", priority: 'Critical' },
    ...overrides,
  }
}

export function makeTicketSummary(overrides: Partial<TicketSummary> = {}): TicketSummary {
  const id = overrides.id ?? 1042
  return {
    id,
    reference: `TL-${id}`,
    title: "Payroll system won't load for anyone in Finance",
    status: 'Open',
    priority: 'Critical',
    category: 'Software',
    requester: { id: staffUser.id, displayName: staffUser.displayName },
    assignee: { id: agentUser.id, displayName: agentUser.displayName },
    team: { id: 1, name: 'Service Desk' },
    sla: NO_SLA,
    createdAt: minutesAgo(12),
    updatedAt: minutesAgo(5),
    lastActivityAt: minutesAgo(5),
    ...overrides,
  }
}

export function makeTicketDetail(overrides: Partial<TicketDetail> = {}): TicketDetail {
  const id = overrides.id ?? 1042
  return {
    id,
    reference: `TL-${id}`,
    title: "Payroll system won't load for anyone in Finance",
    description: 'Since about 9:10 the payroll app shows a blank screen after signing in.',
    status: 'Open',
    impact: 'High',
    urgency: 'High',
    priority: 'Critical',
    category: { id: 2, name: 'Software' },
    affectedDevice: null,
    department: 'Finance',
    location: 'Floor 3, east wing',
    requester: { id: staffUser.id, displayName: staffUser.displayName },
    assignee: { id: agentUser.id, displayName: agentUser.displayName },
    team: { id: 1, name: 'Service Desk' },
    sla: NO_SLA,
    resolution: null,
    createdAt: minutesAgo(12),
    updatedAt: minutesAgo(5),
    resolvedAt: null,
    closedAt: null,
    version: 7,
    ...overrides,
  }
}

export function makeComment(overrides: Partial<TicketComment> = {}): TicketComment {
  return {
    id: 1,
    author: { id: staffUser.id, displayName: staffUser.displayName },
    fromSupport: false,
    body: 'Tried Chrome and Edge, same blank screen.',
    isInternal: false,
    isDeleted: false,
    createdAt: minutesAgo(10),
    editedAt: null,
    canEdit: false,
    canDelete: false,
    ...overrides,
  }
}

export function paged<T>(items: T[], totalCount = items.length): Paged<T> {
  return { items, page: 1, pageSize: 25, totalCount }
}

export function makeMember(overrides: Partial<TeamMember> = {}): TeamMember {
  return {
    id: agentUser.id,
    displayName: agentUser.displayName,
    isActive: true,
    lastAssignedAt: null,
    ...overrides,
  }
}

export function makeTeam(overrides: Partial<Team> = {}): Team {
  return {
    id: 1,
    name: 'Service Desk',
    isActive: true,
    calendar: { id: 1, name: 'UK – England & Wales' },
    lead: { id: adminUser.id, displayName: adminUser.displayName },
    members: [
      makeMember({ lastAssignedAt: minutesAgo(30) }),
      makeMember({ id: adminUser.id, displayName: adminUser.displayName }),
    ],
    openTickets: 4,
    ...overrides,
  }
}

/** The seeded targets: business hours, flagged at 75%. */
export const seededPolicies: SlaPolicy[] = [
  { priority: 'Critical', priorityLabel: 'P1 Critical', firstResponseMinutes: 15, resolutionMinutes: 240, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'High', priorityLabel: 'P2 High', firstResponseMinutes: 60, resolutionMinutes: 480, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'Medium', priorityLabel: 'P3 Medium', firstResponseMinutes: 240, resolutionMinutes: 1440, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'Low', priorityLabel: 'P4 Low', firstResponseMinutes: 480, resolutionMinutes: 2880, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'Planning', priorityLabel: 'P5 Planning', firstResponseMinutes: 960, resolutionMinutes: 4800, usesBusinessHours: true, atRiskPercent: 75 },
]

export function makeCalendar(overrides: Partial<WorkingCalendar> = {}): WorkingCalendar {
  return {
    id: 1,
    name: 'UK – England & Wales',
    timeZoneId: 'Europe/London',
    holidayDivision: 'england-and-wales',
    workDays: 'Weekdays',
    opensAt: '09:00',
    closesAt: '17:00',
    teamCount: 3,
    ...overrides,
  }
}

export function makeHoliday(overrides: Partial<Holiday> = {}): Holiday {
  return { date: '2026-12-25', title: 'Christmas Day', source: 'GovUk', ...overrides }
}

export function makeMailStatus(overrides: Partial<MailStatus> = {}): MailStatus {
  return {
    enabled: true,
    smtpHost: 'smtp.example.com',
    smtpPort: 587,
    from: 'Ticketline <support@example.com>',
    outbox: { pending: 2, sending: 0, sent: 41, failed: 1, merged: 3 },
    oldestPendingAgeSeconds: 90,
    lastSentAt: '2026-12-17T09:40:00Z',
    lastFailure: { at: '2026-12-17T08:15:00Z', error: '451 4.3.0 Temporary local problem, please try again later' },
    ...overrides,
  }
}
