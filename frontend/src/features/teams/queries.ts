import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/endpoints'
import type { Team } from '../../api/types'
import { ticketKeys } from '../tickets/queries'

export const teamKeys = {
  all: ['teams'] as const,
}

/** Every team, with its lead, members and open-ticket count. Agents and admins only. */
export function useTeams(enabled = true) {
  return useQuery({
    queryKey: teamKeys.all,
    queryFn: api.teams,
    enabled,
    staleTime: 60_000,
  })
}

/**
 * Runs a team change and keeps the cache in step: the returned team replaces the old copy, and
 * ticket queries refresh because a team's name shows on its tickets.
 */
export function useTeamMutation<TVariables>(mutate: (variables: TVariables) => Promise<Team | void>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: mutate,
    onSuccess: (team) => {
      if (team) {
        queryClient.setQueryData<Team[]>(teamKeys.all, (teams) => {
          if (!teams) return teams
          const exists = teams.some((existing) => existing.id === team.id)
          return exists
            ? teams.map((existing) => (existing.id === team.id ? team : existing))
            : [...teams, team]
        })
      }
    },
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: teamKeys.all })
      void queryClient.invalidateQueries({ queryKey: ticketKeys.all })
    },
  })
}
