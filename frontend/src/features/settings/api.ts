import { request, toQueryString } from '../../api/client'
import type { Priority } from '../../api/types'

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

export const settingsApi = {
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
}
