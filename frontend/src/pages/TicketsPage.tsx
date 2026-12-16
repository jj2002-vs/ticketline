import { Link, Outlet, useLocation, useMatch, useParams } from 'react-router'
import { useAuth } from '../auth/useAuth'
import { TicketListPane } from '../features/tickets/list/TicketListPane'

/** The split view: the queue on the left, the open ticket (or the new-ticket form) on the right. */
export function TicketsPage() {
  const { ticketId } = useParams()
  const creating = useMatch('/tickets/new')
  const detailOpen = Boolean(ticketId || creating)
  const { search } = useLocation()

  return (
    // On narrow screens only one side shows at a time; this class says which.
    <div className={detailOpen ? 'split split--detail-open' : 'split'}>
      <TicketListPane />
      <section className="split__detail" aria-label="Ticket">
        {/* Hidden by CSS on wide screens, where the list is always beside the ticket. */}
        <Link className="back-link" to={{ pathname: '/tickets', search }}>
          <span aria-hidden="true">←</span> Back to tickets
        </Link>
        <Outlet />
      </section>
    </div>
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
