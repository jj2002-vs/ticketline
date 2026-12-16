import { createContext, use } from 'react'
import type { CurrentUser } from '../api/types'

export const ME_KEY = ['me'] as const

export interface AuthState {
  user: CurrentUser | null
  /** True while the first "who am I?" check is in flight. */
  loading: boolean
  isAgent: boolean
  isAdmin: boolean
  /** rememberMe keeps the session across browser restarts. */
  signIn: (email: string, password: string, rememberMe?: boolean) => Promise<CurrentUser>
  signOut: () => Promise<void>
}

export const AuthContext = createContext<AuthState | null>(null)

export function useAuth(): AuthState {
  const auth = use(AuthContext)
  if (!auth) throw new Error('useAuth must be used inside <AuthProvider>')
  return auth
}
