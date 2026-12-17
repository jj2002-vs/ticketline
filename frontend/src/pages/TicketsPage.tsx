import { useLayoutEffect, useRef } from 'react'
import { Link, Outlet, useLocation, useMatch, useParams } from 'react-router'
import { useAuth } from '../auth/useAuth'
import { TicketListPane } from '../features/tickets/list/TicketListPane'

/** The split view: the queue on the left, the open ticket (or the new-ticket form) on the right. */
export function TicketsPage() {
  const { ticketId } = useParams()
  const creating = useMatch('/tickets/new')
  const detailOpen = Boolean(ticketId || creating)
  const { search } = useLocation()

  // Each ticket opens at its top, not at the scroll position of the one before.
  const detailPane = useRef<HTMLElement>(null)
  const isCreating = Boolean(creating)
  useLayoutEffect(() => {
    if (detailPane.current) detailPane.current.scrollTop = 0
  }, [ticketId, isCreating])

  return (
    // On narrow screens only one side shows at a time; this class says which.
    <main className={detailOpen ? 'split split--detail-open' : 'split'}>
      {/* The open ticket's title (or "Raise a ticket") is the page's h1; with neither, this one is. */}
      {!detailOpen && <h1 className="visually-hidden">Tickets</h1>}
      <TicketListPane />
      <section ref={detailPane} className="split__detail" aria-label="Ticket">
        {/* Hidden by CSS on wide screens, where the list is always beside the ticket. */}
        <Link className="back-link" to={{ pathname: '/tickets', search }}>
          <span aria-hidden="true">←</span> Back to tickets
        </Link>
        <Outlet />
      </section>
    </main>
  )
}

export function SelectTicketPrompt() {
  const { isAgent } = useAuth()
  return (
    <div className="empty">
      <h2>{isAgent ? 'Pick a ticket from the queue' : 'Pick a ticket to see its progress'}</h2>
      <p className="muted">It opens here, with its full history.</p>
    </div>
  )
}
