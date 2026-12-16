import type { FormEvent } from 'react'
import { EDIT_LIMITS, type EditDetailsState, type EditField } from './useEditDetails'

function describedBy(state: EditDetailsState, field: EditField) {
  return state.errors[field] ? `${state.formId}-${field}-error` : undefined
}

function FieldError({ state, field }: { state: EditDetailsState; field: EditField }) {
  const message = state.errors[field]
  return message ? (
    <span id={`${state.formId}-${field}-error`} className="field__error">
      {message}
    </span>
  ) : null
}

/** The title, edited in place of the heading. */
export function EditTitleField({ state }: { state: EditDetailsState }) {
  const id = `${state.formId}-title`
  return (
    <div className="field edit-field edit-field--title">
      <label className="field__label" htmlFor={id}>
        Title
      </label>
      <input
        id={id}
        ref={state.titleInputRef}
        form={state.formId}
        className="input edit-field__title"
        value={state.values.title}
        maxLength={EDIT_LIMITS.title}
        aria-invalid={state.errors.title ? true : undefined}
        aria-describedby={describedBy(state, 'title')}
        onChange={(event) => state.set('title', event.target.value)}
        onKeyDown={state.onKeyDown}
      />
      <FieldError state={state} field="title" />
    </div>
  )
}

/** The description, edited in place. */
export function EditDescriptionField({ state }: { state: EditDetailsState }) {
  const id = `${state.formId}-description`
  return (
    <div className="field edit-field">
      <label className="field__label" htmlFor={id}>
        Description
      </label>
      <textarea
        id={id}
        form={state.formId}
        className="textarea"
        rows={5}
        value={state.values.description}
        maxLength={EDIT_LIMITS.description}
        aria-invalid={state.errors.description ? true : undefined}
        aria-describedby={describedBy(state, 'description')}
        onChange={(event) => state.set('description', event.target.value)}
        onKeyDown={state.onKeyDown}
      />
      <FieldError state={state} field="description" />
    </div>
  )
}

/** Location or affected device, edited in its place in the facts grid. Empty clears it. */
export function EditFact({ state, field, label }: { state: EditDetailsState; field: 'location' | 'affectedDevice'; label: string }) {
  const id = `${state.formId}-${field}`
  return (
    <div>
      <dt>
        <label htmlFor={id}>{label}</label>
      </dt>
      <dd>
        <input
          id={id}
          form={state.formId}
          className="input input--inline"
          value={state.values[field]}
          maxLength={EDIT_LIMITS[field]}
          placeholder={field === 'affectedDevice' ? 'e.g. LAPTOP-0142' : 'e.g. Floor 3, east wing'}
          aria-invalid={state.errors[field] ? true : undefined}
          aria-describedby={describedBy(state, field)}
          onChange={(event) => state.set(field, event.target.value)}
          onKeyDown={state.onKeyDown}
        />
        <FieldError state={state} field={field} />
      </dd>
    </div>
  )
}

/** The <form> the edit fields belong to, with Save and Cancel. */
export function EditDetailsBar({
  state,
  formError,
  onSubmit,
  onCancel,
}: {
  state: EditDetailsState
  formError: string | null
  onSubmit: (event: FormEvent) => void
  onCancel: () => void
}) {
  return (
    <form id={state.formId} className="edit-bar" onSubmit={onSubmit} noValidate aria-label="Edit ticket details">
      {formError && (
        <p className="error-banner edit-bar__error" role="alert">
          {formError}
        </p>
      )}
      <p className="muted small edit-bar__hint">Leave device or location empty to clear it. Escape cancels.</p>
      <div className="edit-bar__buttons">
        <button type="button" className="btn btn--ghost" onClick={onCancel} disabled={state.saving}>
          Cancel
        </button>
        <button type="submit" className="btn btn--primary" disabled={state.saving}>
          {state.saving ? 'Saving…' : 'Save changes'}
        </button>
      </div>
    </form>
  )
}
