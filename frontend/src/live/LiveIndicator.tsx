import type { LiveStatus } from './liveEvents'
import './live.css'

const LABELS: Record<LiveStatus, string | null> = {
  off: null,
  connecting: null,
  live: 'Live',
  reconnecting: 'Reconnecting…',
}

/** A small "Live" / "Reconnecting…" marker in the header. Changes are announced politely. */
export function LiveIndicator({ status }: { status: LiveStatus }) {
  const label = LABELS[status]
  return (
    <span className={`live-indicator live-indicator--${status}`} role="status">
      {label && (
        <>
          <span className="live-indicator__dot" aria-hidden="true" />
          <span className="live-indicator__label">{label}</span>
        </>
      )}
    </span>
  )
}
