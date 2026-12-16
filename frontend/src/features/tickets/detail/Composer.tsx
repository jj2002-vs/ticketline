import { useId, useState, type FormEvent } from 'react'
import { ApiError } from '../../../api/client'
import { api } from '../../../api/endpoints'
import type { TicketDetail } from '../../../api/types'
import { useRefreshTickets } from '../queries'
import { firstName } from './format'
import type { TicketChange } from './useTicketChange'
import { canSetPendingAfterReply } from './workflow'

type Kind = 'reply' | 'internal'

/** Where replies and internal notes are written. Hidden on closed tickets. */
export function Composer({ ticket, isAgent, change }: { ticket: TicketDetail; isAgent: boolean; change: TicketChange }) {
  const refresh = useRefreshTickets()
  const textId = useId()
  const thenId = useId()
  const [kind, setKind] = useState<Kind>('reply')
  const [body, setBody] = useState('')
  const [thenPending, setThenPending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  if (ticket.status === 'Closed') {
    return (
      <p className="composer-closed muted" role="note">
        This ticket is closed. Raise a new ticket if the problem comes back.
      </p>
    )
  }

  const internal = isAgent && kind === 'internal'
  const offerPending = isAgent && !internal && canSetPendingAfterReply(ticket.status)
  const replyLabel = isAgent ? `Reply to ${firstName(ticket.requester.displayName)}` : 'Add a reply'

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!body.trim()) {
      setError('Write a message first.')
      return
    }
    setBusy(true)
    setError(null)
    try {
      await api.addComment(ticket.id, body.trim(), internal)
      setBody('')
      if (offerPending && thenPending) {
        // A reply doesn't change the ticket's version, so the version we have is still current.
        await change.run(() => api.changeStatus(ticket.id, ticket.version, 'Pending', undefined))
      }
      setThenPending(false)
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.summary : 'Your message couldn’t be sent. Try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className={internal ? 'composer composer--internal' : 'composer'} onSubmit={submit} noValidate aria-label="Write a message">
      {isAgent && (
        <div className="composer__tabs" role="tablist" aria-label="Message type">
          <button type="button" role="tab" aria-selected={kind === 'reply'} className="composer__tab" onClick={() => setKind('reply')}>
            {replyLabel}
          </button>
          <button type="button" role="tab" aria-selected={kind === 'internal'} className="composer__tab" onClick={() => setKind('internal')}>
            Internal note
          </button>
        </div>
      )}

      <label className="visually-hidden" htmlFor={textId}>
        {internal ? 'Internal note (only agents can see this)' : isAgent ? replyLabel : 'Your reply'}
      </label>
      <textarea
        id={textId}
        className="composer__text"
        rows={3}
        value={body}
        onChange={(event) => {
          setBody(event.target.value)
          setError(null)
        }}
        placeholder={internal ? 'Only agents and admins will see this…' : 'Write a reply…'}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${textId}-error` : undefined}
      />

      {error && (
        <p className="field__error composer__error" id={`${textId}-error`} role="alert">
          {error}
        </p>
      )}

      <div className="composer__footer">
        {!isAgent && ticket.status === 'Pending' && <span className="muted small composer__hint">Replying will reopen this ticket.</span>}
        {offerPending && (
          <label className="muted small" htmlFor={thenId}>
            Then set{' '}
            <select id={thenId} className="select select--inline" value={thenPending ? 'Pending' : 'keep'} onChange={(event) => setThenPending(event.target.value === 'Pending')}>
              <option value="keep">Keep as {ticket.status}</option>
              <option value="Pending">Pending</option>
            </select>
          </label>
        )}
        <button type="submit" className="btn btn--primary" disabled={busy || change.busy}>
          {busy ? 'Sending…' : internal ? 'Add note' : 'Send reply'}
        </button>
      </div>
    </form>
  )
}
