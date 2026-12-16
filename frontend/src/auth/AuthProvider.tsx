import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { ApiError } from '../api/client'
import { api } from '../api/endpoints'
import type { CurrentUser } from '../api/types'
import { AuthContext, ME_KEY, type AuthState } from './useAuth'

/** Asks the API who is signed in (the session lives in an HttpOnly cookie, so JavaScript can't read it). */
async function fetchMe(): Promise<CurrentUser | null> {
  try {
    return await api.me()
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null
    throw error
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const me = useQuery({ queryKey: ME_KEY, queryFn: fetchMe, staleTime: Infinity, retry: false })

  const signIn = useMutation({
    mutationFn: ({ email, password, rememberMe }: { email: string; password: string; rememberMe: boolean }) =>
      api.login(email, password, rememberMe),
    onSuccess: (user) => {
      queryClient.removeQueries({ predicate: (query) => query.queryKey[0] !== ME_KEY[0] })
      queryClient.setQueryData(ME_KEY, user)
    },
  })

  function forgetEverything() {
    queryClient.clear()
    queryClient.setQueryData(ME_KEY, null)
  }

  const signOut = useMutation({
    mutationFn: () => api.logout(),
    onSuccess: forgetEverything,
    onError: (error) => {
      // Already signed out on the server: finish the job here too. Any other failure means the
      // session cookie is still valid, so stay signed in rather than pretend otherwise.
      if (error instanceof ApiError && error.status === 401) forgetEverything()
    },
  })

  const user = me.data ?? null
  const roles = user?.roles ?? []
  const value: AuthState = {
    user,
    loading: me.isPending,
    isAgent: roles.includes('Agent') || roles.includes('Admin'),
    isAdmin: roles.includes('Admin'),
    signIn: (email, password, rememberMe = false) => signIn.mutateAsync({ email, password, rememberMe }),
    signOut: () => signOut.mutateAsync(),
  }

  return <AuthContext value={value}>{children}</AuthContext>
}
