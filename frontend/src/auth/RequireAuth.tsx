import { Navigate, Outlet, useLocation } from 'react-router'
import { useAuth } from './useAuth'

/** Shows its child routes only to signed-in people; everyone else goes to /login and comes back after. */
export function RequireAuth() {
  const { user, loading } = useAuth()
  const location = useLocation()

  if (loading) {
    return (
      <div className="splash" role="status">
        Loading…
      </div>
    )
  }

  if (!user) {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
  }

  return <Outlet />
}
