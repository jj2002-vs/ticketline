import { useLayoutEffect, useRef } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import type { TicketSort, TicketSummary } from '../../../api/types'
import { useAuth } from '../../../auth/useAuth'
import { PriorityBadge } from '../../../components/Badges'
import { initials, shortAge } from '../../../components/labels'
import { useNow } from '../../../components/useNow'
import { SlaChip } from '../../sla/SlaViews'
import { useTeams } from '../../teams/queries'
import { useTicketList } from '../queries'
import { defaultSort, findView, sortOptionsFor } from '../views'
import './list.css'

export const PAGE_SIZE = 25

function readSort(value: string | null, isAgent: boolean): TicketSort {
  return sortOptionsFor(isAgent).some((option) => option.value === value) ? (value as TicketSort) : defaultSort(isAgent)
}

function readPage(value: string | null): number {
  const page = Number(value)
  return Number.isInteger(page) && page > 1 ? page : 1
}

/** The left side of the split view: one queue view, searched, sorted and paged from the URL. */
export function TicketListPane() {
  const { isAgent } = useAuth()
  const [params, setParams] = useSearchParams()
  const { ticketId } = useParams()

  const teams = useTeams(isAgent).data
  const view = findView(isAgent, params.get('view'), teams)
  // In a team's own view every row has the same team, so the label would only add noise.
  const showTeam = isAgent && view.query.teamId === undefined
  const search = params.get('q')?.trim() || undefined
  const sort = readSort(params.get('sort'), isAgent)
  const page = readPage(params.get('page'))

  const list = useTicketList({ ...view.query, search, sort, page, pageSize: PAGE_SIZE })
  const data = list.data
  const openId = Number(ticketId)
  // One clock for every row's "Due 3h" chip, refreshed each minute.
  const now = useNow(60_000)

  // A new view, search, order or page starts at the top of the list (the pane scrolls on its own on wide screens).
  const pane = useRef<HTMLElement>(null)
  useLayoutEffect(() => {
    if (pane.current) pane.current.scrollTop = 0
  }, [view.id, search, sort, page])

  function updateParams(changes: Record<string, string | null>) {
    const next = new URLSearchParams(params)
    for (const [key, value] of Object.entries(changes)) {
      if (value === null) next.delete(key)
      else next.set(key, value)
    }
    setParams(next)
  }

  // Rows keep the view, search, sort and page, so opening a ticket doesn't lose your place.
  const rowSearch = params.toString() ? `?${params}` : ''
  const withoutSearch = new URLSearchParams(params)
  withoutSearch.delete('q')
  withoutSearch.delete('page')

  return (
    <section ref={pane} className="split__list" aria-label="Ticket list">
      <div className="pane-header">
        <h2 className="ticket-list__heading">
          {view.label}
          {data && <span className="ticket-list__count">{data.totalCount}</span>}
        </h2>
        <label className="ticket-list__sort">
          <span>Sort</span>
          <select
            className="select"
            value={sort}
            onChange={(event) => updateParams({ sort: event.target.value, page: null })}
          >
            {sortOptionsFor(isAgent).map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>
      </div>

      {search && (
        <p className="ticket-list__search">
          Results for <strong>“{search}”</strong>{' '}
          <Link to={{ pathname: '/tickets', search: withoutSearch.toString() ? `?${withoutSearch}` : '' }}>
            Clear search
          </Link>
        </p>
      )}

      {list.isPending ? (
        <p className="ticket-list__status muted" role="status">
          Loading tickets…
        </p>
      ) : list.isError && !data ? (
        <div className="ticket-list__status">
          <p className="error-banner" role="alert">
            Couldn't load tickets.{' '}
            <button type="button" className="btn btn--ghost btn--small" onClick={() => void list.refetch()}>
              Try again
            </button>
          </p>
        </div>
      ) : data && data.items.length === 0 ? (
        <EmptyList
          search={search}
          viewLabel={view.label}
          staffOpenView={!isAgent && view.id === 'open'}
          viewId={view.id}
          beyondLastPage={page > 1 && data.totalCount > 0}
          onFirstPage={() => updateParams({ page: null })}
        />
      ) : data ? (
        <>
          <ul className="ticket-list" aria-busy={list.isFetching}>
            {data.items.map((ticket) => (
              <li key={ticket.id}>
                <TicketRow
                  ticket={ticket}
                  selected={ticket.id === openId}
                  showRequester={isAgent}
                  showTeam={showTeam}
                  showSla={isAgent}
                  now={now}
                  search={rowSearch}
                />
              </li>
            ))}
          </ul>
          <Pager
            page={data.page}
            pageSize={data.pageSize}
            total={data.totalCount}
            shown={data.items.length}
            onPage={(next) => updateParams({ page: next > 1 ? String(next) : null })}
          />
        </>
      ) : null}
    </section>
  )
}

function TicketRow({
  ticket,
  selected,
  showRequester,
  showTeam,
  showSla,
  now,
  search,
}: {
  ticket: TicketSummary
  selected: boolean
  showRequester: boolean
  showTeam: boolean
  showSla: boolean
  now: Date
  search: string
}) {
  return (
    <Link
      to={{ pathname: `/tickets/${ticket.id}`, search }}
      className={selected ? 'ticket-row ticket-row--selected' : 'ticket-row'}
      aria-current={selected ? 'page' : undefined}
    >
      <PriorityBadge priority={ticket.priority} />
      <span className="ticket-row__main">
        <span className="ticket-row__title">{ticket.title}</span>
        <span className="ticket-row__meta">
          {ticket.reference}
          {showRequester && ` · ${ticket.requester.displayName}`} ·{' '}
          <time dateTime={ticket.createdAt}>{shortAge(ticket.createdAt)}</time>
          {showTeam && ticket.team && (
            <>
              {' '}
              <span className="ticket-row__team">
                <span className="visually-hidden">Team: </span>
                {ticket.team.name}
              </span>
            </>
          )}
          {/* On the meta line, not beside the status: there it widened the side column and cut the title short. */}
          {showSla && (
            <>
              {' '}
              <SlaChip sla={ticket.sla} now={now} />
            </>
          )}
        </span>
      </span>
      <span className="ticket-row__side">
        <span className="ticket-row__status">{ticket.status}</span>
        {ticket.assignee ? (
          <span className="assignee-chip" title={`Assigned to ${ticket.assignee.displayName}`}>
            <span aria-hidden="true">{initials(ticket.assignee.displayName)}</span>
            <span className="visually-hidden">Assigned to {ticket.assignee.displayName}</span>
          </span>
        ) : (
          <span className="assignee-chip assignee-chip--none">Unassigned</span>
        )}
      </span>
    </Link>
  )
}

function EmptyList({
  search,
  viewLabel,
  staffOpenView,
  viewId,
  beyondLastPage,
  onFirstPage,
}: {
  search: string | undefined
  viewLabel: string
  staffOpenView: boolean
  viewId: string
  beyondLastPage: boolean
  onFirstPage: () => void
}) {
  if (beyondLastPage) {
    return (
      <div className="ticket-list__empty">
        <p>There's nothing on this page.</p>
        <button type="button" className="btn btn--ghost btn--small" onClick={onFirstPage}>
          Back to the first page
        </button>
      </div>
    )
  }

  if (search) {
    return (
      <div className="ticket-list__empty">
        <p>No tickets match “{search}”.</p>
        <p className="muted small">Try fewer words, or search by ticket number, e.g. TL-1042.</p>
      </div>
    )
  }

  if (staffOpenView) {
    return (
      <div className="ticket-list__empty">
        <p>You have no open tickets.</p>
        <p className="muted small">If something isn't working, let IT know.</p>
        <Link className="btn btn--primary btn--small" to={{ pathname: '/tickets/new', search: `?view=${viewId}` }}>
          Raise a ticket
        </Link>
      </div>
    )
  }

  if (viewId === 'at-risk') {
    return (
      <div className="ticket-list__empty">
        <p>No open tickets are at risk of missing a target.</p>
      </div>
    )
  }

  if (viewId === 'breached') {
    return (
      <div className="ticket-list__empty">
        <p>No open tickets have missed a target.</p>
      </div>
    )
  }

  if (viewId.startsWith('team-')) {
    return (
      <div className="ticket-list__empty">
        <p>{viewLabel} has no open tickets right now.</p>
      </div>
    )
  }

  return (
    <div className="ticket-list__empty">
      <p>No tickets in {viewLabel.toLowerCase()} right now.</p>
    </div>
  )
}

function Pager({
  page,
  pageSize,
  total,
  shown,
  onPage,
}: {
  page: number
  pageSize: number
  total: number
  shown: number
  onPage: (page: number) => void
}) {
  if (total <= pageSize) return null

  const first = (page - 1) * pageSize + 1
  const last = first + shown - 1
  const lastPage = Math.ceil(total / pageSize)

  return (
    <nav className="ticket-list__pager" aria-label="Pages">
      <span className="muted small">
        {first}–{last} of {total}
      </span>
      <span className="ticket-list__pager-buttons">
        <button type="button" className="btn btn--ghost btn--small" disabled={page <= 1} onClick={() => onPage(page - 1)}>
          Previous
        </button>
        <button
          type="button"
          className="btn btn--ghost btn--small"
          disabled={page >= lastPage}
          onClick={() => onPage(page + 1)}
        >
          Next
        </button>
      </span>
    </nav>
  )
}
