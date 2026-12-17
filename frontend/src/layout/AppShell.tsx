import { useEffect, useState } from 'react'
import {
  Link,
  NavLink,
  Outlet,
  ScrollRestoration,
  useLocation,
  useNavigate,
  useSearchParams,
  type Location,
} from 'react-router'
import { ApiError } from '../api/client'
import { useAuth } from '../auth/useAuth'
import { Avatar, Logo } from '../components/Badges'
import { EscalationsBell } from '../features/escalations/EscalationsBell'
import { prefetchAdminPages } from '../features/settings/lazyAdminPages'
import { findView, teamView, viewsFor, type QueueView } from '../features/tickets/views'
import { useTicketCount } from '../features/tickets/queries'
import { useTeams } from '../features/teams/queries'
import { LiveIndicator } from '../live/LiveIndicator'
import { useLiveEvents } from '../live/useLiveEvents'

export function AppShell() {
  const { user, isAgent, isAdmin, signOut } = useAuth()
  const navigate = useNavigate()
  const [signOutError, setSignOutError] = useState<string | null>(null)
  // One live connection for the whole app: lists, counts, the open ticket and the bell refresh by themselves.
  const liveStatus = useLiveEvents(Boolean(user))

  async function handleSignOut() {
    setSignOutError(null)
    try {
      await signOut()
      navigate('/login', { replace: true })
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) {
        // The session had already ended on the server, so they are signed out either way.
        navigate('/login', { replace: true })
        return
      }
      setSignOutError("Couldn't sign you out. Check your connection and try again; you're still signed in.")
    }
  }

  return (
    <div className="app">
      <header className="topbar">
        <Link to="/tickets" className="topbar__brand" aria-label="Ticketline home">
          <Logo />
        </Link>
        <SearchBox />
        {isAdmin && (
          <NavLink
            to="/admin/teams"
            className="topbar__link"
            onMouseEnter={prefetchAdminPages}
            onFocus={prefetchAdminPages}
            onTouchStart={prefetchAdminPages}
          >
            {/* On a phone the words don't fit beside the bell and Sign out, so only the icon shows. */}
            <svg className="topbar__link-icon" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
              <path d="M4 6h10M18 6h2M4 12h4M12 12h8M4 18h12" />
              <circle cx="16" cy="6" r="2" />
              <circle cx="10" cy="12" r="2" />
              <circle cx="18" cy="18" r="2" />
            </svg>
            <span className="topbar__link-text">Admin settings</span>
          </NavLink>
        )}
        <LiveIndicator status={liveStatus} />
        {isAgent && <EscalationsBell />}
        <div className="topbar__user">
          <Avatar name={user!.displayName} support={isAgent} />
          <div className="topbar__who">
            <div className="topbar__name">{user!.displayName}</div>
            <div className="muted small">{isAdmin ? 'Admin' : isAgent ? 'Agent' : 'Staff'}</div>
          </div>
          <button type="button" className="btn btn--ghost btn--small" onClick={handleSignOut}>
            Sign out
          </button>
        </div>
      </header>
      {signOutError && (
        <p className="error-banner app__alert" role="alert">
          {signOutError}
        </p>
      )}
      <div className="app__body">
        <QueueNav />
        <Outlet />
      </div>
      {/* On phones the page itself scrolls. Keying the list by its URL means coming back to the
          same view (by Back or by the "Back to tickets" link) returns to where you were in it. */}
      <ScrollRestoration getKey={scrollKey} />
    </div>
  )
}

function scrollKey(location: Location): string {
  return location.pathname === '/tickets' ? `${location.pathname}${location.search}` : location.key
}

/** Search box bound to ?q= on the tickets pages, updated as you type (debounced). */
function SearchBox() {
  const [params, setParams] = useSearchParams()
  const location = useLocation()
  const navigate = useNavigate()
  const current = params.get('q') ?? ''
  const [text, setText] = useState(current)
  const [lastUrlValue, setLastUrlValue] = useState(current)
  // The URL changed from elsewhere (a link, back button): show its value.
  if (current !== lastUrlValue) {
    setLastUrlValue(current)
    setText(current)
  }

  useEffect(() => {
    // Compare trimmed, so a trailing space while typing doesn't keep rewriting the URL.
    if (text.trim() === current) return
    const timer = setTimeout(() => {
      const next = new URLSearchParams(params)
      next.delete('page') // a new search starts from the first page
      if (text.trim()) next.set('q', text.trim())
      else next.delete('q')
      if (location.pathname.startsWith('/tickets')) setParams(next, { replace: true })
      else navigate({ pathname: '/tickets', search: `?${next}` })
    }, 250)
    return () => clearTimeout(timer)
  }, [text, current, params, setParams, location.pathname, navigate])

  return (
    <label className="search">
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
        <circle cx="11" cy="11" r="7" />
        <path d="m20 20-3.5-3.5" />
      </svg>
      <span className="visually-hidden">Search tickets</span>
      <input
        type="search"
        value={text}
        onChange={(event) => setText(event.target.value)}
        placeholder="Search by title or TL- number"
      />
    </label>
  )
}

function QueueNav() {
  const { isAgent } = useAuth()
  const [params] = useSearchParams()
  const location = useLocation()
  const teams = useTeams(isAgent).data
  const active = findView(isAgent, params.get('view'), teams)
  // Outside the ticket pages (the admin screens) no view is the current one.
  const onTickets = location.pathname.startsWith('/tickets')
  const activeId = onTickets ? active.id : null
  const teamViews = isAgent
    ? (teams ?? []).filter((team) => team.isActive).map((team) => teamView(team.id, team.name))
    : []

  return (
    <nav className="queues" aria-label="Ticket views">
      <Link className="btn btn--primary btn--block" to={{ pathname: '/tickets/new', search: `?view=${active.id}` }}>
        New ticket
      </Link>
      <ul>
        {viewsFor(isAgent).map((view) => (
          <li key={view.id}>
            <QueueLink view={view} active={view.id === activeId} />
          </li>
        ))}
      </ul>
      {teamViews.length > 0 && (
        <>
          <h2 className="queues__heading" id="queues-teams">
            Teams
          </h2>
          <ul aria-labelledby="queues-teams">
            {teamViews.map((view) => (
              <li key={view.id}>
                <QueueLink view={view} active={view.id === activeId} />
              </li>
            ))}
          </ul>
        </>
      )}
    </nav>
  )
}

function QueueLink({ view, active }: { view: QueueView; active: boolean }) {
  const count = useTicketCount(view.query)
  return (
    <Link
      className={active ? 'queue queue--active' : 'queue'}
      aria-current={active ? 'page' : undefined}
      to={{ pathname: '/tickets', search: `?view=${view.id}` }}
    >
      <span>{view.label}</span>
      <span className="muted">{count ?? ''}</span>
    </Link>
  )
}
