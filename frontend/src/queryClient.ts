import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query'
import { ApiError } from './api/client'
import { ME_KEY } from './auth/useAuth'

/** How long fetched data counts as fresh before a remount or returning to the tab refetches it. */
export const FRESH_FOR_MS = 15_000

/** Retry only network trouble and server errors, never 4xx answers, at most twice. */
export function shouldRetry(failureCount: number, error: unknown): boolean {
  return !(error instanceof ApiError && error.status < 500) && failureCount < 2
}

export function createQueryClient(): QueryClient {
  const client: QueryClient = new QueryClient({
    // A 401 from anything, a read or a change, means the session ended (expired or signed out
    // elsewhere): forget the user, and RequireAuth sends them to the sign-in page.
    queryCache: new QueryCache({ onError: (error) => forgetUserIfSignedOut(error) }),
    mutationCache: new MutationCache({ onError: (error) => forgetUserIfSignedOut(error) }),
    defaultOptions: {
      queries: {
        retry: shouldRetry,
        // Data fetched in the last 15 seconds counts as fresh, so returning to the tab or reopening a view straight
        // away doesn't refetch every list, count and ticket on screen at once. Changes made here still refresh
        // at once, because every change invalidates what it affects.
        staleTime: FRESH_FOR_MS,
      },
    },
  })

  function forgetUserIfSignedOut(error: unknown) {
    if (error instanceof ApiError && error.status === 401) client.setQueryData(ME_KEY, null)
  }

  return client
}
