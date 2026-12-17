// Global styles first: feature stylesheets imported further down the tree come later and win ties.
import '@fontsource-variable/inter'
import './styles/app.css'
import { QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router'
import { AuthProvider } from './auth/AuthProvider'
import { prefetchAdminPages } from './features/settings/lazyAdminPages'
import { createQueryClient } from './queryClient'
import { routes } from './router'

// Opening an admin address directly: fetch its screens alongside the sign-in check, not after it.
if (window.location.pathname.startsWith('/admin')) prefetchAdminPages()

const queryClient = createQueryClient()
const router = createBrowserRouter(routes)

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <RouterProvider router={router} />
      </AuthProvider>
    </QueryClientProvider>
  </StrictMode>,
)
