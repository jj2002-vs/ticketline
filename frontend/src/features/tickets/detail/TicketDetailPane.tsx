import { useState } from 'react'
import { Link, useLocation, useParams } from 'react-router'
import { ApiError } from '../../../api/client'
import { PriorityBadge, StatusPill } from '../../../components/Badges'
import { dateTime } from '../../../components/labels'
import { useAuth } from '../../../auth/useAuth'
import { useTicket } from '../queries'
import { Composer } from './Composer'
import { Conversation } from './Conversation'
import { autoCloseDate, timeAgo } from './format'
import { TicketActions } from './TicketActions'
import { TicketFacts } from './TicketFacts'
import { useTicketChange } from './useTicketChange'
import './detail.css'

/** The right-hand side of the split view: one ticket, its actions and its conversation. */
export function TicketDetailPane() {
  const { ticketId } = useParams()
  const id = Number(ticketId)
  // Keyed by ticket, so banners and drafts don't carry over when switching tickets.
  return <TicketDetailView key={id} id={id} />
}

function TicketDetailView({ id }: { id: number }) {
  const { isAgent } = useAuth()
  const location = useLocation()
  const ticketQuery = useTicket(id)
  const [conflict, setConflict] = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)
  const change = useTicketChange(id, {
    onConflict: () => {
      setActionError(null)
      setConflict(true)
    },
    onError: (message) => setActionError(message),
    onSuccess: () => setActionError(null),
  })

  const backToQueue = (
    <Link className="detail__back" to={{ pathname: '/tickets', search: location.search }}>
      ← Back to tickets
    </Link>
  )

  if (!Number.isInteger(id) || (ticketQuery.error instanceof ApiError && ticketQuery.error.status === 404)) {
    return (
      <div className="empty">
        <h2>Ticket not found</h2>
        <p className="muted">It may not exist, or it isn't one you can see.</p>
        {backToQueue}
      </div>
    )
  }

  if (ticketQuery.isError) {
    return (
      <div className="detail">
        <p className="error-banner" role="alert">
          This ticket couldn't be loaded.{' '}
          <button type="button" className="btn btn--ghost btn--small" onClick={() => void ticketQuery.refetch()}>
            Try again
          </button>
        </p>
      </div>
    )
  }

  if (ticketQuery.isPending) {
    return (
      <div className="detail">
        <p className="muted" role="status">
          Loading ticket…
        </p>
      </div>
    )
  }

  const ticket = ticketQuery.data

  return (
    <article className="detail" aria-labelledby="ticket-title">

      {conflict && (
        <div className="notice" role="alert">
          <span>Someone else changed this ticket, so you're now seeing the latest version. Check it and try again.</span>
          <button type="button" className="btn btn--ghost btn--small" onClick={() => setConflict(false)}>
            Dismiss
          </button>
        </div>
      )}
      {actionError && (
        <p className="error-banner" role="alert">
          {actionError}
        </p>
      )}

      <header className="detail__header">
        <div className="detail__heading">
          <div className="detail__ref">
            {ticket.reference} · raised {timeAgo(ticket.createdAt)}
          </div>
          <h1 id="ticket-title" className="detail__title">
            {ticket.title}
          </h1>
          <div className="detail__pills">
            <StatusPill status={ticket.status} />
            <PriorityBadge priority={ticket.priority} full />
          </div>
        </div>
        <TicketActions ticket={ticket} isAgent={isAgent} change={change} />
      </header>

      <TicketFacts ticket={ticket} isAgent={isAgent} change={change} />

      <p className="detail__description">{ticket.description}</p>

      {ticket.resolution && (ticket.status === 'Resolved' || ticket.status === 'Closed') && (
        <section className="resolution" aria-labelledby="resolution-heading">
          <h2 id="resolution-heading" className="detail__section-title">
            {ticket.status === 'Resolved' ? 'Resolution' : 'Closed'}
          </h2>
          <p className="resolution__text">{ticket.resolution}</p>
          {ticket.status === 'Resolved' && ticket.resolvedAt && (
            <p className="muted small">Closes automatically on {dateTime(autoCloseDate(ticket.resolvedAt))} unless it's reopened.</p>
          )}
          {ticket.status === 'Closed' && ticket.closedAt && <p className="muted small">Closed {dateTime(ticket.closedAt)}.</p>}
        </section>
      )}

      <Conversation ticketId={ticket.id} />
      <Composer ticket={ticket} isAgent={isAgent} change={change} />
    </article>
  )
}
