import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client'
import { PriorityBadge } from '../../components/Badges'
import type { SlaPolicy } from './api'
import { describeTarget, workingDayMinutes } from './format'
import { useCalendars, useSlaPolicies, useUpdateSlaPolicy } from './queries'
import {
  checkDraft,
  sameDraft,
  samePolicy,
  toDraft,
  totalMinutes,
  type Counts,
  type Draft,
  type FieldErrors,
} from './policyDraft'
import { DEFAULT_CALENDAR_ID, OFFLINE } from './shared'

/** Admin screen: the first-response and resolution targets for each priority. */
export function SlaTargetsPage() {
  const policies = useSlaPolicies()
  const calendars = useCalendars()
  const defaultCalendar = calendars.data?.find((calendar) => calendar.id === DEFAULT_CALENDAR_ID) ?? calendars.data?.[0]
  const dayMinutes = workingDayMinutes(defaultCalendar)
  const heading = useRef<HTMLHeadingElement>(null)

  // Arriving from the sub-nav, screen readers start at the page's heading.
  useEffect(() => {
    heading.current?.focus()
  }, [])

  return (
    <main className="admin" aria-labelledby="admin-sla-heading">
      <title>SLA targets · Ticketline</title>
      <div className="admin__inner">
        <header className="admin__header">
          <h1 id="admin-sla-heading" className="admin__heading" tabIndex={-1} ref={heading}>
            SLA targets
          </h1>
          <p className="muted">
            How soon support should first reply to a ticket, and fix it, at each priority. A ticket is flagged as at risk
            once the chosen share of its target has gone.
          </p>
        </header>

        <p className="settings-note">
          Changes apply to tickets created after you save. Existing tickets keep their targets.
        </p>

        {policies.isPending ? (
          <p className="muted" role="status">
            Loading SLA targets…
          </p>
        ) : policies.isError ? (
          <p className="error-banner" role="alert">
            Couldn't load SLA targets.{' '}
            <button type="button" className="btn btn--ghost btn--small" onClick={() => void policies.refetch()}>
              Try again
            </button>
          </p>
        ) : (
          <ul className="sla-rows" aria-label="SLA targets by priority">
            {policies.data.map((policy) => (
              <li key={policy.priority}>
                <PolicyRow policy={policy} dayMinutes={dayMinutes} />
              </li>
            ))}
          </ul>
        )}
      </div>
    </main>
  )
}

function PolicyRow({ policy, dayMinutes }: { policy: SlaPolicy; dayMinutes: number }) {
  const id = useId()
  const save = useUpdateSlaPolicy(policy.priority)
  const [draft, setDraft] = useState(() => toDraft(policy))
  const [synced, setSynced] = useState(policy)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)

  const dirty = !sameDraft(draft, toDraft(synced))

  // The server copy changed (a save elsewhere or a refetch): show it, unless this row has unsaved edits.
  if (!samePolicy(policy, synced)) {
    setSynced(policy)
    if (!dirty) setDraft(toDraft(policy))
  }

  function edit(change: Partial<Draft>) {
    setDraft((current) => ({ ...current, ...change }))
    setSaved(false)
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    const checked = checkDraft(draft)
    setFormError(null)
    setSaved(false)
    if ('errors' in checked) {
      setErrors(checked.errors)
      return
    }
    setErrors({})
    save.mutate(checked.input, {
      onSuccess: (result) => {
        setSynced(result)
        setDraft(toDraft(result))
        setSaved(true)
      },
      onError: (failure) => {
        if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
          setErrors(
            Object.fromEntries(Object.entries(failure.fieldErrors).map(([field, messages]) => [field, messages[0]])),
          )
        } else {
          setFormError(failure instanceof ApiError ? failure.summary : OFFLINE)
        }
      },
    })
  }

  const business = draft.counts === 'business'
  const firstResponse = totalMinutes(draft.firstResponseHours, draft.firstResponseMinutes)
  const resolution = totalMinutes(draft.resolutionHours, draft.resolutionMinutes)
  const hint = (total: number | null | 'missing') =>
    typeof total === 'number' && total > 0 ? describeTarget(total, business, dayMinutes) : 'Hours and minutes.'

  return (
    <form className="sla-row" onSubmit={submit} noValidate aria-labelledby={`${id}-title`}>
      <h2 id={`${id}-title`} className="sla-row__title">
        <PriorityBadge priority={policy.priority} /> {policy.priority}
      </h2>

      <div className="sla-row__fields">
        <DurationField
          id={`${id}-first`}
          legend="First response"
          hours={draft.firstResponseHours}
          minutes={draft.firstResponseMinutes}
          onHours={(value) => edit({ firstResponseHours: value })}
          onMinutes={(value) => edit({ firstResponseMinutes: value })}
          hint={hint(firstResponse)}
          error={errors.firstResponseMinutes}
        />
        <DurationField
          id={`${id}-resolution`}
          legend="Resolution"
          hours={draft.resolutionHours}
          minutes={draft.resolutionMinutes}
          onHours={(value) => edit({ resolutionHours: value })}
          onMinutes={(value) => edit({ resolutionMinutes: value })}
          hint={hint(resolution)}
          error={errors.resolutionMinutes}
        />

        <div className="field sla-row__counts">
          <label className="field__label" htmlFor={`${id}-counts`}>
            Counts
          </label>
          <select
            id={`${id}-counts`}
            className="select"
            value={draft.counts}
            aria-invalid={errors.usesBusinessHours ? true : undefined}
            aria-describedby={errors.usesBusinessHours ? `${id}-counts-error` : undefined}
            onChange={(event) => edit({ counts: event.target.value as Counts })}
          >
            <option value="business">Business hours</option>
            <option value="always">24/7</option>
          </select>
          {errors.usesBusinessHours && (
            <p id={`${id}-counts-error`} className="field__error">
              {errors.usesBusinessHours}
            </p>
          )}
        </div>

        <div className="field sla-row__risk">
          <label className="field__label" htmlFor={`${id}-risk`}>
            At risk at
          </label>
          <div className="input-suffix">
            <input
              id={`${id}-risk`}
              className="input"
              inputMode="numeric"
              autoComplete="off"
              value={draft.atRiskPercent}
              aria-invalid={errors.atRiskPercent ? true : undefined}
              aria-describedby={errors.atRiskPercent ? `${id}-risk-error` : `${id}-risk-hint`}
              onChange={(event) => edit({ atRiskPercent: event.target.value })}
            />
            <span aria-hidden="true">%</span>
          </div>
          {errors.atRiskPercent ? (
            <p id={`${id}-risk-error`} className="field__error">
              {errors.atRiskPercent}
            </p>
          ) : (
            <p id={`${id}-risk-hint`} className="field__hint">
              Percent of the target.
            </p>
          )}
        </div>

        <div className="sla-row__save">
          <button type="submit" className="btn btn--primary" disabled={!dirty || save.isPending}>
            {save.isPending ? 'Saving…' : 'Save'}
          </button>
        </div>
      </div>

      {formError && (
        <p className="error-banner" role="alert">
          {formError}
        </p>
      )}
      <p className="sla-row__status muted small" role="status">
        {saved ? `Saved. New ${policy.priorityLabel} tickets use these targets.` : ''}
      </p>
    </form>
  )
}

function DurationField(props: {
  id: string
  legend: string
  hours: string
  minutes: string
  onHours: (value: string) => void
  onMinutes: (value: string) => void
  hint: string
  error: string | undefined
}) {
  const { id, legend, hours, minutes, onHours, onMinutes, hint, error } = props
  const describedBy = error ? `${id}-error` : `${id}-hint`
  return (
    <fieldset className="duration" aria-describedby={describedBy}>
      <legend className="field__label">{legend}</legend>
      <div className="duration__inputs">
        <label className="duration__part">
          <input
            className="input"
            inputMode="numeric"
            autoComplete="off"
            value={hours}
            aria-invalid={error ? true : undefined}
            onChange={(event) => onHours(event.target.value)}
          />
          <span>Hours</span>
        </label>
        <label className="duration__part">
          <input
            className="input"
            inputMode="numeric"
            autoComplete="off"
            value={minutes}
            aria-invalid={error ? true : undefined}
            onChange={(event) => onMinutes(event.target.value)}
          />
          <span>Minutes</span>
        </label>
      </div>
      {error ? (
        <p id={`${id}-error`} className="field__error">
          {error}
        </p>
      ) : (
        <p id={`${id}-hint`} className="field__hint">
          {hint}
        </p>
      )}
    </fieldset>
  )
}
