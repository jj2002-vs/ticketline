import { useMutation } from '@tanstack/react-query'
import { useId, useState, type FormEvent, type ReactNode } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { ApiError } from '../../../api/client'
import { api } from '../../../api/endpoints'
import type { CreateTicketInput, Impact, Urgency } from '../../../api/types'
import { useAuth } from '../../../auth/useAuth'
import { PriorityBadge } from '../../../components/Badges'
import { useCategories, useRefreshTickets } from '../queries'
import { previewPriority } from './priority'
import './new-ticket.css'

const URGENCY_OPTIONS: { value: Urgency; label: string; hint: string }[] = [
  { value: 'High', label: 'High', hint: "I can't work at all" },
  { value: 'Medium', label: 'Medium', hint: 'I can work, but slowly or with a workaround' },
  { value: 'Low', label: 'Low', hint: "It's an annoyance or can wait" },
]

const IMPACT_OPTIONS: { value: Impact; label: string }[] = [
  { value: 'High', label: 'High: many people or a whole service' },
  { value: 'Medium', label: 'Medium: a team or department' },
  { value: 'Low', label: 'Low: one person' },
]

type Field = 'title' | 'description' | 'categoryId' | 'urgency' | 'affectedDevice' | 'location' | 'impact'
/** In the order they appear on the form, so "the first problem" means the first one on screen. */
const FIELDS: Field[] = ['title', 'description', 'categoryId', 'urgency', 'impact', 'affectedDevice', 'location']

const FIELD_NAMES: Record<Field, string> = {
  title: 'Title',
  description: "What's happening",
  categoryId: 'Category',
  urgency: 'Urgency',
  impact: 'Impact',
  affectedDevice: 'Affected device',
  location: 'Location',
}

interface FormValues {
  title: string
  description: string
  categoryId: string
  urgency: Urgency | ''
  affectedDevice: string
  location: string
  impact: Impact
}

const EMPTY: FormValues = {
  title: '',
  description: '',
  categoryId: '',
  urgency: '',
  affectedDevice: '',
  location: '',
  impact: 'Low',
}

function validate(values: FormValues): Partial<Record<Field, string>> {
  const errors: Partial<Record<Field, string>> = {}
  if (!values.title.trim()) errors.title = 'Give the ticket a short title.'
  if (!values.description.trim()) errors.description = "Describe what's happening."
  if (!values.categoryId) errors.categoryId = 'Choose a category.'
  if (!values.urgency) errors.urgency = 'Choose how urgent this is.'
  return errors
}

/** "Raise a ticket", shown in the right pane of the split view. */
export function NewTicketPane() {
  const { isAgent } = useAuth()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const viewId = params.get('view')
  const backTo = { pathname: '/tickets', search: viewId ? `?view=${viewId}` : '' }

  const categories = useCategories()
  const refreshTickets = useRefreshTickets()
  const create = useMutation({ mutationFn: (input: CreateTicketInput) => api.createTicket(input) })

  const [values, setValues] = useState<FormValues>(EMPTY)
  const [errors, setErrors] = useState<Partial<Record<Field, string>>>({})
  const [banner, setBanner] = useState<string | null>(null)

  const id = useId()
  const fieldId = (field: Field) => `${id}-${field}`
  const errorId = (field: Field) => `${id}-${field}-error`

  function set<K extends keyof FormValues>(key: K, value: FormValues[K]) {
    setValues((current) => ({ ...current, [key]: value }))
  }

  /** Shows the problems and takes keyboard and screen-reader users straight to the first one. */
  function showErrors(found: Partial<Record<Field, string>>) {
    setErrors(found)
    const first = FIELDS.find((field) => found[field])
    if (first) document.getElementById(fieldId(first))?.focus()
  }

  const problems = FIELDS.filter((field) => errors[field])

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBanner(null)

    const found = validate(values)
    if (Object.keys(found).length > 0) {
      showErrors(found)
      return
    }
    setErrors({})

    const input: CreateTicketInput = {
      title: values.title.trim(),
      description: values.description.trim(),
      categoryId: Number(values.categoryId),
      urgency: values.urgency as Urgency,
      affectedDevice: values.affectedDevice.trim() || undefined,
      location: values.location.trim() || undefined,
    }
    if (isAgent) input.impact = values.impact

    try {
      const ticket = await create.mutateAsync(input)
      void refreshTickets()
      navigate({ pathname: `/tickets/${ticket.id}`, search: viewId ? `?view=${viewId}` : '' })
    } catch (caught) {
      if (caught instanceof ApiError) {
        const fieldErrors: Partial<Record<Field, string>> = {}
        for (const [key, messages] of Object.entries(caught.fieldErrors)) {
          if ((FIELDS as string[]).includes(key) && messages[0]) fieldErrors[key as Field] = messages[0]
        }
        showErrors(fieldErrors)
        const unplaced = Object.keys(caught.fieldErrors).some((key) => !(FIELDS as string[]).includes(key))
        if (Object.keys(fieldErrors).length === 0 || unplaced) setBanner(caught.summary)
      } else {
        setBanner("The ticket couldn't be sent. Check your connection and try again.")
      }
    }
  }

  const preview = values.urgency ? previewPriority(values.impact, values.urgency) : null

  return (
    <div className="detail">
      <form className="new-ticket" onSubmit={submit} noValidate aria-labelledby={`${id}-heading`}>
        <div>
          <h1 id={`${id}-heading`} className="new-ticket__heading">
            Raise a ticket
          </h1>
          <p className="muted">Tell IT what's wrong. You'll be able to follow progress and reply here.</p>
        </div>

        {banner && (
          <p className="error-banner" role="alert">
            {banner}
          </p>
        )}

        {problems.length > 0 && (
          <div className="error-summary" role="alert" aria-labelledby={`${id}-summary`}>
            <h2 id={`${id}-summary`}>
              {problems.length === 1 ? 'There’s a problem' : `There are ${problems.length} problems`}
            </h2>
            <ul>
              {problems.map((field) => (
                <li key={field}>
                  <a
                    href={`#${fieldId(field)}`}
                    onClick={(event) => {
                      event.preventDefault()
                      document.getElementById(fieldId(field))?.focus()
                    }}
                  >
                    {FIELD_NAMES[field]}: {errors[field]}
                  </a>
                </li>
              ))}
            </ul>
          </div>
        )}

        <FormField label="Title" id={fieldId('title')} errorId={errorId('title')} error={errors.title}>
          <input
            id={fieldId('title')}
            className="input"
            value={values.title}
            maxLength={200}
            onChange={(event) => set('title', event.target.value)}
            aria-invalid={errors.title ? true : undefined}
            aria-describedby={errors.title ? errorId('title') : undefined}
          />
        </FormField>

        <FormField
          label="What's happening?"
          id={fieldId('description')}
          errorId={errorId('description')}
          error={errors.description}
          hint="What happened, what you've tried, and how it affects your work."
          hintId={`${id}-description-hint`}
        >
          <textarea
            id={fieldId('description')}
            className="textarea"
            rows={5}
            value={values.description}
            maxLength={5000}
            onChange={(event) => set('description', event.target.value)}
            aria-invalid={errors.description ? true : undefined}
            aria-describedby={[`${id}-description-hint`, errors.description ? errorId('description') : '']
              .filter(Boolean)
              .join(' ')}
          />
        </FormField>

        <FormField label="Category" id={fieldId('categoryId')} errorId={errorId('categoryId')} error={errors.categoryId}>
          <select
            id={fieldId('categoryId')}
            className="select"
            value={values.categoryId}
            disabled={categories.isError}
            onChange={(event) => set('categoryId', event.target.value)}
            aria-invalid={errors.categoryId ? true : undefined}
            aria-describedby={
              [errors.categoryId ? errorId('categoryId') : '', categories.isError ? `${id}-categories-error` : '']
                .filter(Boolean)
                .join(' ') || undefined
            }
          >
            <option value="">
              {categories.isPending ? 'Loading…' : categories.isError ? 'Categories unavailable' : 'Choose a category'}
            </option>
            {categories.data?.map((category) => (
              <option key={category.id} value={category.id}>
                {category.name}
              </option>
            ))}
          </select>
          {categories.isError && (
            <p id={`${id}-categories-error`} className="new-ticket__load-error" role="alert">
              Couldn't load the categories.{' '}
              <button type="button" className="btn btn--ghost btn--small" onClick={() => void categories.refetch()}>
                Retry
              </button>
            </p>
          )}
        </FormField>

        <fieldset className="field new-ticket__urgency" aria-describedby={errors.urgency ? errorId('urgency') : undefined}>
          <legend className="field__label">How urgent is it for you?</legend>
          <div className="urgency-options">
            {URGENCY_OPTIONS.map((option) => (
              <label
                key={option.value}
                className={values.urgency === option.value ? 'urgency-option urgency-option--checked' : 'urgency-option'}
              >
                <input
                  type="radio"
                  // The first option carries the field's id, so "go to the problem" lands on the group.
                  id={option.value === URGENCY_OPTIONS[0]!.value ? fieldId('urgency') : undefined}
                  name={`${id}-urgency`}
                  value={option.value}
                  checked={values.urgency === option.value}
                  onChange={() => set('urgency', option.value)}
                  aria-invalid={errors.urgency ? true : undefined}
                />
                <span>
                  <span className="urgency-option__label">{option.label}</span>
                  <span className="urgency-option__hint">{option.hint}</span>
                </span>
              </label>
            ))}
          </div>
          {errors.urgency && (
            <p id={errorId('urgency')} className="field__error">
              {errors.urgency}
            </p>
          )}
        </fieldset>

        {isAgent && (
          <div className="new-ticket__impact">
            <FormField
              label="Impact"
              id={fieldId('impact')}
              errorId={errorId('impact')}
              error={errors.impact}
              hint="How many people are affected."
              hintId={`${id}-impact-hint`}
            >
              <select
                id={fieldId('impact')}
                className="select"
                value={values.impact}
                onChange={(event) => set('impact', event.target.value as Impact)}
                aria-invalid={errors.impact ? true : undefined}
                aria-describedby={[`${id}-impact-hint`, errors.impact ? errorId('impact') : '']
                  .filter(Boolean)
                  .join(' ')}
              >
                {IMPACT_OPTIONS.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            </FormField>
            <p className="new-ticket__preview" aria-live="polite">
              {preview ? (
                <>
                  Priority will be <PriorityBadge priority={preview} full />
                </>
              ) : (
                <span className="muted">Choose an urgency to see the priority.</span>
              )}
            </p>
          </div>
        )}

        <div className="new-ticket__row">
          <FormField
            label="Affected device (optional)"
            id={fieldId('affectedDevice')}
            errorId={errorId('affectedDevice')}
            error={errors.affectedDevice}
            hint="e.g. LAPTOP-0142"
            hintId={`${id}-device-hint`}
          >
            <input
              id={fieldId('affectedDevice')}
              className="input"
              value={values.affectedDevice}
              maxLength={100}
              onChange={(event) => set('affectedDevice', event.target.value)}
              aria-invalid={errors.affectedDevice ? true : undefined}
              aria-describedby={[`${id}-device-hint`, errors.affectedDevice ? errorId('affectedDevice') : '']
                .filter(Boolean)
                .join(' ')}
            />
          </FormField>
          <FormField
            label="Location (optional)"
            id={fieldId('location')}
            errorId={errorId('location')}
            error={errors.location}
            hint="e.g. Floor 3, east wing"
            hintId={`${id}-location-hint`}
          >
            <input
              id={fieldId('location')}
              className="input"
              value={values.location}
              maxLength={100}
              onChange={(event) => set('location', event.target.value)}
              aria-invalid={errors.location ? true : undefined}
              aria-describedby={[`${id}-location-hint`, errors.location ? errorId('location') : '']
                .filter(Boolean)
                .join(' ')}
            />
          </FormField>
        </div>

        <div className="new-ticket__actions">
          <Link className="btn btn--ghost" to={backTo}>
            Cancel
          </Link>
          <button type="submit" className="btn btn--primary" disabled={create.isPending}>
            {create.isPending ? 'Raising ticket…' : 'Raise ticket'}
          </button>
        </div>
      </form>
    </div>
  )
}

function FormField({
  label,
  id,
  errorId,
  error,
  hint,
  hintId,
  children,
}: {
  label: string
  id: string
  errorId: string
  error?: string
  hint?: string
  hintId?: string
  children: ReactNode
}) {
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      {hint && (
        <p id={hintId} className="field__hint">
          {hint}
        </p>
      )}
      {children}
      {error && (
        <p id={errorId} className="field__error">
          {error}
        </p>
      )}
    </div>
  )
}
