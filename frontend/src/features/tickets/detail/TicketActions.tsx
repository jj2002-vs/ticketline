import { useState } from 'react'
import { api } from '../../../api/endpoints'
import type { TicketDetail } from '../../../api/types'
import { ConfirmDialog } from './ConfirmDialog'
import type { TicketChange } from './useTicketChange'
import { agentActions, staffActions, type StatusAction } from './workflow'

const BUTTON_CLASS: Record<StatusAction['variant'], string> = {
  primary: 'btn btn--primary',
  default: 'btn',
  danger: 'btn btn--ghost btn--danger-text',
}

/** The status buttons in the ticket header: the workflow moves this person may make right now. */
export function TicketActions({ ticket, isAgent, change }: { ticket: TicketDetail; isAgent: boolean; change: TicketChange }) {
  const [asking, setAsking] = useState<StatusAction | null>(null)
  const actions = isAgent ? agentActions(ticket.status) : staffActions(ticket.status)

  if (actions.length === 0) return null

  async function move(action: StatusAction, resolution?: string) {
    const saved = await change.run(() => api.changeStatus(ticket.id, ticket.version, action.to, resolution))
    if (saved) setAsking(null)
  }

  function start(action: StatusAction) {
    if (action.needsNote || action.confirm) setAsking(action)
    else void move(action)
  }

  return (
    <div className="detail__actions" role="group" aria-label="Ticket actions">
      {actions.map((action) => (
        <button key={action.id} type="button" className={BUTTON_CLASS[action.variant]} disabled={change.busy} onClick={() => start(action)}>
          {action.label}
        </button>
      ))}

      {asking && (
        <ConfirmDialog
          {...dialogCopy(asking, ticket)}
          busy={change.busy}
          danger={asking.to === 'Closed' && asking.variant === 'danger'}
          onConfirm={(note) => void move(asking, note)}
          onCancel={() => setAsking(null)}
        />
      )}
    </div>
  )
}

function dialogCopy(action: StatusAction, ticket: TicketDetail) {
  if (action.to === 'Resolved') {
    return {
      title: `Resolve ${ticket.reference}`,
      message: `${ticket.requester.displayName} will see this note. The ticket closes by itself after 7 days unless they reopen it.`,
      noteLabel: 'How was it fixed?',
      confirmLabel: 'Resolve ticket',
    }
  }
  if (action.needsNote) {
    return {
      title: `Close ${ticket.reference} without resolving`,
      message: 'Use this for duplicates, requests that were withdrawn by phone, or anything that needs no fix.',
      noteLabel: 'Why is it being closed?',
      confirmLabel: 'Close ticket',
    }
  }
  return {
    title: 'Withdraw this ticket?',
    message: "Use this if the problem has gone away or you raised it by mistake. It closes straight away and can't be reopened.",
    confirmLabel: 'Withdraw ticket',
  }
}
