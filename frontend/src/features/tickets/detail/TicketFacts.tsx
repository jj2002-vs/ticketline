import { useId } from 'react'
import { api } from '../../../api/endpoints'
import { LEVELS, type Impact, type TicketDetail, type Urgency } from '../../../api/types'
import { useAgents, useCategories } from '../queries'
import type { TicketChange } from './useTicketChange'

/** The ticket's details as a grid. Agents can change assignee, category, impact and urgency in place. */
export function TicketFacts({ ticket, isAgent, change }: { ticket: TicketDetail; isAgent: boolean; change: TicketChange }) {
  const editable = isAgent && ticket.status !== 'Closed'

  return (
    <dl className="meta-grid">
      <Fact label="Requester" value={ticket.requester.displayName} />
      <Fact label="Department" value={ticket.department ?? 'Not given'} />
      <Fact label="Location" value={ticket.location ?? 'Not given'} />
      {editable ? <CategorySelect ticket={ticket} change={change} /> : <Fact label="Category" value={ticket.category.name} />}
      {editable ? (
        <LevelSelect label="Impact" value={ticket.impact} disabled={change.busy} onChange={(impact) => void change.run(() => api.updateTicket(ticket.id, { version: ticket.version, impact }))} />
      ) : (
        <Fact label="Impact" value={ticket.impact} />
      )}
      {editable ? (
        <LevelSelect label="Urgency" value={ticket.urgency} disabled={change.busy} onChange={(urgency) => void change.run(() => api.updateTicket(ticket.id, { version: ticket.version, urgency }))} />
      ) : (
        <Fact label="Urgency" value={ticket.urgency} />
      )}
      <Fact label="Affected device" value={ticket.affectedDevice ?? 'None'} />
      {editable ? <AssigneeSelect ticket={ticket} change={change} /> : <Fact label="Assignee" value={ticket.assignee?.displayName ?? 'Unassigned'} />}
    </dl>
  )
}

function Fact({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{value}</dd>
    </div>
  )
}

function LevelSelect<T extends Impact | Urgency>({ label, value, disabled, onChange }: { label: string; value: T; disabled: boolean; onChange: (value: T) => void }) {
  const id = useId()
  return (
    <div>
      <dt>
        <label htmlFor={id}>{label}</label>
      </dt>
      <dd>
        <select id={id} className="select select--inline" value={value} disabled={disabled} onChange={(event) => onChange(event.target.value as T)}>
          {LEVELS.map((level) => (
            <option key={level} value={level}>
              {level}
            </option>
          ))}
        </select>
      </dd>
    </div>
  )
}

function CategorySelect({ ticket, change }: { ticket: TicketDetail; change: TicketChange }) {
  const id = useId()
  const categories = useCategories().data ?? []
  // Keep the current category selectable even before the list loads (or if it has been retired).
  const options = categories.some((category) => category.id === ticket.category.id) ? categories : [ticket.category, ...categories]

  return (
    <div>
      <dt>
        <label htmlFor={id}>Category</label>
      </dt>
      <dd>
        <select
          id={id}
          className="select select--inline"
          value={ticket.category.id}
          disabled={change.busy}
          onChange={(event) => {
            // Read the value now: React resets a controlled select before the request runs.
            const categoryId = Number(event.target.value)
            void change.run(() => api.updateTicket(ticket.id, { version: ticket.version, categoryId }))
          }}
        >
          {options.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
        </select>
      </dd>
    </div>
  )
}

function AssigneeSelect({ ticket, change }: { ticket: TicketDetail; change: TicketChange }) {
  const id = useId()
  const agents = useAgents(true).data ?? []
  const current = ticket.assignee
  const options = current && !agents.some((agent) => agent.id === current.id) ? [current, ...agents] : agents

  return (
    <div>
      <dt>
        <label htmlFor={id}>Assignee</label>
      </dt>
      <dd>
        <select
          id={id}
          className="select select--inline"
          value={current?.id ?? ''}
          disabled={change.busy}
          onChange={(event) => {
            // Read the value now: React resets a controlled select before the request runs.
            const assigneeId = event.target.value || null
            void change.run(() => api.assignTicket(ticket.id, ticket.version, assigneeId))
          }}
        >
          <option value="">Unassigned</option>
          {options.map((agent) => (
            <option key={agent.id} value={agent.id}>
              {agent.displayName}
            </option>
          ))}
        </select>
      </dd>
    </div>
  )
}
