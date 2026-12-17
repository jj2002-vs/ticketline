import type { HolidayDivision, WorkingCalendar } from '../../api/types'

export const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] as const
export type Day = (typeof DAYS)[number]

const WEEKDAYS: readonly Day[] = DAYS.slice(0, 5)

export function shortDay(day: Day): string {
  return day.slice(0, 3)
}

/** Reads the server's WorkWeek names ("Weekdays, Saturday") into days, in week order. */
export function parseWorkDays(value: string): Day[] {
  const names = new Set(value.split(',').map((part) => part.trim().toLowerCase()))
  return DAYS.filter(
    (day) => names.has(day.toLowerCase()) || (names.has('weekdays') && WEEKDAYS.includes(day)),
  )
}

/** Writes days as the server's WorkWeek names: "Weekdays" for Monday–Friday, then any others by name. */
export function formatWorkDays(days: readonly Day[]): string {
  const chosen = new Set(days)
  const allWeekdays = WEEKDAYS.every((day) => chosen.has(day))
  const names = DAYS.filter((day) => chosen.has(day) && !(allWeekdays && WEEKDAYS.includes(day)))
  return [...(allWeekdays ? ['Weekdays'] : []), ...names].join(', ')
}

/** "Every day", "Mon–Fri", "Mon–Sat", "Sat, Sun", "Mon, Wed, Fri": runs of three or more days get a dash. */
export function describeWorkDays(value: string): string {
  const days = parseWorkDays(value)
  if (days.length === DAYS.length) return 'Every day'
  if (days.length === 0) return 'No working days'

  const runs: Day[][] = []
  for (const day of days) {
    const run = runs[runs.length - 1]
    const previous = run?.[run.length - 1]
    if (run && previous && DAYS.indexOf(day) === DAYS.indexOf(previous) + 1) run.push(day)
    else runs.push([day])
  }
  return runs
    .flatMap((run) =>
      run.length >= 3 ? [`${shortDay(run[0]!)}–${shortDay(run[run.length - 1]!)}`] : run.map(shortDay),
    )
    .join(', ')
}

export const DIVISION_LABELS: Record<HolidayDivision, string> = {
  'england-and-wales': 'England and Wales',
  scotland: 'Scotland',
  'northern-ireland': 'Northern Ireland',
}

export const DIVISIONS = Object.keys(DIVISION_LABELS) as HolidayDivision[]

export function divisionLabel(division: string): string {
  return DIVISION_LABELS[division as HolidayDivision] ?? division
}

/** The time zones offered on the settings screen. A calendar using another zone keeps it as an extra option. */
export const TIME_ZONES: readonly { id: string; label: string }[] = [
  { id: 'Europe/London', label: 'London (UK)' },
  { id: 'Europe/Dublin', label: 'Dublin (Ireland)' },
  { id: 'Europe/Paris', label: 'Paris (Central Europe)' },
  { id: 'America/New_York', label: 'New York (US Eastern)' },
  { id: 'UTC', label: 'UTC' },
]

export function timeZoneLabel(id: string): string {
  return TIME_ZONES.find((zone) => zone.id === id)?.label ?? id
}

/** "Mon–Fri, 09:00–17:00 · London (UK) · England and Wales bank holidays" */
export function describeCalendar(calendar: WorkingCalendar): string {
  return [
    `${describeWorkDays(calendar.workDays)}, ${calendar.opensAt}–${calendar.closesAt}`,
    timeZoneLabel(calendar.timeZoneId),
    `${divisionLabel(calendar.holidayDivision)} bank holidays`,
  ].join(' · ')
}

/** How many minutes a calendar is open on a working day (0 if the hours don't parse). */
export function workingDayMinutes(calendar: Pick<WorkingCalendar, 'opensAt' | 'closesAt'> | undefined): number {
  if (!calendar) return 0
  const toMinutes = (time: string) => {
    const match = /^(\d{2}):(\d{2})$/.exec(time)
    return match ? Number(match[1]) * 60 + Number(match[2]) : Number.NaN
  }
  const minutes = toMinutes(calendar.closesAt) - toMinutes(calendar.opensAt)
  return Number.isFinite(minutes) && minutes > 0 ? minutes : 0
}

/** "15m", "4h", "1h 30m", "80h". */
export function formatDuration(totalMinutes: number): string {
  const hours = Math.floor(totalMinutes / 60)
  const minutes = totalMinutes % 60
  if (hours === 0) return `${minutes}m`
  return minutes === 0 ? `${hours}h` : `${hours}h ${minutes}m`
}

/**
 * The hint under a target: "4h of working time", "40h of working time, about 5 working days", or
 * "4h round the clock". A working day is the default calendar's open hours.
 */
export function describeTarget(totalMinutes: number, usesBusinessHours: boolean, dayMinutes: number): string {
  const duration = formatDuration(totalMinutes)
  if (!usesBusinessHours) return `${duration} round the clock`
  if (dayMinutes > 0 && totalMinutes >= dayMinutes) {
    const days = Math.round((totalMinutes / dayMinutes) * 2) / 2
    return `${duration} of working time, about ${days} working ${days === 1 ? 'day' : 'days'}`
  }
  return `${duration} of working time`
}

/** "Fri 25 Dec 2026" for a yyyy-MM-dd date, whatever the viewer's time zone. */
export function holidayDate(date: string): string {
  const day = new Date(`${date}T00:00:00Z`)
  const weekday = day.toLocaleDateString('en-GB', { timeZone: 'UTC', weekday: 'short' })
  const rest = day.toLocaleDateString('en-GB', { timeZone: 'UTC', day: 'numeric', month: 'short', year: 'numeric' })
  return `${weekday} ${rest}`
}

/** "45 seconds", "12 minutes", "3 hours", "2 days". */
export function waitedFor(seconds: number): string {
  const units: [number, string][] = [
    [86_400, 'day'],
    [3_600, 'hour'],
    [60, 'minute'],
  ]
  for (const [size, name] of units) {
    if (seconds >= size) {
      const count = Math.floor(seconds / size)
      return `${count} ${name}${count === 1 ? '' : 's'}`
    }
  }
  return `${seconds} second${seconds === 1 ? '' : 's'}`
}
