import { useId, useState } from 'react'
import { Link } from 'react-router'
import { messageFor } from '../../api/client'
import { api } from '../../api/endpoints'
import type { PersonRef, Team, TeamMember, UpdateTeamInput } from '../../api/types'
import { ConfirmDialog } from '../tickets/detail/ConfirmDialog'
import { timeAgo } from '../tickets/detail/format'
import { AddMemberForm } from './AddMemberForm'
import { LeadSelect } from './LeadSelect'
import { TeamName } from './TeamName'
import { useTeamMutation } from './queries'

/** One team: its name, queue link, working hours, lead and members. */
export function TeamCard({ team, agents }: { team: Team; agents: PersonRef[] }) {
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
