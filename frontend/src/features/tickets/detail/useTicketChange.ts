import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ApiError } from '../../../api/client'
import type { TicketDetail } from '../../../api/types'
import { ticketKeys, useRefreshTickets } from '../queries'

export interface TicketChangeHandlers {
  /** Someone else saved the ticket first (409): it's being reloaded. */
  onConflict: () => void
  onError: (message: string) => void
  onSuccess?: () => void
}

/**
 * Runs one change to a ticket (assign, edit, status). On success the new ticket replaces the
 * cached one and lists/counts refresh; on 409 the latest version is fetched instead.
 */
export function useTicketChange(ticketId: number, handlers: TicketChangeHandlers) {
  const queryClient = useQueryClient()
  const refresh = useRefreshTickets()

  const mutation = useMutation({
    mutationFn: (perform: () => Promise<TicketDetail>) => perform(),
    onSuccess: (ticket) => {
      // The API returned the saved ticket, so use it as is and refresh everything else
      // (lists, counts, comments) without refetching this ticket.
      queryClient.setQueryData(ticketKeys.detail(ticketId), ticket)
      handlers.onSuccess?.()
      void queryClient.invalidateQueries({
        queryKey: ticketKeys.all,
        predicate: (query) => !(query.queryKey[1] === 'detail' && query.queryKey[2] === ticketId),
      })
    },
    onError: (error) => {
      if (error instanceof ApiError && error.status === 409) {
        handlers.onConflict()
        void refresh()
        return
      }
      handlers.onError(error instanceof ApiError ? error.summary : 'Something went wrong. Try again.')
    },
  })

  return {
    /** Resolves true if the change was saved. */
    run: (perform: () => Promise<TicketDetail>) =>
      mutation.mutateAsync(perform).then(
        () => true,
        () => false,
      ),
    busy: mutation.isPending,
  }
}

export type TicketChange = ReturnType<typeof useTicketChange>
