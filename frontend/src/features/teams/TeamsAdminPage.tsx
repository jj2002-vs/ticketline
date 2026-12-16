import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { ApiError } from '../../api/client'
import { api } from '../../api/endpoints'
import type { CreateTeamInput, PersonRef, Team, TeamMember, UpdateTeamInput } from '../../api/types'
import { useDeferredSave } from '../../components/useDeferredSave'
import { describeCalendar } from '../settings/format'
import { useCalendars } from '../settings/queries'
import { DEFAULT_CALENDAR_ID } from '../settings/shared'
import { ConfirmDialog } from '../tickets/detail/ConfirmDialog'
import { timeAgo } from '../tickets/detail/format'
import { useAgents } from '../tickets/queries'
import { useTeamMutation, useTeams } from './queries'
import './teams.css'

/** Longest team name the API accepts. */
export const TEAM_NAME_MAX = 80

const OFFLINE = "Couldn't reach Ticketline. Check your connection and try again."

function messageFor(error: unknown): string {
  return error instanceof ApiError ? error.summary : OFFLINE
}

/** Admin screen: add teams, rename them, switch them on or off, and manage who is in them. */
export function TeamsAdminPage() {
  const teams = useTeams()
  const agents = useAgents(true).data ?? []
  const heading = useRef<HTMLHeadingElement>(null)

  // Arriving from the header link, screen readers start at the page's heading.
  useEffect(() => {
    heading.current?.focus()
  }, [])

  return (
    <main className="admin" aria-labelledby="admin-teams-heading">
      <title>Teams · Ticketline</title>
      <div className="admin__inner">
        <header className="admin__header">
          <h1 id="admin-teams-heading" className="admin__heading" tabIndex={-1} ref={heading}>
            Teams
          </h1>
          <p className="muted">
            Each team works its own queue. Inactive teams are hidden from agents' queues and can't be given new tickets.
          </p>
        </header>

        <CreateTeamForm />

        {teams.isPending ? (
          <p className="muted" role="status">
            Loading teams…
          </p>
        ) : teams.isError ? (
          <p className="error-banner" role="alert">
            Couldn't load teams.{' '}
            <button type="button" className="btn btn--ghost btn--small" onClick={() => void teams.refetch()}>
              Try again
            </button>
          </p>
        ) : teams.data.length === 0 ? (
          <p className="muted">No teams yet. Add the first one above.</p>
        ) : (
          <ul className="team-cards" aria-label="Teams">
            {teams.data.map((team) => (
              <li key={team.id}>
                <TeamCard team={team} agents={agents} />
              </li>
            ))}
          </ul>
        )}
      </div>
    </main>
  )
}

function CreateTeamForm() {
  const id = useId()
  const [name, setName] = useState('')
  const [calendarId, setCalendarId] = useState(DEFAULT_CALENDAR_ID)
  const [error, setError] = useState<string | null>(null)
  const create = useTeamMutation((input: CreateTeamInput) => api.createTeam(input))
  const calendars = useCalendars().data
  const chosen = calendars?.find((calendar) => calendar.id === calendarId)

  function submit(event: FormEvent) {
    event.preventDefault()
    const trimmed = name.trim()
    if (!trimmed) {
      setError('Give the team a name.')
      return
    }
    setError(null)
    create.mutate(
      { name: trimmed, calendarId },
      {
        onSuccess: () => setName(''),
        onError: (failure) => setError(messageFor(failure)),
      },
    )
  }

  return (
    <form className="team-create" onSubmit={submit} noValidate aria-labelledby={`${id}-title`}>
      <h2 id={`${id}-title`} className="team-create__title">
        Add a team
      </h2>
      <div className="team-create__row">
        <div className="field">
          <label className="field__label" htmlFor={`${id}-name`}>
            Team name
          </label>
          <input
            id={`${id}-name`}
            className="input"
            value={name}
            maxLength={TEAM_NAME_MAX}
            autoComplete="off"
            aria-invalid={error ? true : undefined}
            aria-describedby={error ? `${id}-error` : `${id}-hint`}
            onChange={(event) => setName(event.target.value)}
          />
        </div>
        <div className="field team-create__calendar">
          <label className="field__label" htmlFor={`${id}-calendar`}>
            Working hours
          </label>
          {/* Until the list loads (or if it can't), the default working hours are the one choice. */}
          <select
            id={`${id}-calendar`}
            className="select"
            value={calendarId}
            aria-describedby={`${id}-hint`}
            onChange={(event) => setCalendarId(Number(event.target.value))}
          >
            {calendars && calendars.length > 0 ? (
              calendars.map((calendar) => (
                <option key={calendar.id} value={calendar.id}>
                  {calendar.name}
                </option>
              ))
            ) : (
              <option value={DEFAULT_CALENDAR_ID}>UK – England &amp; Wales</option>
            )}
          </select>
        </div>
        <button type="submit" className="btn btn--primary" disabled={create.isPending}>
          {create.isPending ? 'Adding…' : 'Add team'}
        </button>
      </div>
      {error && (
        <p id={`${id}-error`} className="field__error" role="alert">
          {error}
        </p>
      )}
      <p id={`${id}-hint`} className="field__hint">
        {chosen
          ? `Working hours: ${describeCalendar(chosen)}.`
          : 'New teams work UK office hours (England & Wales, Mon–Fri 09:00–17:00).'}
      </p>
    </form>
  )
}

function TeamCard({ team, agents }: { team: Team; agents: PersonRef[] }) {
  const id = useId()
  const [error, setError] = useState<string | null>(null)
  const update = useTeamMutation((input: UpdateTeamInput) => api.updateTeam(team.id, input))
  const add = useTeamMutation((userId: string) => api.addTeamMember(team.id, userId))

  // Removing someone is confirmed first. `removing` keeps the dialog mounted while it animates closed.
  const remove = useTeamMutation((userId: string) => api.removeTeamMember(team.id, userId))
  const [removing, setRemoving] = useState<TeamMember | null>(null)
  const [removeOpen, setRemoveOpen] = useState(false)
  const [removeError, setRemoveError] = useState<string | null>(null)

  async function save(input: UpdateTeamInput): Promise<boolean> {
    setError(null)
    try {
      await update.mutateAsync(input)
      return true
    } catch (failure) {
      setError(messageFor(failure))
      return false
    }
  }

  function confirmRemove() {
    if (!removing) return
    setRemoveError(null)
    remove.mutate(removing.id, {
      onSuccess: () => setRemoveOpen(false),
      onError: (failure) => setRemoveError(messageFor(failure)),
    })
  }

  const openTickets = team.openTickets === 1 ? '1 open ticket' : `${team.openTickets} open tickets`
  // Former members stay on the team (inactive) so their history is kept; they can be added back.
  const members = team.members.filter((member) => member.isActive)
  const former = team.members.filter((member) => !member.isActive)

  return (
    <section
      className={team.isActive ? 'team-card' : 'team-card team-card--inactive'}
      aria-labelledby={`${id}-name`}
    >
      <TeamName team={team} headingId={`${id}-name`} save={save} busy={update.isPending} />

      <div className="team-card__summary">
        <Link to={{ pathname: '/tickets', search: `?view=team-${team.id}` }}>{openTickets}</Link>
        <span className="muted small team-card__calendar">Working hours: {team.calendar.name}</span>
        <button
          type="button"
          className="btn btn--small"
          disabled={update.isPending}
          onClick={() => void save({ isActive: !team.isActive })}
        >
          {team.isActive ? 'Make inactive' : 'Make active'}
        </button>
      </div>

      {error && (
        <p className="error-banner team-card__error" role="alert">
          {error}
        </p>
      )}

      <LeadSelect team={team} save={save} busy={update.isPending} />

      <div className="team-card__members">
        <h3 className="team-card__subheading" id={`${id}-members`}>
          Members
        </h3>
        {members.length === 0 ? (
          <p className="muted small">Nobody is in this team yet.</p>
        ) : (
          <ul className="team-members" aria-labelledby={`${id}-members`}>
            {members.map((member) => (
              <li key={member.id} className="team-member">
                <span className="team-member__name">{member.displayName}</span>
                {team.lead?.id === member.id && <span className="team-tag">Lead</span>}
                <span className="muted small team-member__last">
                  {member.lastAssignedAt ? `Last given a ticket ${timeAgo(member.lastAssignedAt)}` : 'No tickets given yet'}
                </span>
                <button
                  type="button"
                  className="btn btn--ghost btn--small team-member__remove"
                  aria-label={`Remove ${member.displayName} from ${team.name}`}
                  onClick={() => {
                    setRemoveError(null)
                    setRemoving(member)
                    setRemoveOpen(true)
                  }}
                >
                  Remove
                </button>
              </li>
            ))}
          </ul>
        )}
        {former.length > 0 && (
          <>
            <h4 className="team-card__minor-heading" id={`${id}-former`}>
              Former members
            </h4>
            <ul className="team-members team-members--former" aria-labelledby={`${id}-former`}>
              {former.map((member) => (
                <li key={member.id} className="team-member">
                  <span className="team-member__name">{member.displayName}</span>
                  <button
                    type="button"
                    className="btn btn--ghost btn--small team-member__action"
                    aria-label={`Add ${member.displayName} back to ${team.name}`}
                    disabled={add.isPending}
                    onClick={() => {
                      setError(null)
                      add.mutate(member.id, { onError: (failure) => setError(messageFor(failure)) })
                    }}
                  >
                    Add back
                  </button>
                </li>
              ))}
            </ul>
          </>
        )}
        <AddMemberForm team={team} agents={agents} add={add} onError={setError} />
      </div>

      {removing && (
        <ConfirmDialog
          open={removeOpen}
          title={`Remove ${removing.displayName} from ${team.name}?`}
          message="They won't be given this team's new tickets any more. Tickets they already have stay with them."
          confirmLabel="Remove from team"
          danger
          busy={remove.isPending}
          error={removeError}
          onConfirm={confirmRemove}
          onClosed={() => {
            setRemoveOpen(false)
            setRemoving(null)
          }}
          fallbackFocusId={`${id}-name`}
        />
      )}
    </section>
  )
}

/** The team's name as a heading, with an inline form to rename it. */
function TeamName({
  team,
  headingId,
  save,
  busy,
}: {
  team: Team
  headingId: string
  save: (input: UpdateTeamInput) => Promise<boolean>
  busy: boolean
}) {
  const inputId = useId()
  const [draft, setDraft] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const input = useRef<HTMLInputElement>(null)
  const renameButton = useRef<HTMLButtonElement>(null)
  const editing = draft !== null

  useEffect(() => {
    if (editing) input.current?.focus()
  }, [editing])

  function close() {
    setDraft(null)
    setError(null)
    // The Rename button comes back in place of the form; keep keyboard focus there.
    setTimeout(() => renameButton.current?.focus(), 0)
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    const name = (draft ?? '').trim()
    if (!name) {
      setError('Give the team a name.')
      return
    }
    if (name === team.name) {
      close()
      return
    }
    setError(null)
    if (await save({ name })) close()
  }

  if (!editing) {
    return (
      <div className="team-card__header">
        <h2 id={headingId} className="team-card__name" tabIndex={-1}>
          {team.name}
        </h2>
        {!team.isActive && <span className="team-tag team-tag--muted">Inactive</span>}
        <button
          ref={renameButton}
          type="button"
          className="btn btn--ghost btn--small team-card__rename"
          aria-label={`Rename ${team.name}`}
          onClick={() => setDraft(team.name)}
        >
          Rename
        </button>
      </div>
    )
  }

  return (
    <form className="team-rename" onSubmit={(event) => void submit(event)} noValidate>
      <h2 id={headingId} className="visually-hidden" tabIndex={-1}>
        {team.name}
      </h2>
      <div className="team-rename__row">
        <label className="visually-hidden" htmlFor={inputId}>
          New name for {team.name}
        </label>
        <input
          ref={input}
          id={inputId}
          className="input"
          value={draft}
          maxLength={TEAM_NAME_MAX}
          autoComplete="off"
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${inputId}-error` : undefined}
          onChange={(event) => setDraft(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === 'Escape') {
              event.preventDefault()
              close()
            }
          }}
        />
        <button type="submit" className="btn btn--primary btn--small" disabled={busy}>
          {busy ? 'Saving…' : 'Save'}
        </button>
        <button type="button" className="btn btn--ghost btn--small" onClick={close}>
          Cancel
        </button>
      </div>
      {error && (
        <p id={`${inputId}-error`} className="field__error" role="alert">
          {error}
        </p>
      )}
    </form>
  )
}

/**
 * Picks the team lead from its active members, or "No lead". Saves shortly after the last change, like the
 * ticket selects. "" stands for no lead, which is sent as clearLead.
 */
function LeadSelect({
  team,
  save,
  busy,
}: {
  team: Team
  save: (input: UpdateTeamInput) => Promise<boolean>
  busy: boolean
}) {
  const id = useId()
  const current = team.lead?.id ?? ''
  const deferred = useDeferredSave(current, (leadId) => save(leadId ? { leadId } : { clearLead: true }), busy)
  const candidates = team.members.filter((member) => member.isActive)
  // A lead who has since left the team still shows until someone picks another.
  const options: PersonRef[] =
    team.lead && !candidates.some((member) => member.id === team.lead?.id) ? [team.lead, ...candidates] : candidates

  return (
    <div className="field team-card__lead">
      <label className="field__label" htmlFor={id}>
        Team lead
      </label>
      <select
        id={id}
        className="select"
        value={deferred.value}
        aria-busy={deferred.pending || busy}
        disabled={options.length === 0}
        aria-describedby={`${id}-hint`}
        onChange={(event) => deferred.choose(event.target.value)}
      >
        <option value="">{options.length === 0 ? 'Add a member first' : 'No lead'}</option>
        {options.map((member) => (
          <option key={member.id} value={member.id}>
            {member.displayName}
          </option>
        ))}
      </select>
      <p id={`${id}-hint`} className="field__hint">
        The lead hears about this team's missed targets.
      </p>
    </div>
  )
}

function AddMemberForm({
  team,
  agents,
  add,
  onError,
}: {
  team: Team
  agents: PersonRef[]
  add: ReturnType<typeof useTeamMutation<string>>
  onError: (message: string | null) => void
}) {
  const id = useId()
  const [userId, setUserId] = useState('')
  // Former members are offered "Add back" in their own list instead.
  const available = agents.filter((agent) => !team.members.some((member) => member.id === agent.id))

  function submit(event: FormEvent) {
    event.preventDefault()
    if (!userId) return
    onError(null)
    add.mutate(userId, {
      onSuccess: () => setUserId(''),
      onError: (failure) => onError(messageFor(failure)),
    })
  }

  if (available.length === 0) {
    return <p className="muted small">Every agent is already in this team.</p>
  }

  return (
    <form className="team-add" onSubmit={submit}>
      <label className="visually-hidden" htmlFor={id}>
        Agent to add to {team.name}
      </label>
      <select id={id} className="select" value={userId} onChange={(event) => setUserId(event.target.value)}>
        <option value="">Choose an agent…</option>
        {available.map((agent) => (
          <option key={agent.id} value={agent.id}>
            {agent.displayName}
          </option>
        ))}
      </select>
      <button type="submit" className="btn btn--small" disabled={!userId || add.isPending}>
        {add.isPending ? 'Adding…' : 'Add to team'}
      </button>
    </form>
  )
}
