import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ApiError, messageFor } from '../../../api/client'
import type { TicketDetail } from '../../../api/types'
import { ticketKeys, useRefreshTickets } from '../queries'

export interface TicketChangeHandlers {
  /** Someone else saved the ticket first (409): it's being reloaded. */
  onConflict: () => void
  /** Any other failure, unless the caller shows it itself (see RunOptions.showErrorsHere). */
  onError: (message: string) => void
  onSuccess?: () => void
}

export interface RunOptions {
  /**
   * The caller shows non-conflict errors itself (e.g. inside a dialog, where a page banner
   * behind the modal can't be seen), so don't send them to onError.
   */
  showErrorsHere?: boolean
}

export type ChangeResult = { ok: true } | { ok: false; conflict: boolean; message: string }

interface Variables {
  perform: () => Promise<TicketDetail>
  options: RunOptions
}

/** What a failed ticket change says when the server didn't explain. */
const FAILED_MESSAGE = 'Something went wrong. Try again.'

/**
 * Runs one change to a ticket (assign, edit, status). On success the new ticket replaces the
 * cached one and lists/counts refresh; on 409 the latest version is fetched instead.
 */
export function useTicketChange(ticketId: number, handlers: TicketChangeHandlers) {
  const queryClient = useQueryClient()
  const refresh = useRefreshTickets()

  const mutation = useMutation({
    mutationFn: ({ perform }: Variables) => perform(),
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
    onError: (error, { options }) => {
      if (error instanceof ApiError && error.status === 409) {
        handlers.onConflict()
        void refresh()
        return
      }
      if (!options.showErrorsHere) handlers.onError(messageFor(error, FAILED_MESSAGE))
    },
  })

  return {
    /** Never throws: resolves to what happened, so callers can react (close a dialog, show an error in place). */
    run: (perform: () => Promise<TicketDetail>, options: RunOptions = {}): Promise<ChangeResult> =>
      mutation.mutateAsync({ perform, options }).then(
        (): ChangeResult => ({ ok: true }),
        (error: unknown): ChangeResult => ({
          ok: false,
          conflict: error instanceof ApiError && error.status === 409,
          message: messageFor(error, FAILED_MESSAGE),
        }),
      ),
    busy: mutation.isPending,
  }
}

export type TicketChange = ReturnType<typeof useTicketChange>
