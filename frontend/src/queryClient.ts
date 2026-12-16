import { QueryCache, QueryClient } from '@tanstack/react-query'
import { ApiError } from './api/client'
import { ME_KEY } from './auth/useAuth'

export function createQueryClient(): QueryClient {
  const client: QueryClient = new QueryClient({
    queryCache: new QueryCache({
      // A 401 from anything means the session ended (expired or signed out elsewhere): forget the user,
      // and RequireAuth sends them to the sign-in page.
      onError: (error) => {
        if (error instanceof ApiError && error.status === 401) client.setQueryData(ME_KEY, null)
      },
    }),
    defaultOptions: {
      queries: {
        // Retry only network trouble and server errors, never 4xx answers.
        retry: (failureCount, error) => !(error instanceof ApiError && error.status < 500) && failureCount < 2,
      },
    },
  })
  return client
}
