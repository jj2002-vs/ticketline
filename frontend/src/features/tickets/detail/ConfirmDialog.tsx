import { useEffect, useId, useRef, useState, type FormEvent } from 'react'

const DEFAULT_NOTE_MAX = 2000

interface ConfirmDialogProps {
  /** While true the dialog is shown; set it false to close it (focus then returns to what opened it). */
  open: boolean
  title: string
  message?: string
  /** When set, asks for a required note under this label. */
  noteLabel?: string
  /** Longest note the API accepts. */
  noteMaxLength?: number
  confirmLabel: string
  danger?: boolean
  busy?: boolean
  /** Shown inside the dialog, e.g. when the change it confirms failed. A page banner behind a modal can't be seen. */
  error?: string | null
  onConfirm: (note: string | undefined) => void
  /** The dialog has finished closing (Cancel, Escape, or open set to false): unmount it now. */
  onClosed: () => void
  /** Focused if the element that opened the dialog has gone by the time it closes. */
  fallbackFocusId?: string
}

/**
 * A modal that confirms an action, optionally asking for a note. It uses the native <dialog>, opened with
 * showModal() and closed with close(), so the browser traps focus, Escape works, and focus returns to the
 * button that opened it.
 */
export function ConfirmDialog({
  open,
  title,
  message,
  noteLabel,
  noteMaxLength = DEFAULT_NOTE_MAX,
  confirmLabel,
  danger = false,
  busy = false,
  error = null,
  onConfirm,
  onClosed,
  fallbackFocusId = 'ticket-title',
}: ConfirmDialogProps) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  const noteId = useId()
  const [note, setNote] = useState('')
  const [noteError, setNoteError] = useState<string | null>(null)

  useEffect(() => {
    const dialog = ref.current
    if (!dialog) return
    if (open && !dialog.open) dialog.showModal()
    if (!open && dialog.open) dialog.close()
  }, [open])

  function submit(event: FormEvent) {
    event.preventDefault()
    if (noteLabel) {
      if (!note.trim()) {
        setNoteError('Add a note first.')
        return
      }
      onConfirm(note.trim())
    } else {
      onConfirm(undefined)
    }
  }

  function handleClosed() {
    onClosed()
    // The browser returns focus to the opener; if that button is gone (the ticket's status changed,
    // so its actions did too), put focus somewhere sensible instead of leaving it on <body>.
    setTimeout(() => {
      const active = document.activeElement
      if (!active || active === document.body) document.getElementById(fallbackFocusId)?.focus()
    }, 0)
  }

  const shownError = noteError ?? error
  const errorId = `${noteId}-error`
  const hintId = `${noteId}-hint`

  return (
    <dialog
      ref={ref}
      className="ticket-dialog"
      aria-labelledby={titleId}
      onCancel={(event) => {
        // Escape: let it close, unless the change is already on its way.
        if (busy) event.preventDefault()
      }}
      onClose={handleClosed}
    >
      <form onSubmit={submit} noValidate>
        <h2 id={titleId} className="ticket-dialog__title">
          {title}
        </h2>
        {message && <p className="muted">{message}</p>}
        {noteLabel && (
          <div className="field">
            <label className="field__label" htmlFor={noteId}>
              {noteLabel}
            </label>
            <textarea
              id={noteId}
              className="textarea"
              rows={4}
              maxLength={noteMaxLength}
              value={note}
              onChange={(event) => {
                setNote(event.target.value)
                setNoteError(null)
              }}
              aria-invalid={noteError ? true : undefined}
              aria-describedby={shownError ? `${hintId} ${errorId}` : hintId}
            />
            <p className="field__hint ticket-dialog__count" id={hintId}>
              {note.length} / {noteMaxLength} characters
            </p>
          </div>
        )}
        {shownError && (
          <p className="field__error" id={errorId} role="alert">
            {shownError}
          </p>
        )}
        <div className="ticket-dialog__actions">
          <button type="button" className="btn btn--ghost" onClick={() => ref.current?.close()} disabled={busy}>
            Cancel
          </button>
          <button type="submit" className={danger ? 'btn btn--danger' : 'btn btn--primary'} disabled={busy}>
            {busy ? 'Saving…' : confirmLabel}
          </button>
        </div>
      </form>
    </dialog>
  )
}
