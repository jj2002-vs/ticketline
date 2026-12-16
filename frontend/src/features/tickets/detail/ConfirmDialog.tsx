import { useEffect, useId, useRef, useState, type FormEvent } from 'react'

interface ConfirmDialogProps {
  title: string
  message?: string
  /** When set, asks for a required note under this label. */
  noteLabel?: string
  confirmLabel: string
  danger?: boolean
  busy?: boolean
  onConfirm: (note: string | undefined) => void
  onCancel: () => void
}

/** A modal (native <dialog>) that confirms an action, optionally asking for a note. Render it only while open. */
export function ConfirmDialog({ title, message, noteLabel, confirmLabel, danger = false, busy = false, onConfirm, onCancel }: ConfirmDialogProps) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  const noteId = useId()
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const dialog = ref.current
    if (dialog && !dialog.open) dialog.showModal()
  }, [])

  function submit(event: FormEvent) {
    event.preventDefault()
    if (noteLabel) {
      if (!note.trim()) {
        setError('Add a note first.')
        return
      }
      onConfirm(note.trim())
    } else {
      onConfirm(undefined)
    }
  }

  return (
    <dialog
      ref={ref}
      className="ticket-dialog"
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault()
        onCancel()
      }}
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
              value={note}
              onChange={(event) => {
                setNote(event.target.value)
                setError(null)
              }}
              aria-invalid={error ? true : undefined}
              aria-describedby={error ? `${noteId}-error` : undefined}
              autoFocus
            />
            {error && (
              <p className="field__error" id={`${noteId}-error`}>
                {error}
              </p>
            )}
          </div>
        )}
        <div className="ticket-dialog__actions">
          <button type="button" className="btn btn--ghost" onClick={onCancel} disabled={busy}>
            Cancel
          </button>
          <button type="submit" className={danger ? 'btn btn--danger' : 'btn btn--primary'} disabled={busy}>
            {confirmLabel}
          </button>
        </div>
      </form>
    </dialog>
  )
}
