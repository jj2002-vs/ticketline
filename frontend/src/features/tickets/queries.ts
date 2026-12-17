import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { api } from '../../api/endpoints'
import type { TicketListQuery } from '../../api/types'

/** Everything ticket-related lives under ['tickets'], so one invalidation refreshes lists, counts, detail and comments. */
export const ticketKeys = {
  all: ['tickets'] as const,
  list: (query: TicketListQuery) => ['tickets', 'list', query] as const,
  detail: (id: number) => ['tickets', 'detail', id] as const,
  comments: (id: number) => ['tickets', 'comments', id] as const,
}

/** True when two list queries ask for the same tickets and differ only in order or page. */
export function sameListing(a: TicketListQuery, b: TicketListQuery): boolean {
  const pick = (query: TicketListQuery) =>
    JSON.stringify([
      query.status,
      query.priority,
      query.categoryId,
      query.assignee,
      query.teamId,
      query.sla,
      query.search,
    ])
  return pick(a) === pick(b)
}

export function useTicketList(query: TicketListQuery) {
  return useQuery({
    queryKey: ticketKeys.list(query),
    queryFn: () => api.listTickets(query),
    // While the next page or sort order loads, keep showing the current rows. A different view or
    // search shows a loading state instead, so old rows never sit under the new heading.
    placeholderData: (previousData, previousQuery) => {
      const previous = previousQuery?.queryKey[2] as TicketListQuery | undefined
      return previous && sameListing(previous, query) ? previousData : undefined
    },
  })
}

/**
 * Just the number of tickets a view holds (asks for one item and reads totalCount).
 *
 * The nav shows a dozen of these. They start just after the first render, once the screen's own requests
 * (the list, a ticket) are already on their way, and at low priority, so they don't hold those up: browsers
 * send only six requests at a time to one server over HTTP/1.1. Counts already loaded show straight away.
 */
export function useTicketCount(query: TicketListQuery) {
  const [started, setStarted] = useState(false)
  useEffect(() => {
    const timer = setTimeout(() => setStarted(true), 0)
    return () => clearTimeout(timer)
  }, [])

  const result = useQuery({
    queryKey: ticketKeys.list({ ...query, pageSize: 1 }),
    queryFn: () => api.listTickets({ ...query, pageSize: 1 }, { priority: 'low' }),
    enabled: started,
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
