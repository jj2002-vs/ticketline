import { useId, useState, type FormEvent } from 'react'
import { messageFor } from '../../api/client'
import type { PersonRef, Team } from '../../api/types'
import type { useTeamMutation } from './queries'

/** Adds an agent who isn't in the team yet. */
export function AddMemberForm({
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
