import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent, type RefObject } from 'react'
import { ApiError } from '../../../api/client'
import { api } from '../../../api/endpoints'
import type { TicketDetail, UpdateTicketInput } from '../../../api/types'
import type { TicketChange } from './useTicketChange'

export type EditField = 'title' | 'description' | 'affectedDevice' | 'location'

export type EditValues = Record<EditField, string>

/** Limits match the API (TicketEndpoints): title 200, description 5000, device and location 100. */
export const EDIT_LIMITS: Record<EditField, number> = {
  title: 200,
  description: 5000,
  affectedDevice: 100,
  location: 100,
}

/** Screen order, so focus goes to the first problem a person would see. */
const FIELD_ORDER: EditField[] = ['title', 'description', 'location', 'affectedDevice']

/** What the inline fields need while editing. */
export interface EditDetailsState {
  /** The fields sit in different parts of the page, so they join one <form> through its id. */
  formId: string
  values: EditValues
  errors: Partial<Record<EditField, string>>
  saving: boolean
  set: (field: EditField, value: string) => void
  /** Escape cancels from any field. */
  onKeyDown: (event: KeyboardEvent<HTMLElement>) => void
  titleInputRef: RefObject<HTMLInputElement | null>
}

function valuesOf(ticket: TicketDetail): EditValues {
  return {
    title: ticket.title,
    description: ticket.description,
    affectedDevice: ticket.affectedDevice ?? '',
    location: ticket.location ?? '',
  }
}

function validate(values: EditValues): Partial<Record<EditField, string>> {
  const errors: Partial<Record<EditField, string>> = {}
  if (!values.title) errors.title = 'Give the ticket a title.'
  if (!values.description) errors.description = 'Describe the problem.'
  for (const field of FIELD_ORDER) {
    if (!errors[field] && values[field].length > EDIT_LIMITS[field]) {
      errors[field] = `Keep this to ${EDIT_LIMITS[field]} characters or fewer.`
    }
  }
  return errors
}

/**
 * Agents' "Edit details": title, description, affected device and location, edited in place.
 * Only the fields that changed since editing began are sent, with the version editing began from, so a
 * change someone else saved meanwhile (which the live stream shows straight away) is a 409, never silently
 * overwritten. A 409 keeps what was typed, so it can be saved again on top of the latest version.
 */
export function useEditDetails(
  ticket: TicketDetail | undefined,
  canEdit: boolean,
  change: TicketChange,
  headingRef: RefObject<HTMLHeadingElement | null>,
) {
  const formId = useId()
  const [open, setOpen] = useState(false)
  const [values, setValues] = useState<EditValues>({ title: '', description: '', affectedDevice: '', location: '' })
  const [errors, setErrors] = useState<Partial<Record<EditField, string>>>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const titleInputRef = useRef<HTMLInputElement | null>(null)
  const editButtonRef = useRef<HTMLButtonElement | null>(null)
  const pendingFocus = useRef<'title-input' | 'edit-button' | null>(null)
  // What editing started from. Cleared by a 409, so the next save compares with the latest version.
  const base = useRef<{ version: number; values: EditValues } | null>(null)

  // A ticket that gets closed (or a role that can't edit) ends editing without any effect juggling.
  const editing = open && canEdit

  useEffect(() => {
    if (pendingFocus.current === 'title-input' && editing) {
      titleInputRef.current?.focus()
    } else if (pendingFocus.current === 'edit-button' && !editing) {
      ;(editButtonRef.current ?? headingRef.current)?.focus()
    }
    pendingFocus.current = null
  }, [editing, headingRef])

  function start() {
    if (!ticket) return
    base.current = { version: ticket.version, values: valuesOf(ticket) }
    setValues(valuesOf(ticket))
    setErrors({})
    setFormError(null)
    pendingFocus.current = 'title-input'
    setOpen(true)
  }

  function finish() {
    setErrors({})
    setFormError(null)
    pendingFocus.current = 'edit-button'
    setOpen(false)
  }

  function focusField(field: EditField) {
    document.getElementById(`${formId}-${field}`)?.focus()
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!ticket || saving) return

    const trimmed: EditValues = {
      title: values.title.trim(),
      description: values.description.trim(),
      affectedDevice: values.affectedDevice.trim(),
      location: values.location.trim(),
    }
    const problems = validate(trimmed)
    const firstProblem = FIELD_ORDER.find((field) => problems[field])
    if (firstProblem) {
      setErrors(problems)
      setFormError(null)
      focusField(firstProblem)
      return
    }

    const from = base.current ?? { version: ticket.version, values: valuesOf(ticket) }
    const current = from.values
    const input: UpdateTicketInput = { version: from.version }
    if (trimmed.title !== current.title) input.title = trimmed.title
    if (trimmed.description !== current.description) input.description = trimmed.description
    // An empty string tells the API to clear the field.
    if (trimmed.affectedDevice !== current.affectedDevice) input.affectedDevice = trimmed.affectedDevice
    if (trimmed.location !== current.location) input.location = trimmed.location

    if (Object.keys(input).length === 1) {
      finish() // nothing changed, so nothing to send
      return
    }

    setSaving(true)
    setErrors({})
    setFormError(null)
    const failure: { error?: ApiError } = {}
    const result = await change.run(
      () =>
        api.updateTicket(ticket.id, input).catch((error: unknown) => {
          if (error instanceof ApiError) failure.error = error
          throw error
        }),
      { showErrorsHere: true },
    )
    setSaving(false)

    if (result.ok) {
      finish()
      return
    }
    // A 409 shows the pane's conflict notice and reloads the ticket; keep the typed values so they can be re-applied.
    if (result.conflict) {
      base.current = null
      return
    }

    const fieldErrors: Partial<Record<EditField, string>> = {}
    for (const field of FIELD_ORDER) {
      const message = failure.error?.fieldErrors[field]?.[0]
      if (message) fieldErrors[field] = message
    }
    const firstFieldError = FIELD_ORDER.find((field) => fieldErrors[field])
    if (firstFieldError) {
      setErrors(fieldErrors)
      focusField(firstFieldError)
    } else {
      setFormError(result.message)
    }
  }

  const state: EditDetailsState | null = editing
    ? {
        formId,
        values,
        errors,
        saving,
        set: (field, value) => {
          setValues((all) => ({ ...all, [field]: value }))
          setErrors((all) => (all[field] ? { ...all, [field]: undefined } : all))
        },
        onKeyDown: (event) => {
          if (event.key === 'Escape' && !saving) {
            event.preventDefault()
            finish()
          }
        },
        titleInputRef,
      }
    : null

  return { editing, state, start, cancel: finish, submit, formError, saving, editButtonRef }
}
