import type { Priority, TicketStatus } from '../api/types'
import { PRIORITY_CODE, initials, priorityLabel } from './labels'

/** Small "P1" chip; with `full`, "P1 Critical". */
export function PriorityBadge({ priority, full = false }: { priority: Priority; full?: boolean }) {
  return (
    <span className={`priority priority--${PRIORITY_CODE[priority].toLowerCase()}`} title={priorityLabel(priority)}>
      {full ? priorityLabel(priority) : PRIORITY_CODE[priority]}
    </span>
  )
}

export function StatusPill({ status }: { status: TicketStatus }) {
  return <span className={`status status--${status.toLowerCase()}`}>{status}</span>
}

export function Avatar({ name, support = false }: { name: string; support?: boolean }) {
  return (
    <span className={support ? 'avatar avatar--support' : 'avatar'} aria-hidden="true">
      {initials(name)}
    </span>
  )
}

export function Logo() {
  return (
    <span className="logo">
      <svg width="24" height="24" viewBox="0 0 32 32" aria-hidden="true">
        <path
          fill="currentColor"
          d="M4 9a3 3 0 0 1 3-3h18a3 3 0 0 1 3 3v3a4 4 0 0 0 0 8v3a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3v-3a4 4 0 0 0 0-8z"
        />
        <path stroke="var(--bg)" strokeWidth="2" strokeDasharray="2 2" d="M21 8v16" />
      </svg>
      Ticketline
    </span>
  )
}
