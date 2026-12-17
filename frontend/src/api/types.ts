// Shapes of the Ticketline API's JSON. Enums arrive as their names, e.g. "Resolved".

export type Role = 'Staff' | 'Agent' | 'Admin'
export type TicketStatus = 'New' | 'Open' | 'Pending' | 'Resolved' | 'Closed'
export type Impact = 'Low' | 'Medium' | 'High'
export type Urgency = 'Low' | 'Medium' | 'High'
export type Priority = 'Critical' | 'High' | 'Medium' | 'Low' | 'Planning'
/** `due` puts the soonest unmet service target first. */
export type TicketSort = 'newest' | 'oldest' | 'priority' | 'updated' | 'due'

/** Where a service-level clock stands. AtRisk: 75% of the target used. */
export type SlaState = 'Running' | 'Paused' | 'AtRisk' | 'Breached' | 'Met' | 'Stopped'
/** List filter: tickets with a clock at risk, already breached, or due before the end of today. */
export type SlaFilter = 'atRisk' | 'breached' | 'dueToday'

export const TICKET_STATUSES: TicketStatus[] = ['New', 'Open', 'Pending', 'Resolved', 'Closed']
export const LEVELS: Impact[] = ['High', 'Medium', 'Low']

export interface CurrentUser {
  id: string
  email: string
  displayName: string
  department: string | null
  roles: Role[]
}

export interface PersonRef {
  id: string
  displayName: string
}

export interface Category {
  id: number
  name: string
}

export interface TicketSummary {
  id: number
  reference: string
  title: string
  status: TicketStatus
  priority: Priority
  category: string
  requester: PersonRef
  assignee: PersonRef | null
  /** The team whose queue the ticket is in (set from its category when raised). */
  team: TeamRef | null
  /** Absent from APIs older than M2; treat a missing block as no targets. */
  sla?: TicketSla | null
  createdAt: string
  updatedAt: string
  /** The later of the last change to the ticket and its newest comment this person can see. */
  lastActivityAt: string
}

export interface TicketDetail {
  id: number
  reference: string
  title: string
  description: string
  status: TicketStatus
  impact: Impact
  urgency: Urgency
  priority: Priority
  category: Category
  affectedDevice: string | null
  department: string | null
  location: string | null
  requester: PersonRef
  assignee: PersonRef | null
  /** The team whose queue the ticket is in (set from its category when raised). */
  team: TeamRef | null
  /** Absent from APIs older than M2; treat a missing block as no targets. */
  sla?: TicketSla | null
  resolution: string | null
  createdAt: string
  updatedAt: string
  resolvedAt: string | null
  closedAt: string | null
  /** Send this back with any change, so the API can refuse edits based on a stale copy (409). */
  version: number
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
}

export interface TicketComment {
  id: number
  author: PersonRef
  /** The author is an agent or admin. */
  fromSupport: boolean
  /** Null once deleted. */
  body: string | null
  isInternal: boolean
  isDeleted: boolean
  createdAt: string
  editedAt: string | null
  canEdit: boolean
  canDelete: boolean
}

export interface TicketListQuery {
  status?: TicketStatus[]
  priority?: Priority[]
  categoryId?: number
  /** "me", "unassigned" or a user ID. */
  assignee?: string
  teamId?: number
  sla?: SlaFilter
  search?: string
  sort?: TicketSort
  page?: number
  pageSize?: number
}

export interface CreateTicketInput {
  title: string
  description: string
  categoryId: number
  urgency: Urgency
  affectedDevice?: string
  location?: string
  /** Agents only. */
  impact?: Impact
}

export interface UpdateTicketInput {
  version: number
  title?: string
  description?: string
  categoryId?: number
  impact?: Impact
  urgency?: Urgency
  /** An empty string clears it. */
  affectedDevice?: string
  location?: string
  /** Agents only. Moving to a team the assignee isn't in clears the assignee. */
  teamId?: number
}

export interface TeamRef {
  id: number
  name: string
}

export interface CalendarRef {
  id: number
  name: string
}

export interface TeamMember {
  id: string
  displayName: string
  /** False for former members: they keep their history but get no new tickets. */
  isActive: boolean
  /** When round-robin last gave them one of this team's tickets. */
  lastAssignedAt: string | null
}

/** A team and everyone who has ever been in it (active members first). */
export interface Team {
  id: number
  name: string
  isActive: boolean
  /** The working hours its service targets count in. */
  calendar: CalendarRef
  lead: PersonRef | null
  members: TeamMember[]
  /** New, Open and Pending tickets in the team's queue. */
  openTickets: number
}

export interface CreateTeamInput {
  name: string
  calendarId: number
}

export interface UpdateTeamInput {
  name?: string
  /** Must be an active member of the team. */
  leadId?: string
  /** Leaves the team without a lead (don't send leadId as well). */
  clearLead?: true
  isActive?: boolean
}

/**
 * One service-level clock. Staff only ever get the resolution clock, with just `state` and `dueAt`
 * (the other fields null).
 */
export interface SlaClockView {
  state: SlaState
  /** Null while paused. */
  dueAt: string | null
  metAt: string | null
  breachedAt: string | null
  /** Null for staff, who only see the state and due time. */
  targetMinutes: number | null
  /** The target counts working hours only (the team's calendar), not round the clock. Null for staff. */
  usesBusinessHours: boolean | null
}

export interface TicketSla {
  /** Null for staff, and for tickets raised before targets existed. */
  firstResponse: SlaClockView | null
  resolution: SlaClockView | null
}

export type EscalationKind = 'AtRisk' | 'Breached'
export type SlaClockKind = 'FirstResponse' | 'Resolution'

/** A missed or nearly-missed target, for the team lead's notifications. */
export interface Escalation {
  id: number
  kind: EscalationKind
  clockKind: SlaClockKind
  occurredAt: string
  acknowledgedAt: string | null
  /** Set when the breach raised the ticket's priority. */
  priorityBefore: Priority | null
  priorityAfter: Priority | null
  ticket: { id: number; reference: string; title: string; priority: Priority }
}

// ---- Admin settings: SLA targets and working hours ----

/** One priority's targets. Minutes are working minutes when usesBusinessHours, otherwise round the clock. */
export interface SlaPolicy {
  priority: Priority
  /** "P1 Critical" … "P5 Planning". */
  priorityLabel: string
  firstResponseMinutes: number
  resolutionMinutes: number
  usesBusinessHours: boolean
  /** How far through the target a ticket is flagged as at risk, 50–95. */
  atRiskPercent: number
}

export type SlaPolicyInput = Omit<SlaPolicy, 'priority' | 'priorityLabel'>

/** The bank-holiday lists the server knows (GOV.UK's division keys). */
export type HolidayDivision = 'england-and-wales' | 'scotland' | 'northern-ireland'

/**
 * Working hours that SLA clocks count against. workDays is the server's WorkWeek names, comma separated:
 * "Weekdays", "Weekdays, Saturday", "Monday, Wednesday". Times are "HH:mm" in the calendar's time zone.
 */
export interface WorkingCalendar {
  id: number
  name: string
  timeZoneId: string
  holidayDivision: HolidayDivision
  workDays: string
  opensAt: string
  closesAt: string
  teamCount: number
}

export type CalendarInput = Omit<WorkingCalendar, 'id' | 'teamCount'>

export interface Holiday {
  /** yyyy-MM-dd */
  date: string
  title: string
  source: 'GovUk' | 'Manual'
}

/** How many notification emails are in each state of the outbox. */
export interface MailOutboxCounts {
  pending: number
  sending: number
  sent: number
  failed: number
  merged: number
}

/** Whether notification emails are going out (admins only). Settings come from the server's configuration. */
export interface MailStatus {
  enabled: boolean
  /** The outgoing mail server, while mail is on; never any credentials. */
  smtpHost: string | null
  smtpPort: number | null
  from: string | null
  outbox: MailOutboxCounts
  /** How long the oldest waiting email has waited, in seconds; null when none is waiting. */
  oldestPendingAgeSeconds: number | null
  lastSentAt: string | null
  /** The most recent failed send, with the reason (addresses removed). */
  lastFailure: { at: string; error: string } | null
}
