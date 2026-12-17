import { Link, Outlet } from 'react-router'
import { useAuth } from './useAuth'

/**
 * Shows its child routes only to admins. Anyone else gets "not found" rather than "forbidden", so the
 * admin screens don't advertise themselves (the API refuses them either way).
 */
export function RequireAdmin() {
  const { isAdmin } = useAuth()
  if (isAdmin) return <Outlet />

  return (
    <main className="admin">
      <div className="empty">
        <title>Page not found · Ticketline</title>
        <h1 className="admin__missing">Page not found</h1>
        <p className="muted">That address doesn't match anything in Ticketline.</p>
        <Link className="btn btn--primary btn--small" to="/tickets">
          Go to tickets
        </Link>
      </div>
    </main>
  )
}
