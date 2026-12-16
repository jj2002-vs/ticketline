import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/endpoints'
import type { TicketListQuery } from '../../api/types'

/** Everything ticket-related lives under ['tickets'], so one invalidation refreshes lists, counts, detail and comments. */
export const ticketKeys = {
  all: ['tickets'] as const,
  list: (query: TicketListQuery) => ['tickets', 'list', query] as const,
  detail: (id: number) => ['tickets', 'detail', id] as const,
  comments: (id: number) => ['tickets', 'comments', id] as const,
}

export function useTicketList(query: TicketListQuery) {
  return useQuery({
    queryKey: ticketKeys.list(query),
    queryFn: () => api.listTickets(query),
    placeholderData: keepPreviousData,
  })
}

/** Just the number of tickets a view holds (asks for one item and reads totalCount). */
export function useTicketCount(query: TicketListQuery) {
  const result = useQuery({
    queryKey: ticketKeys.list({ ...query, pageSize: 1 }),
    queryFn: () => api.listTickets({ ...query, pageSize: 1 }),
  })
  return result.data?.totalCount
}

export function useTicket(id: number) {
  return useQuery({
    queryKey: ticketKeys.detail(id),
    queryFn: () => api.getTicket(id),
    enabled: Number.isInteger(id),
  })
}

export function useComments(ticketId: number) {
  return useQuery({
    queryKey: ticketKeys.comments(ticketId),
    queryFn: () => api.comments(ticketId),
    enabled: Number.isInteger(ticketId),
  })
}

export function useCategories() {
  return useQuery({ queryKey: ['categories'], queryFn: api.categories, staleTime: 5 * 60_000 })
}

/** People tickets can be assigned to. Only agents and admins may ask. */
export function useAgents(enabled: boolean) {
  return useQuery({ queryKey: ['agents'], queryFn: api.agents, staleTime: 5 * 60_000, enabled })
}

/** Call after any change to a ticket or its comments. */
export function useRefreshTickets() {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: ticketKeys.all })
}
