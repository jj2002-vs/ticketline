import { useId, useState, type FormEvent } from 'react'
import { messageFor } from '../../api/client'
import { api } from '../../api/endpoints'
import type { CreateTeamInput } from '../../api/types'
import { describeCalendar } from '../settings/format'
import { useCalendars } from '../settings/queries'
import { DEFAULT_CALENDAR_ID } from '../settings/shared'
import { TEAM_NAME_MAX } from './limits'
import { useTeamMutation } from './queries'

/** Adds a team, with the working hours its SLA clocks count against. */
export function CreateTeamForm() {
  const id = useId()
  const [name, setName] = useState('')
  const [calendarId, setCalendarId] = useState(DEFAULT_CALENDAR_ID)
  const [error, setError] = useState<string | null>(null)
  const create = useTeamMutation((input: CreateTeamInput) => api.createTeam(input))
  const calendars = useCalendars().data
  const chosen = calendars?.find((calendar) => calendar.id === calendarId)

  function submit(event: FormEvent) {
    event.preventDefault()
    const trimmed = name.trim()
    if (!trimmed) {
      setError('Give the team a name.')
      return
    }
    setError(null)
    create.mutate(
      { name: trimmed, calendarId },
      {
        onSuccess: () => setName(''),
        onError: (failure) => setError(messageFor(failure)),
      },
    )
  }

  return (
    <form className="team-create" onSubmit={submit} noValidate aria-labelledby={`${id}-title`}>
      <h2 id={`${id}-title`} className="team-create__title">
        Add a team
      </h2>
      <div className="team-create__row">
        <div className="field">
          <label className="field__label" htmlFor={`${id}-name`}>
            Team name
          </label>
          <input
            id={`${id}-name`}
            className="input"
            value={name}
            maxLength={TEAM_NAME_MAX}
            autoComplete="off"
            aria-invalid={error ? true : undefined}
            aria-describedby={error ? `${id}-error` : `${id}-hint`}
            onChange={(event) => setName(event.target.value)}
          />
        </div>
        <div className="field team-create__calendar">
          <label className="field__label" htmlFor={`${id}-calendar`}>
            Working hours
          </label>
          {/* Until the list loads (or if it can't), the default working hours are the one choice. */}
          <select
            id={`${id}-calendar`}
            className="select"
            value={calendarId}
            aria-describedby={`${id}-hint`}
            onChange={(event) => setCalendarId(Number(event.target.value))}
          >
            {calendars && calendars.length > 0 ? (
              calendars.map((calendar) => (
                <option key={calendar.id} value={calendar.id}>
                  {calendar.name}
                </option>
              ))
            ) : (
              <option value={DEFAULT_CALENDAR_ID}>UK – England &amp; Wales</option>
            )}
          </select>
        </div>
        <button type="submit" className="btn btn--primary" disabled={create.isPending}>
          {create.isPending ? 'Adding…' : 'Add team'}
        </button>
      </div>
      {error && (
        <p id={`${id}-error`} className="field__error" role="alert">
          {error}
        </p>
      )}
      <p id={`${id}-hint`} className="field__hint">
        {chosen
          ? `Working hours: ${describeCalendar(chosen)}.`
          : 'New teams work UK office hours (England & Wales, Mon–Fri 09:00–17:00).'}
      </p>
    </form>
  )
}
