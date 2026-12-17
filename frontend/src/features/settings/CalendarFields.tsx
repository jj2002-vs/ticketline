import type { HolidayDivision } from '../../api/types'
import { NAME_MAX, type CalendarDraft, type Field, type FieldErrors } from './calendarDraft'
import { DAYS, DIVISIONS, DIVISION_LABELS, TIME_ZONES, shortDay, type Day } from './format'

/** The fields shared by the add and edit forms: name, time zone, bank holidays, days and hours. */
export function CalendarFields({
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
