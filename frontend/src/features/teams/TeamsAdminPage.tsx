import { LoadError } from '../../components/LoadError'
import { AdminPage } from '../settings/AdminPage'
import { useAgents } from '../tickets/queries'
import { CreateTeamForm } from './CreateTeamForm'
import { TeamCard } from './TeamCard'
import { useTeams } from './queries'
import './teams.css'

/** Admin screen: add teams, rename them, switch them on or off, and manage who is in them. */
export function TeamsAdminPage() {
  const teams = useTeams()
  const agents = useAgents(true).data ?? []

  return (
    <AdminPage
      id="teams"
      title="Teams"
      intro="Each team works its own queue. Inactive teams are hidden from agents' queues and can't be given new tickets."
    >
      <CreateTeamForm />

      {teams.isPending ? (
        <p className="muted" role="status">
          Loading teams…
        </p>
      ) : teams.isError ? (
        <LoadError what="teams" onRetry={() => void teams.refetch()} />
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
    </AdminPage>
  )
}
