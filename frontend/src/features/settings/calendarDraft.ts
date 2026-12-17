import { ApiError, OFFLINE_MESSAGE } from '../../api/client'
import type { CalendarInput, HolidayDivision, WorkingCalendar } from '../../api/types'
import { formatWorkDays, parseWorkDays, type Day } from './format'

/** Longest name the API accepts. */
export const NAME_MAX = 80

export interface CalendarDraft {
  name: string
  timeZoneId: string
  holidayDivision: HolidayDivision
  days: Day[]
  opensAt: string
  closesAt: string
}

export type Field = 'name' | 'timeZoneId' | 'holidayDivision' | 'workDays' | 'opensAt' | 'closesAt'
export type FieldErrors = Partial<Record<Field, string>>

export const NEW_CALENDAR: CalendarDraft = {
  name: '',
  timeZoneId: 'Europe/London',
  holidayDivision: 'england-and-wales',
  days: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'],
  opensAt: '09:00',
  closesAt: '17:00',
}

export function toDraft(calendar: WorkingCalendar): CalendarDraft {
  return {
    name: calendar.name,
    timeZoneId: calendar.timeZoneId,
    holidayDivision: calendar.holidayDivision,
    days: parseWorkDays(calendar.workDays),
    opensAt: calendar.opensAt,
    closesAt: calendar.closesAt,
  }
}

export function toInput(draft: CalendarDraft): CalendarInput {
  return {
    name: draft.name.trim(),
    timeZoneId: draft.timeZoneId,
    holidayDivision: draft.holidayDivision,
    workDays: formatWorkDays(draft.days),
    opensAt: draft.opensAt,
    closesAt: draft.closesAt,
  }
}

/** Only the fields that differ, so a save never overwrites what someone else changed in the meantime. */
export function changes(draft: CalendarDraft, calendar: WorkingCalendar): Partial<CalendarInput> {
  const input = toInput(draft)
  const current = toInput(toDraft(calendar))
  return Object.fromEntries(
    (Object.keys(input) as (keyof CalendarInput)[])
      .filter((key) => input[key] !== current[key])
      .map((key) => [key, input[key]]),
  )
}

export function sameCalendar(a: WorkingCalendar, b: WorkingCalendar): boolean {
  return (Object.keys(a) as (keyof WorkingCalendar)[]).every((key) => a[key] === b[key])
}

export function check(draft: CalendarDraft): FieldErrors {
  const errors: FieldErrors = {}
  const name = draft.name.trim()
  if (!name) errors.name = 'Give these working hours a name.'
  else if (name.length > NAME_MAX) errors.name = `Keep this to ${NAME_MAX} characters or fewer.`
  if (draft.days.length === 0) errors.workDays = 'Choose at least one working day.'
  if (!draft.opensAt) errors.opensAt = 'Enter an opening time.'
  if (!draft.closesAt) errors.closesAt = 'Enter a closing time.'
  else if (draft.opensAt && draft.opensAt >= draft.closesAt) errors.closesAt = 'Closing time has to be after opening time.'
  return errors
}

/** Server problems as field messages: validation errors by field, and a name clash (409) on the name. */
export function serverErrors(failure: unknown): { fields: FieldErrors; form: string | null } {
  if (failure instanceof ApiError) {
    if (failure.status === 409) return { fields: { name: failure.detail ?? failure.title }, form: null }
    const fields: FieldErrors = failure.fieldMessages
    if (Object.keys(fields).length > 0) return { fields, form: null }
    return { fields: {}, form: failure.summary }
  }
  return { fields: {}, form: OFFLINE_MESSAGE }
}
