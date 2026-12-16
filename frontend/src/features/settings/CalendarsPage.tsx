import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client'
import type { CalendarInput, HolidayDivision, WorkingCalendar } from './api'
import {
  DAYS,
  DIVISIONS,
  DIVISION_LABELS,
  TIME_ZONES,
  describeCalendar,
  formatWorkDays,
  holidayDate,
  parseWorkDays,
  shortDay,
  type Day,
} from './format'
import { useCalendarHolidays, useCalendars, useCreateCalendar, useUpdateCalendar } from './queries'
import { OFFLINE } from './shared'

/** Longest name the API accepts. */
const NAME_MAX = 80

interface CalendarDraft {
  name: string
  timeZoneId: string
  holidayDivision: HolidayDivision
  days: Day[]
  opensAt: string
  closesAt: string
}

type Field = 'name' | 'timeZoneId' | 'holidayDivision' | 'workDays' | 'opensAt' | 'closesAt'
type FieldErrors = Partial<Record<Field, string>>

const NEW_CALENDAR: CalendarDraft = {
  name: '',
  timeZoneId: 'Europe/London',
  holidayDivision: 'england-and-wales',
  days: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'],
  opensAt: '09:00',
  closesAt: '17:00',
}

function toDraft(calendar: WorkingCalendar): CalendarDraft {
  return {
    name: calendar.name,
    timeZoneId: calendar.timeZoneId,
    holidayDivision: calendar.holidayDivision,
    days: parseWorkDays(calendar.workDays),
    opensAt: calendar.opensAt,
    closesAt: calendar.closesAt,
  }
}

function toInput(draft: CalendarDraft): CalendarInput {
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
function changes(draft: CalendarDraft, calendar: WorkingCalendar): Partial<CalendarInput> {
  const input = toInput(draft)
  const current = toInput(toDraft(calendar))
  return Object.fromEntries(
    (Object.keys(input) as (keyof CalendarInput)[])
      .filter((key) => input[key] !== current[key])
      .map((key) => [key, input[key]]),
  )
}

function sameCalendar(a: WorkingCalendar, b: WorkingCalendar): boolean {
  return (Object.keys(a) as (keyof WorkingCalendar)[]).every((key) => a[key] === b[key])
}

function check(draft: CalendarDraft): FieldErrors {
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
function serverErrors(failure: unknown): { fields: FieldErrors; form: string | null } {
  if (failure instanceof ApiError) {
    if (failure.status === 409) return { fields: { name: failure.detail ?? failure.title }, form: null }
    const fields = Object.fromEntries(
      Object.entries(failure.fieldErrors).map(([field, messages]) => [field, messages[0]]),
    ) as FieldErrors
    if (Object.keys(fields).length > 0) return { fields, form: null }
    return { fields: {}, form: failure.summary }
  }
  return { fields: {}, form: OFFLINE }
}

/** Admin screen: the working hours SLA clocks count against, and the bank holidays each set skips. */
export function CalendarsPage() {
  const calendars = useCalendars()
  const heading = useRef<HTMLHeadingElement>(null)

  // Arriving from the sub-nav, screen readers start at the page's heading.
  useEffect(() => {
    heading.current?.focus()
  }, [])

  return (
    <main className="admin" aria-labelledby="admin-calendars-heading">
      <title>Working hours · Ticketline</title>
      <div className="admin__inner">
        <header className="admin__header">
          <h1 id="admin-calendars-heading" className="admin__heading" tabIndex={-1} ref={heading}>
            Working hours
          </h1>
          <p className="muted">
            SLA targets set to business hours only count the time a team is working. Each team uses one set of working
            hours, which skips the bank holidays GOV.UK publishes for its part of the UK.
          </p>
        </header>

        <p className="settings-note">
          Changes apply to due times worked out from now on. Tickets already being timed keep the due times they have.
        </p>

        <AddCalendarForm />

        {calendars.isPending ? (
          <p className="muted" role="status">
            Loading working hours…
          </p>
        ) : calendars.isError ? (
          <p className="error-banner" role="alert">
            Couldn't load working hours.{' '}
            <button type="button" className="btn btn--ghost btn--small" onClick={() => void calendars.refetch()}>
              Try again
            </button>
          </p>
        ) : (
          <ul className="calendar-cards" aria-label="Working hours">
            {calendars.data.map((calendar) => (
              <li key={calendar.id}>
                <CalendarCard calendar={calendar} />
              </li>
            ))}
          </ul>
        )}
      </div>
    </main>
  )
}

function AddCalendarForm() {
  const id = useId()
  const create = useCreateCalendar()
  const [draft, setDraft] = useState(NEW_CALENDAR)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [added, setAdded] = useState<string | null>(null)

  function submit(event: FormEvent) {
    event.preventDefault()
    setFormError(null)
    setAdded(null)
    const problems = check(draft)
    setErrors(problems)
    if (Object.keys(problems).length > 0) return

    create.mutate(toInput(draft), {
      onSuccess: (calendar) => {
        setDraft(NEW_CALENDAR)
        setAdded(`Added ${calendar.name}.`)
      },
      onError: (failure) => {
        const problem = serverErrors(failure)
        setErrors(problem.fields)
        setFormError(problem.form)
      },
    })
  }

  return (
    <form className="calendar-card calendar-card--new" onSubmit={submit} noValidate aria-labelledby={`${id}-title`}>
      <h2 id={`${id}-title`} className="calendar-card__name">
        Add working hours
      </h2>
      <CalendarFields
        idPrefix={id}
        draft={draft}
        errors={errors}
        onChange={(change) => {
          setDraft((current) => ({ ...current, ...change }))
          setAdded(null)
        }}
      />
      {formError && (
        <p className="error-banner" role="alert">
          {formError}
        </p>
      )}
      <div className="calendar-card__actions">
        <button type="submit" className="btn btn--primary" disabled={create.isPending}>
          {create.isPending ? 'Adding…' : 'Add working hours'}
        </button>
        <p className="muted small" role="status">
          {added ?? ''}
        </p>
      </div>
    </form>
  )
}

function CalendarCard({ calendar }: { calendar: WorkingCalendar }) {
  const id = useId()
  const update = useUpdateCalendar(calendar.id)
  const [draft, setDraft] = useState(() => toDraft(calendar))
  const [synced, setSynced] = useState(calendar)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)

  const pending = changes(draft, synced)
  const dirty = Object.keys(pending).length > 0

  // The server copy changed (a save or a refetch): show it, unless this card has unsaved edits.
  if (!sameCalendar(calendar, synced)) {
    setSynced(calendar)
    if (!dirty) setDraft(toDraft(calendar))
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    setFormError(null)
    setSaved(false)
    const problems = check(draft)
    setErrors(problems)
    if (Object.keys(problems).length > 0) return

    update.mutate(pending, {
      onSuccess: (result) => {
        setSynced(result)
        setDraft(toDraft(result))
        setSaved(true)
      },
      onError: (failure) => {
        const problem = serverErrors(failure)
        setErrors(problem.fields)
        setFormError(problem.form)
      },
    })
  }

  const teams =
    calendar.teamCount === 0
      ? 'Not used by any team yet'
      : `Used by ${calendar.teamCount} ${calendar.teamCount === 1 ? 'team' : 'teams'}`

  return (
    <section className="calendar-card" aria-labelledby={`${id}-title`}>
      <header className="calendar-card__header">
        <h2 id={`${id}-title`} className="calendar-card__name">
          {calendar.name}
        </h2>
        <p className="muted small calendar-card__summary">{describeCalendar(calendar)}</p>
        <p className="small calendar-card__teams">{teams}</p>
      </header>

      <form className="calendar-card__form" onSubmit={submit} noValidate aria-label={`Edit ${calendar.name}`}>
        <CalendarFields
          idPrefix={id}
          draft={draft}
          errors={errors}
          onChange={(change) => {
            setDraft((current) => ({ ...current, ...change }))
            setSaved(false)
          }}
        />
        {formError && (
          <p className="error-banner" role="alert">
            {formError}
          </p>
        )}
        <div className="calendar-card__actions">
          <button type="submit" className="btn btn--primary" disabled={!dirty || update.isPending}>
            {update.isPending ? 'Saving…' : 'Save'}
          </button>
          <p className="muted small" role="status">
            {saved ? 'Saved.' : ''}
          </p>
        </div>
      </form>

      <UpcomingHolidays calendar={calendar} />
    </section>
  )
}

function CalendarFields({
  idPrefix,
  draft,
  errors,
  onChange,
}: {
  idPrefix: string
  draft: CalendarDraft
  errors: FieldErrors
  onChange: (change: Partial<CalendarDraft>) => void
}) {
  const field = (name: Field) => ({
    id: `${idPrefix}-${name}`,
    'aria-invalid': errors[name] ? true : undefined,
    'aria-describedby': errors[name] ? `${idPrefix}-${name}-error` : undefined,
  })
  const error = (name: Field) =>
    errors[name] ? (
      <p id={`${idPrefix}-${name}-error`} className="field__error">
        {errors[name]}
      </p>
    ) : null

  // A calendar saved with a zone that isn't offered keeps it as an option.
  const zones = TIME_ZONES.some((zone) => zone.id === draft.timeZoneId)
    ? TIME_ZONES
    : [...TIME_ZONES, { id: draft.timeZoneId, label: draft.timeZoneId }]

  function toggle(day: Day, on: boolean) {
    const days = new Set(draft.days)
    if (on) days.add(day)
    else days.delete(day)
    onChange({ days: DAYS.filter((candidate) => days.has(candidate)) })
  }

  return (
    <div className="calendar-fields">
      <div className="field calendar-fields__name">
        <label className="field__label" htmlFor={`${idPrefix}-name`}>
          Name
        </label>
        <input
          {...field('name')}
          className="input"
          value={draft.name}
          maxLength={NAME_MAX}
          autoComplete="off"
          onChange={(event) => onChange({ name: event.target.value })}
        />
        {error('name')}
      </div>

      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-timeZoneId`}>
          Time zone
        </label>
        <select
          {...field('timeZoneId')}
          className="select"
          value={draft.timeZoneId}
          onChange={(event) => onChange({ timeZoneId: event.target.value })}
        >
          {zones.map((zone) => (
            <option key={zone.id} value={zone.id}>
              {zone.label}
            </option>
          ))}
        </select>
        {error('timeZoneId')}
      </div>

      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-holidayDivision`}>
          Bank holidays
        </label>
        <select
          {...field('holidayDivision')}
          className="select"
          value={draft.holidayDivision}
          onChange={(event) => onChange({ holidayDivision: event.target.value as HolidayDivision })}
        >
          {DIVISIONS.map((division) => (
            <option key={division} value={division}>
              {DIVISION_LABELS[division]}
            </option>
          ))}
        </select>
        {error('holidayDivision')}
      </div>

      <fieldset
        className="calendar-fields__days"
        aria-invalid={errors.workDays ? true : undefined}
        aria-describedby={errors.workDays ? `${idPrefix}-workDays-error` : undefined}
      >
        <legend className="field__label">Working days</legend>
        <div className="day-toggles">
          {DAYS.map((day) => (
            <label key={day} className="day-toggle">
              <input
                type="checkbox"
                checked={draft.days.includes(day)}
                aria-label={day}
                onChange={(event) => toggle(day, event.target.checked)}
              />
              <span aria-hidden="true">{shortDay(day)}</span>
            </label>
          ))}
        </div>
        {error('workDays')}
      </fieldset>

      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-opensAt`}>
          Opens
        </label>
        <input
          {...field('opensAt')}
          className="input"
          type="time"
          value={draft.opensAt}
          onChange={(event) => onChange({ opensAt: event.target.value })}
        />
        {error('opensAt')}
      </div>

      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-closesAt`}>
          Closes
        </label>
        <input
          {...field('closesAt')}
          className="input"
          type="time"
          value={draft.closesAt}
          onChange={(event) => onChange({ closesAt: event.target.value })}
        />
        {error('closesAt')}
      </div>
    </div>
  )
}

/** The next 12 months of bank holidays for this calendar, loaded the first time the list is opened. */
function UpcomingHolidays({ calendar }: { calendar: WorkingCalendar }) {
  const [opened, setOpened] = useState(false)
  const holidays = useCalendarHolidays(calendar.id, opened)

  return (
    <details className="calendar-card__holidays" onToggle={(event) => event.currentTarget.open && setOpened(true)}>
      <summary>Upcoming bank holidays</summary>
      {!opened ? null : holidays.isPending ? (
        <p className="muted small" role="status">
          Loading bank holidays…
        </p>
      ) : holidays.isError ? (
        <p className="error-banner" role="alert">
          Couldn't load bank holidays.{' '}
          <button type="button" className="btn btn--ghost btn--small" onClick={() => void holidays.refetch()}>
            Try again
          </button>
        </p>
      ) : holidays.data.length === 0 ? (
        <p className="muted small">No bank holidays in the next 12 months.</p>
      ) : (
        <ul className="holiday-list" aria-label={`Bank holidays for ${calendar.name}`}>
          {holidays.data.map((holiday) => (
            <li key={holiday.date}>
              <time dateTime={holiday.date}>{holidayDate(holiday.date)}</time>
              <span>{holiday.title}</span>
            </li>
          ))}
        </ul>
      )}
    </details>
  )
}
