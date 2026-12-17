import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/endpoints'
import type { Escalation } from '../../api/types'

export const escalationKeys = {
  all: ['escalations'] as const,
  unacknowledged: ['escalations', 'unacknowledged'] as const,
}

/**
 * A safety net: new escalations normally arrive over the live stream straight away, so the bell only
 * checks by itself every five minutes, in case the stream is down.
 */
export const ESCALATION_POLL_MS = 5 * 60_000

/** Missed or nearly-missed targets nobody has acknowledged yet. Refreshed by live events, every five minutes and on returning to the tab. */
export function useUnacknowledgedEscalations(enabled: boolean) {
  return useQuery({
    queryKey: escalationKeys.unacknowledged,
    queryFn: () => api.escalations({ unacknowledged: true }),
    enabled,
    refetchInterval: ESCALATION_POLL_MS,
    // Always look again on returning to the tab, however recently it last checked.
    staleTime: 0,
    refetchOnWindowFocus: true,
  })
}

/** Marks one as seen: it leaves the list straight away, then the list reloads from the server. */
export function useAcknowledgeEscalation() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (id: number) => api.acknowledgeEscalation(id),
    onSuccess: (_, id) => {
      queryClient.setQueryData<Escalation[]>(escalationKeys.unacknowledged, (items) =>
        items?.filter((item) => item.id !== id),
      )
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: escalationKeys.all }),
  })
}
