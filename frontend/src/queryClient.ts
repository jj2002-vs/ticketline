import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query'
import { ApiError } from './api/client'
import { ME_KEY } from './auth/useAuth'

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
      queries: { retry: shouldRetry },
    },
  })

  function forgetUserIfSignedOut(error: unknown) {
    if (error instanceof ApiError && error.status === 401) client.setQueryData(ME_KEY, null)
  }

  return client
}
