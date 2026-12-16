import { useState } from 'react'
import { api } from '../../../api/endpoints'
import type { TicketDetail } from '../../../api/types'
import { useAuth } from '../../../auth/useAuth'
import { ConfirmDialog } from './ConfirmDialog'
import { AUTO_CLOSE_DAYS, firstName } from './format'
import type { TicketChange } from './useTicketChange'
import { agentActions, staffActions, type StatusAction } from './workflow'

const BUTTON_CLASS: Record<StatusAction['variant'], string> = {
  primary: 'btn btn--primary',
  default: 'btn',
  danger: 'btn btn--ghost btn--danger-text',
}

/** The buttons in the ticket header: "Assign to me" for agents, then the workflow moves this person may make now. */
export function TicketActions({ ticket, isAgent, change }: { ticket: TicketDetail; isAgent: boolean; change: TicketChange }) {
  const { user } = useAuth()
  // The action being confirmed (kept while the dialog animates closed), and whether its dialog is open.
  const [asking, setAsking] = useState<StatusAction | null>(null)
  const [dialogOpen, setDialogOpen] = useState(false)
  const [dialogError, setDialogError] = useState<string | null>(null)

  const myId = user?.id
  const assignedToMe = myId !== undefined && ticket.assignee?.id === myId
  const actions = isAgent ? agentActions(ticket.status, { assignedToMe }) : staffActions(ticket.status)
  const canAssignToMe = isAgent && myId !== undefined && ticket.status !== 'Closed' && ticket.assignee?.id !== myId

  if (actions.length === 0 && !canAssignToMe) return null

  async function move(action: StatusAction, resolution?: string) {
    const inDialog = action.needsNote || action.confirm
    const result = await change.run(() => api.changeStatus(ticket.id, ticket.version, action.to, resolution), {
      showErrorsHere: inDialog,
    })
    if (!inDialog) return
    if (result.ok || result.conflict) {
      // Saved, or someone else got there first: the page shows the conflict notice and the latest ticket.
      setDialogOpen(false)
    } else {
      setDialogError(result.message)
    }
  }

  function start(action: StatusAction) {
    if (action.needsNote || action.confirm) {
      setDialogError(null)
      setAsking(action)
      setDialogOpen(true)
    } else {
      void move(action)
    }
  }

  return (
    <div className="detail__actions" role="group" aria-label="Ticket actions">
      {canAssignToMe && myId && (
        <button
          type="button"
          className="btn"
          disabled={change.busy}
          onClick={() => void change.run(() => api.assignTicket(ticket.id, ticket.version, myId))}
        >
          Assign to me
        </button>
      )}
      {actions.map((action) => (
        <button key={action.id} type="button" className={BUTTON_CLASS[action.variant]} disabled={change.busy} onClick={() => start(action)}>
          {action.label}
        </button>
      ))}

      {asking && (
        <ConfirmDialog
          {...dialogCopy(asking, ticket, isAgent)}
          open={dialogOpen}
          busy={change.busy}
          error={dialogError}
          danger={asking.variant === 'danger'}
          onConfirm={(note) => void move(asking, note)}
          onClosed={() => {
            setDialogOpen(false)
            setAsking(null)
            setDialogError(null)
          }}
        />
      )}
    </div>
  )
}

function dialogCopy(action: StatusAction, ticket: TicketDetail, isAgent: boolean) {
  const requester = firstName(ticket.requester.displayName)
  switch (action.id) {
    case 'resolve':
      return {
        title: `Resolve ${ticket.reference}`,
        message: `${requester} will see this note. The ticket closes by itself after ${AUTO_CLOSE_DAYS} days unless they reopen it.`,
        noteLabel: 'How was it fixed?',
        confirmLabel: 'Resolve ticket',
      }
    case 'close-note':
      return {
        title: `Close ${ticket.reference} without resolving`,
        message: "Use this for duplicates, requests withdrawn by phone, or anything that needs no fix. Closing is final: the ticket can't be reopened or replied to.",
        noteLabel: 'Why is it being closed?',
        confirmLabel: 'Close ticket',
      }
    case 'withdraw':
      return {
        title: 'Withdraw this ticket?',
        message: "Use this if the problem has gone away or you raised it by mistake. It closes straight away and can't be reopened.",
        confirmLabel: 'Withdraw ticket',
      }
    default:
      return isAgent
        ? {
            title: `Close ${ticket.reference}?`,
            message: `Closing is final: nobody can reply to it or reopen it. It would close by itself ${AUTO_CLOSE_DAYS} days after it was resolved.`,
            confirmLabel: 'Close ticket',
          }
        : {
            title: 'Close this ticket?',
            message: "Glad it's fixed. Closing is final, so you won't be able to reply to it again. If the problem comes back, raise a new ticket.",
            confirmLabel: 'Close ticket',
          }
  }
}
