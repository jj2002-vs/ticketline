import { isRouteErrorResponse, Link, useRouteError } from 'react-router'

/** What went wrong, in words someone can pass on. Details only in development builds. */
function useErrorDetail(): string | null {
  const error = useRouteError()
  if (!import.meta.env.DEV) return null
  if (isRouteErrorResponse(error)) return `${error.status} ${error.statusText}`
  if (error instanceof Error) return error.message
  return null
}

function ErrorBody({ detail }: { detail: string | null }) {
  return (
    <>
      <h1>Something went wrong</h1>
      <p className="muted">
        This page ran into a problem. Reloading usually fixes it. If it keeps happening, let the IT team know what you
        were doing.
      </p>
      {detail && <pre className="error-page__detail">{detail}</pre>}
      <div className="error-page__actions">
        <button type="button" className="btn btn--primary" onClick={() => window.location.reload()}>
          Reload
        </button>
        <Link className="btn" to="/tickets">
          Go to tickets
        </Link>
      </div>
    </>
  )
}

/** Shown in place of the whole app when something outside a page fails. */
export function RouteErrorPage() {
  const detail = useErrorDetail()
  return (
    <main className="login">
      <div className="login__card" role="alert">
        <ErrorBody detail={detail} />
      </div>
    </main>
  )
}

/** Shown inside the app's frame when one page fails, so the header and navigation still work. */
export function PageErrorPane() {
  const detail = useErrorDetail()
  return (
    <main className="error-page">
      <div role="alert">
        <ErrorBody detail={detail} />
      </div>
    </main>
  )
}
