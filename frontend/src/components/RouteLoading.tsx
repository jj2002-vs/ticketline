import { useEffect, useState } from 'react'

/** How long to wait before saying anything, so a quick load doesn't flash a message. */
const SHOW_AFTER_MS = 300

/**
 * Stands in for a screen whose code is still downloading. It takes the screen's place in the layout,
 * so nothing jumps when the screen arrives, and the polite status announces the wait only if it's noticeable.
 */
export function RouteLoading({ label, className }: { label: string; className?: string }) {
  const [showMessage, setShowMessage] = useState(false)

  useEffect(() => {
    const timer = setTimeout(() => setShowMessage(true), SHOW_AFTER_MS)
    return () => clearTimeout(timer)
  }, [])

  return (
    <main className={className ? `route-loading ${className}` : 'route-loading'} aria-busy="true">
      <p className="route-loading__message muted" role="status">
        {showMessage ? `${label}…` : ''}
      </p>
    </main>
  )
}
