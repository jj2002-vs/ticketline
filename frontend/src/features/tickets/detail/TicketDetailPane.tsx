import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router'
import { ApiError } from '../../../api/client'
import { PriorityBadge, StatusPill } from '../../../components/Badges'
import { dateTime } from '../../../components/labels'
import { useAuth } from '../../../auth/useAuth'
import { useLiveEvent } from '../../../live/useLiveEvents'
import type { LiveEvent } from '../../../live/liveEvents'
import { SlaPanel, StaffSlaLine } from '../../sla/SlaViews'
import { useTicket } from '../queries'
import { Composer } from './Composer'
import { Conversation } from './Conversation'
import { EditDescriptionField, EditDetailsBar, EditTitleField } from './EditDetails'
import { autoCloseDate, timeAgo } from './format'
import { TicketActions } from './TicketActions'
import { TicketFacts } from './TicketFacts'
import { useEditDetails } from './useEditDetails'
import { useTicketChange } from './useTicketChange'
import '../../../live/live.css'
import './detail.css'

/** Changes someone else makes to the open ticket that are worth a quiet "Updated by …" note. */
const NOTEWORTHY: ReadonlySet<LiveEvent['kind']> = new Set([
  'ticket.updated',
  'ticket.closed',
  'comment.added',
  'comment.edited',
  'comment.deleted',
])

/** How long "Updated by …" stays before it fades away by itself. */
export const LIVE_NOTE_MS = 8_000

/** The right-hand side of the split view: one ticket, its actions and its conversation. */
export function TicketDetailPane() {
  const { ticketId } = useParams()
  const id = Number(ticketId)
  // Keyed by ticket, so banners, drafts, scroll position and focus handling start fresh for each one.
  return <TicketDetailView key={id} id={id} />
}

function TicketDetailView({ id }: { id: number }) {
  const { isAgent, user } = useAuth()
  const location = useLocation()
  const ticketQuery = useTicket(id)
  const rootRef = useRef<HTMLElement>(null)
  const titleRef = useRef<HTMLHeadingElement>(null)
  const focusedTitle = useRef(false)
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
  const liveNote = useLiveNote(id, user?.id)
  const canEditDetails = isAgent && ticketQuery.data !== undefined && ticketQuery.data.status !== 'Closed'
  const edit = useEditDetails(ticketQuery.data, canEditDetails, change, titleRef)

  // A new ticket starts at the top of the pane, not wherever the last one was scrolled to.
  useLayoutEffect(() => {
    const pane = rootRef.current?.closest<HTMLElement>('.split__detail')
    if (pane) pane.scrollTop = 0
  }, [])

  // Once per ticket (not on every refetch), move focus to its title so keyboard and screen-reader users
  // land on what just opened. On phones the list they clicked in is hidden at this point.
  const loaded = ticketQuery.data !== undefined
  useEffect(() => {
    if (!loaded || focusedTitle.current) return
    focusedTitle.current = true
    titleRef.current?.focus({ preventScroll: true })
  }, [loaded])

  if (!Number.isInteger(id) || (ticketQuery.error instanceof ApiError && ticketQuery.error.status === 404)) {
    return (
      <div className="empty" ref={(node) => void (rootRef.current = node)}>
        <h2>Ticket not found</h2>
        <p className="muted">It may not exist, or it isn't one you can see.</p>
        <Link className="detail__back" to={{ pathname: '/tickets', search: location.search }}>
          <span aria-hidden="true">← </span>Back to tickets
        </Link>
      </div>
    )
  }

  // Only when there's nothing to show: a failed background refresh keeps the ticket (and any unsent draft) on screen.
  if (ticketQuery.isError && !ticketQuery.data) {
    return (
      <div className="detail" ref={(node) => void (rootRef.current = node)}>
        <p className="error-banner" role="alert">
          This ticket couldn't be loaded.{' '}
          <button type="button" className="btn btn--ghost btn--small" onClick={() => void ticketQuery.refetch()}>
            Try again
          </button>
        </p>
      </div>
    )
  }

  if (!ticketQuery.data) {
    return (
      <div className="detail" ref={(node) => void (rootRef.current = node)}>
        <p className="muted" role="status">
          Loading ticket…
        </p>
      </div>
    )
  }

  const ticket = ticketQuery.data

  return (
    <article className="detail ticket-detail" aria-labelledby="ticket-title" ref={rootRef}>
      <title>{`${ticket.reference} ${ticket.title} · Ticketline`}</title>

      {ticketQuery.isError && (
        <p className="notice notice--quiet" role="status">
          <span>Couldn't check for updates, so this may be out of date.</span>
          <button type="button" className="btn btn--ghost btn--small" onClick={() => void ticketQuery.refetch()}>
            Try again
          </button>
        </p>
      )}
      <div role="status">
        {liveNote.text && (
          <div className="live-toast">
            <span>{liveNote.text}</span>
            <button type="button" className="btn btn--ghost btn--small" onClick={liveNote.dismiss}>
              Dismiss
            </button>
          </div>
        )}
      </div>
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
          {edit.state ? (
            <>
              {/* The heading stays (for the page outline and focus), hidden while the title is being edited. */}
              <h1 id="ticket-title" className="visually-hidden" tabIndex={-1} ref={titleRef}>
                {ticket.title}
              </h1>
              <EditTitleField state={edit.state} />
            </>
          ) : (
            <div className="detail__title-row">
              <h1 id="ticket-title" className="detail__title" tabIndex={-1} ref={titleRef}>
                {ticket.title}
              </h1>
              {canEditDetails && (
                <button ref={edit.editButtonRef} type="button" className="btn btn--ghost btn--small detail__edit" onClick={edit.start}>
                  Edit details
                </button>
              )}
            </div>
          )}
          <div className="detail__pills">
            <StatusPill status={ticket.status} />
            <PriorityBadge priority={ticket.priority} full />
          </div>
          {!isAgent && <StaffSlaLine sla={ticket.sla} />}
        </div>
        <TicketActions ticket={ticket} isAgent={isAgent} change={change} />
      </header>

      <TicketFacts ticket={ticket} isAgent={isAgent} change={change} edit={edit.state} />
      {isAgent && <SlaPanel sla={ticket.sla} />}

      {edit.state ? (
        <>
          <EditDescriptionField state={edit.state} />
          <EditDetailsBar state={edit.state} formError={edit.formError} onSubmit={(event) => void edit.submit(event)} onCancel={edit.cancel} />
        </>
      ) : (
        <p className="detail__description">{ticket.description}</p>
      )}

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

/**
 * "Updated by Alex Morgan" when someone else changes this ticket while it's open. The page refreshes by itself
 * (the live stream invalidates it); this only says why, and never touches what the viewer is typing.
 */
function useLiveNote(ticketId: number, me: string | undefined) {
  const [note, setNote] = useState<{ text: string; key: number } | null>(null)

  useLiveEvent((event) => {
    if (event.ticketId !== ticketId || !NOTEWORTHY.has(event.kind) || event.actorId === me) return
    setNote((previous) => ({ text: `Updated by ${event.actorName ?? 'someone else'}`, key: (previous?.key ?? 0) + 1 }))
  })

  // Each new change restarts the timer.
  useEffect(() => {
    if (!note) return
    const timer = setTimeout(() => setNote(null), LIVE_NOTE_MS)
    return () => clearTimeout(timer)
  }, [note])

  return { text: note?.text ?? null, dismiss: () => setNote(null) }
}
