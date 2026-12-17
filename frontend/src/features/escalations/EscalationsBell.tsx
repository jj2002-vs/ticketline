import { useEffect, useId, useRef, useState } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../../api/client'
import type { Escalation } from '../../api/types'
import { useAuth } from '../../auth/useAuth'
import { timeAgo } from '../tickets/detail/format'
import { useAcknowledgeEscalation, useUnacknowledgedEscalations } from './queries'
import { escalationText, raisedText } from './text'
import './escalations.css'

/**
 * The header bell for agents and admins: how many missed or nearly-missed targets are waiting, and a
 * panel listing them with a link to each ticket and a button to acknowledge it.
 */
export function EscalationsBell() {
  const { isAgent } = useAuth()
  const id = useId()
  const escalations = useUnacknowledgedEscalations(isAgent)
  const acknowledge = useAcknowledgeEscalation()
  const [open, setOpen] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const root = useRef<HTMLDivElement>(null)
  const button = useRef<HTMLButtonElement>(null)
  const heading = useRef<HTMLHeadingElement>(null)

  // While open: Escape closes it (back to the bell), and so does pressing anywhere outside it or tabbing away.
  useEffect(() => {
    if (!open) return
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        setOpen(false)
        button.current?.focus()
      }
    }
    function onPointerDown(event: PointerEvent) {
      if (!root.current?.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('keydown', onKeyDown)
    document.addEventListener('pointerdown', onPointerDown)
    return () => {
      document.removeEventListener('keydown', onKeyDown)
      document.removeEventListener('pointerdown', onPointerDown)
    }
  }, [open])

  if (!isAgent) return null

  const items = escalations.data ?? []
  const count = items.length
  const label = count === 0 ? 'Notifications, none unread' : `Notifications, ${count} unread`

  function acknowledgeOne(escalation: Escalation) {
    setError(null)
    acknowledge.mutate(escalation.id, {
      // The button just pressed is gone, so keep keyboard focus inside the panel.
      onSuccess: () => heading.current?.focus(),
      onError: (failure) =>
        setError(failure instanceof ApiError ? failure.summary : "Couldn't reach Ticketline. Check your connection and try again."),
    })
  }

  return (
    <div
      className="bell"
      ref={root}
      onBlur={(event) => {
        // Tabbing out of the panel closes it, so it never covers whatever has focus next.
        const next = event.relatedTarget as Node | null
        if (open && next && !root.current?.contains(next)) setOpen(false)
      }}
    >
      <button
        ref={button}
        type="button"
        className="bell__button"
        aria-label={label}
        aria-expanded={open}
        aria-controls={`${id}-panel`}
        onClick={() => {
          setError(null)
          setOpen((current) => !current)
        }}
      >
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
          <path d="M6 8a6 6 0 1 1 12 0c0 7 3 9 3 9H3s3-2 3-9" />
          <path d="M10.3 21a1.94 1.94 0 0 0 3.4 0" />
        </svg>
        {count > 0 && (
          <span className="bell__count" aria-hidden="true">
            {count > 9 ? '9+' : count}
          </span>
        )}
      </button>

      {open && (
        <div id={`${id}-panel`} className="bell__panel" role="region" aria-labelledby={`${id}-heading`}>
          <h2 id={`${id}-heading`} className="bell__heading" tabIndex={-1} ref={heading}>
            Notifications
          </h2>
          {error && (
            <p className="error-banner bell__error" role="alert">
              {error}
            </p>
          )}
          {escalations.isPending ? (
            <p className="muted small" role="status">
              Loading…
            </p>
          ) : escalations.isError && !escalations.data ? (
            <p className="muted small">Couldn't load notifications. They'll be checked again in a minute.</p>
          ) : count === 0 ? (
            <p className="muted small">You're all caught up.</p>
          ) : (
            <ul className="bell__list">
              {items.map((escalation) => (
                <li key={escalation.id} className={`bell__item bell__item--${escalation.kind.toLowerCase()}`}>
                  <Link className="bell__ticket" to={`/tickets/${escalation.ticket.id}`} onClick={() => setOpen(false)}>
                    <span className="bell__ref">{escalation.ticket.reference}</span> {escalation.ticket.title}
                  </Link>
                  <span className="bell__what">{escalationText(escalation)}</span>
                  <span className="muted small">
                    {raisedText(escalation)}
                    <time dateTime={escalation.occurredAt}>{timeAgo(escalation.occurredAt)}</time>
                  </span>
                  <button
                    type="button"
                    className="btn btn--small bell__ack"
                    aria-label={`Acknowledge ${escalation.ticket.reference}: ${escalationText(escalation)}`}
                    disabled={acknowledge.isPending && acknowledge.variables === escalation.id}
                    onClick={() => acknowledgeOne(escalation)}
                  >
                    Acknowledge
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  )
}
