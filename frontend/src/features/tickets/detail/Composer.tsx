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
  // One draft per kind: switching to "Reply" must never turn a half-written internal note into a public reply.
  const [drafts, setDrafts] = useState<Record<Kind, string>>({ reply: '', internal: '' })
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
  const current: Kind = internal ? 'internal' : 'reply'
  const body = drafts[current]
  const offerPending = isAgent && !internal && canSetPendingAfterReply(ticket.status)
  const requester = firstName(ticket.requester.displayName)
  const replyLabel = isAgent ? `Reply to ${requester}` : 'Your reply'
  const sendLabel = internal ? 'Add internal note' : isAgent ? `Send reply to ${requester}` : 'Send reply'

  function switchTo(next: Kind) {
    setKind(next)
    setError(null)
  }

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
      setDrafts((all) => ({ ...all, [current]: '' }))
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
        <div className="composer__modes" role="group" aria-label="Message type">
          <button type="button" aria-pressed={kind === 'reply'} className="composer__mode" onClick={() => switchTo('reply')}>
            {replyLabel}
          </button>
          <button type="button" aria-pressed={kind === 'internal'} className="composer__mode" onClick={() => switchTo('internal')}>
            Internal note
          </button>
        </div>
      )}

      <label className="visually-hidden" htmlFor={textId}>
        {internal ? 'Internal note (only agents can see this)' : replyLabel}
      </label>
      <textarea
        id={textId}
        className="composer__text"
        rows={3}
        value={body}
        onChange={(event) => {
          const text = event.target.value
          setDrafts((all) => ({ ...all, [current]: text }))
          setError(null)
        }}
        placeholder={internal ? 'Only agents and admins will see this…' : isAgent ? `Write to ${requester}…` : 'Write a reply…'}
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
        {internal && <span className="muted small composer__hint">Only agents and admins can see internal notes.</span>}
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
          {busy ? 'Sending…' : sendLabel}
        </button>
      </div>
    </form>
  )
}
