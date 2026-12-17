/** "Couldn't load teams. Try again": a failed load, with a button that tries again. */
export function LoadError({ what, onRetry }: { what: string; onRetry: () => void }) {
  return (
    <p className="error-banner" role="alert">
      Couldn't load {what}.{' '}
      <button type="button" className="btn btn--ghost btn--small" onClick={onRetry}>
        Try again
      </button>
    </p>
  )
}
