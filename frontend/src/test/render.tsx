import { QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import type { CurrentUser } from '../api/types'
import { AuthProvider } from '../auth/AuthProvider'
import { createQueryClient } from '../queryClient'
import { ME_KEY } from '../auth/useAuth'
import { routes } from '../router'

/**
 * Renders the whole app at `path` as `user` (null = signed out), with the real routes.
 * Mock the api module in the test file first (see mockApi.ts).
 */
export function renderApp(path: string, { user }: { user: CurrentUser | null }) {
  // The app's own client (so its 401 handling is exercised), minus retries, which would only slow tests down.
  const queryClient = createQueryClient()
  queryClient.setDefaultOptions({
    queries: { ...queryClient.getDefaultOptions().queries, retry: false, gcTime: Infinity },
    mutations: { retry: false },
  })
  queryClient.setQueryData(ME_KEY, user)
  const router = createMemoryRouter(routes, { initialEntries: [path] })

  const utils = render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <RouterProvider router={router} />
      </AuthProvider>
    </QueryClientProvider>,
  )

  return { ...utils, router, queryClient, user: userEvent.setup() }
}
