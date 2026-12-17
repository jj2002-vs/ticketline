import { useId } from 'react'
import type { PersonRef, Team, UpdateTeamInput } from '../../api/types'
import { useDeferredSave } from '../../components/useDeferredSave'

/**
 * Picks the team lead from its active members, or "No lead". Saves shortly after the last change, like the
 * ticket selects. "" stands for no lead, which is sent as clearLead.
 */
export function LeadSelect({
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
