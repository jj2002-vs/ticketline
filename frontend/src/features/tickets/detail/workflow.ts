import type { TicketStatus } from '../../../api/types'

/**
 * The status moves the UI offers, mirroring TicketWorkflow.cs on the API
 * (which still checks every move).
 */
export interface StatusAction {
  id: string
  label: string
  to: TicketStatus
  /** Needs a resolution note, asked for in a dialog. */
  needsNote: boolean
  /** Asks "are you sure?" before going ahead (used for anything that can't be undone). */
  confirm: boolean
  variant: 'primary' | 'default' | 'danger'
}

const markOpen: StatusAction = { id: 'open', label: 'Mark as Open', to: 'Open', needsNote: false, confirm: false, variant: 'default' }
const setPending: StatusAction = { id: 'pending', label: 'Set Pending', to: 'Pending', needsNote: false, confirm: false, variant: 'default' }
const backToOpen: StatusAction = { id: 'open', label: 'Back to Open', to: 'Open', needsNote: false, confirm: false, variant: 'default' }
const closeWithNote: StatusAction = { id: 'close-note', label: 'Close without resolving…', to: 'Closed', needsNote: true, confirm: false, variant: 'danger' }
const resolve: StatusAction = { id: 'resolve', label: 'Resolve…', to: 'Resolved', needsNote: true, confirm: false, variant: 'primary' }
const reopen: StatusAction = { id: 'reopen', label: 'Reopen', to: 'Open', needsNote: false, confirm: false, variant: 'default' }
// Closed is final (no more replies or changes), so closing always asks first.
const closeResolved: StatusAction = { id: 'close', label: 'Close ticket', to: 'Closed', needsNote: false, confirm: true, variant: 'primary' }

/** Agents and admins: any move the workflow allows. Resolving, or closing without resolving, needs a note. */
export function agentActions(status: TicketStatus): StatusAction[] {
  switch (status) {
    case 'New':
      return [markOpen, setPending, closeWithNote, resolve]
    case 'Open':
      return [setPending, closeWithNote, resolve]
    case 'Pending':
      return [backToOpen, closeWithNote, resolve]
    case 'Resolved':
      return [reopen, closeResolved]
    case 'Closed':
      return []
  }
}

/** Staff (the requester): confirm or reject a fix, or withdraw the ticket. */
export function staffActions(status: TicketStatus): StatusAction[] {
  switch (status) {
    case 'Resolved':
      return [
        { id: 'reopen', label: 'Still broken, reopen', to: 'Open', needsNote: false, confirm: false, variant: 'default' },
        { id: 'close', label: "It's fixed, close it", to: 'Closed', needsNote: false, confirm: true, variant: 'primary' },
      ]
    case 'New':
    case 'Open':
    case 'Pending':
      return [{ id: 'withdraw', label: 'Withdraw ticket', to: 'Closed', needsNote: false, confirm: true, variant: 'danger' }]
    case 'Closed':
      return []
  }
}

/** Replies can set the ticket to Pending (waiting on the requester) only where the workflow allows it. */
export function canSetPendingAfterReply(status: TicketStatus): boolean {
  return status === 'New' || status === 'Open'
}
