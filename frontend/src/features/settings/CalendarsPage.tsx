import { useId, useState, type FormEvent } from 'react'
import type { WorkingCalendar } from '../../api/types'
import { LoadError } from '../../components/LoadError'
import { useServerDraft } from '../../components/useServerDraft'
import { AdminPage } from './AdminPage'
import { CalendarFields } from './CalendarFields'
import { UpcomingHolidays } from './UpcomingHolidays'
import {
  NEW_CALENDAR,
  changes,
  check,
  sameCalendar,
  serverErrors,
  toDraft,
  toInput,
  type FieldErrors,
} from './calendarDraft'
import { describeCalendar } from './format'
import { useCalendars, useCreateCalendar, useUpdateCalendar } from './queries'
import './settings.css'

/** Admin screen: the working hours SLA clocks count against, and the bank holidays each set skips. */
export function CalendarsPage() {
  const calendars = useCalendars()

  return (
    <AdminPage
      id="calendars"
      title="Working hours"
      intro="SLA targets set to business hours only count the time a team is working. Each team uses one set of working hours, which skips the bank holidays GOV.UK publishes for its part of the UK."
    >
      <p className="settings-note">
        Changes apply to due times worked out from now on. Tickets already being timed keep the due times they have.
      </p>

      <AddCalendarForm />

      {calendars.isPending ? (
        <p className="muted" role="status">
          Loading working hours…
        </p>
      ) : calendars.isError ? (
        <LoadError what="working hours" onRetry={() => void calendars.refetch()} />
      ) : (
        <ul className="calendar-cards" aria-label="Working hours">
          {calendars.data.map((calendar) => (
            <li key={calendar.id}>
              <CalendarCard calendar={calendar} />
            </li>
          ))}
        </ul>
      )}
    </AdminPage>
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
  // Follows the server copy (a save or a refetch) unless this card has unsaved edits.
  const { draft, synced, dirty, edit, accept } = useServerDraft(calendar, {
    toDraft,
    isDirty: (current, saved) => Object.keys(changes(current, saved)).length > 0,
    same: sameCalendar,
  })
  const [errors, setErrors] = useState<FieldErrors>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)

  const pending = changes(draft, synced)

  function submit(event: FormEvent) {
    event.preventDefault()
    setFormError(null)
    setSaved(false)
    const problems = check(draft)
    setErrors(problems)
    if (Object.keys(problems).length > 0) return

    update.mutate(pending, {
      onSuccess: (result) => {
        accept(result)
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
            edit(change)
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
