import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import type { Team, UpdateTeamInput } from '../../api/types'
import { TEAM_NAME_MAX } from './limits'

/** The team's name as a heading, with an inline form to rename it. */
export function TeamName({
  team,
  headingId,
  save,
  busy,
}: {
  team: Team
  headingId: string
  save: (input: UpdateTeamInput) => Promise<boolean>
  busy: boolean
}) {
  const inputId = useId()
  const [draft, setDraft] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const input = useRef<HTMLInputElement>(null)
  const renameButton = useRef<HTMLButtonElement>(null)
  const editing = draft !== null

  useEffect(() => {
    if (editing) input.current?.focus()
  }, [editing])

  function close() {
    setDraft(null)
    setError(null)
    // The Rename button comes back in place of the form; keep keyboard focus there.
    setTimeout(() => renameButton.current?.focus(), 0)
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    const name = (draft ?? '').trim()
    if (!name) {
      setError('Give the team a name.')
      return
    }
    if (name === team.name) {
      close()
      return
    }
    setError(null)
    if (await save({ name })) close()
  }

  if (!editing) {
    return (
      <div className="team-card__header">
        <h2 id={headingId} className="team-card__name" tabIndex={-1}>
          {team.name}
        </h2>
        {!team.isActive && <span className="team-tag team-tag--muted">Inactive</span>}
        <button
          ref={renameButton}
          type="button"
          className="btn btn--ghost btn--small team-card__rename"
          aria-label={`Rename ${team.name}`}
          onClick={() => setDraft(team.name)}
        >
          Rename
        </button>
      </div>
    )
  }

  return (
    <form className="team-rename" onSubmit={(event) => void submit(event)} noValidate>
      <h2 id={headingId} className="visually-hidden" tabIndex={-1}>
        {team.name}
      </h2>
      <div className="team-rename__row">
        <label className="visually-hidden" htmlFor={inputId}>
          New name for {team.name}
        </label>
        <input
          ref={input}
          id={inputId}
          className="input"
          value={draft}
          maxLength={TEAM_NAME_MAX}
          autoComplete="off"
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${inputId}-error` : undefined}
          onChange={(event) => setDraft(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === 'Escape') {
              event.preventDefault()
              close()
            }
          }}
        />
        <button type="submit" className="btn btn--primary btn--small" disabled={busy}>
          {busy ? 'Saving…' : 'Save'}
        </button>
        <button type="button" className="btn btn--ghost btn--small" onClick={close}>
          Cancel
        </button>
      </div>
      {error && (
        <p id={`${inputId}-error`} className="field__error" role="alert">
          {error}
        </p>
      )}
    </form>
  )
}
