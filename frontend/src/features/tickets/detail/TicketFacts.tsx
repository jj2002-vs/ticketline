import { useId } from 'react'
import { api } from '../../../api/endpoints'
import { useDeferredSave } from '../../../components/useDeferredSave'
import { LEVELS, type Impact, type TicketDetail, type Urgency } from '../../../api/types'
import { useTeams } from '../../teams/queries'
import { useAgents, useCategories } from '../queries'
import { EditFact } from './EditDetails'
import type { EditDetailsState } from './useEditDetails'
import type { TicketChange } from './useTicketChange'

/**
 * The ticket's details as a grid. Agents can change team, assignee, category, impact and urgency in place,
 * and location and affected device while "Edit details" is open (`edit`).
 */
export function TicketFacts({
  ticket,
  isAgent,
  change,
  edit = null,
}: {
  ticket: TicketDetail
  isAgent: boolean
  change: TicketChange
  edit?: EditDetailsState | null
}) {
  const editable = isAgent && ticket.status !== 'Closed'

  return (
    <dl className="meta-grid">
      <Fact label="Requester" value={ticket.requester.displayName} />
      <Fact label="Department" value={ticket.department ?? 'Not given'} />
      {edit ? <EditFact state={edit} field="location" label="Location" /> : <Fact label="Location" value={ticket.location ?? 'Not given'} />}
      {editable ? <CategorySelect ticket={ticket} change={change} /> : <Fact label="Category" value={ticket.category.name} />}
      {editable ? (
        <LevelSelect
          label="Impact"
          value={ticket.impact}
          busy={change.busy}
          save={(impact) => change.run(() => api.updateTicket(ticket.id, { version: ticket.version, impact }))}
        />
      ) : (
        <Fact label="Impact" value={ticket.impact} />
      )}
      {editable ? (
        <LevelSelect
          label="Urgency"
          value={ticket.urgency}
          busy={change.busy}
          save={(urgency) => change.run(() => api.updateTicket(ticket.id, { version: ticket.version, urgency }))}
        />
      ) : (
        <Fact label="Urgency" value={ticket.urgency} />
      )}
      {edit ? (
        <EditFact state={edit} field="affectedDevice" label="Affected device" />
      ) : (
        <Fact label="Affected device" value={ticket.affectedDevice ?? 'None'} />
      )}
      {editable ? <TeamSelect ticket={ticket} change={change} /> : <Fact label="Team" value={ticket.team?.name ?? 'No team'} />}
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

function LevelSelect<T extends Impact | Urgency>({
  label,
  value,
  busy,
  save,
}: {
  label: string
  value: T
  busy: boolean
  save: (value: T) => Promise<unknown>
}) {
  const id = useId()
  const deferred = useDeferredSave(value, save, busy)
  return (
    <div>
      <dt>
        <label htmlFor={id}>{label}</label>
      </dt>
      <dd>
        <select
          id={id}
          className="select select--inline"
          value={deferred.value}
          aria-busy={deferred.pending || busy}
          onChange={(event) => deferred.choose(event.target.value as T)}
        >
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
  const deferred = useDeferredSave(
    ticket.category.id,
    (categoryId) => change.run(() => api.updateTicket(ticket.id, { version: ticket.version, categoryId })),
    change.busy,
  )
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
          value={deferred.value}
          aria-busy={deferred.pending || change.busy}
          onChange={(event) => deferred.choose(Number(event.target.value))}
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

/**
 * Moves the ticket to another team. The server clears the assignee if they aren't in the new team,
 * so the refreshed ticket may come back unassigned. 0 stands for "no team" (only shown if it has none).
 */
function TeamSelect({ ticket, change }: { ticket: TicketDetail; change: TicketChange }) {
  const id = useId()
  const teams = useTeams(true).data ?? []
  const current = ticket.team
  const deferred = useDeferredSave(
    current?.id ?? 0,
    (teamId) => change.run(() => api.updateTicket(ticket.id, { version: ticket.version, teamId })),
    change.busy,
  )
  // Only active teams take new work, but the ticket's own team stays selectable even if it has been retired.
  const active = teams.filter((team) => team.isActive || team.id === current?.id)
  const options = current && !active.some((team) => team.id === current.id) ? [current, ...active] : active

  return (
    <div>
      <dt>
        <label htmlFor={id}>Team</label>
      </dt>
      <dd>
        <select
          id={id}
          className="select select--inline"
          value={deferred.value}
          aria-busy={deferred.pending || change.busy}
          onChange={(event) => deferred.choose(Number(event.target.value))}
        >
          {!current && (
            <option value={0} disabled>
              No team
            </option>
          )}
          {options.map((team) => (
            <option key={team.id} value={team.id}>
              {team.name}
            </option>
          ))}
        </select>
      </dd>
    </div>
  )
}

/** "" stands for Unassigned in the select. */
function AssigneeSelect({ ticket, change }: { ticket: TicketDetail; change: TicketChange }) {
  const id = useId()
  const agents = useAgents(true).data ?? []
  const current = ticket.assignee
  const deferred = useDeferredSave(
    current?.id ?? '',
    (assigneeId) => change.run(() => api.assignTicket(ticket.id, ticket.version, assigneeId || null)),
    change.busy,
  )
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
          value={deferred.value}
          aria-busy={deferred.pending || change.busy}
          onChange={(event) => deferred.choose(event.target.value)}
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
