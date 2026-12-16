import { Navigate, type RouteObject } from 'react-router'
import { RequireAuth } from './auth/RequireAuth'
import { TicketDetailPane } from './features/tickets/detail/TicketDetailPane'
import { NewTicketPane } from './features/tickets/new/NewTicketPane'
import { AppShell } from './layout/AppShell'
import { LoginPage, NotFoundPage } from './pages/LoginPage'
import { SelectTicketPrompt, TicketsPage } from './pages/TicketsPage'

export const routes: RouteObject[] = [
  { path: '/login', element: <LoginPage /> },
  {
    element: <RequireAuth />,
    children: [
      {
        element: <AppShell />,
        children: [
          { index: true, element: <Navigate to="/tickets" replace /> },
          {
            path: 'tickets',
            element: <TicketsPage />,
            children: [
              { index: true, element: <SelectTicketPrompt /> },
              { path: 'new', element: <NewTicketPane /> },
              { path: ':ticketId', element: <TicketDetailPane /> },
            ],
          },
        ],
      },
    ],
  },
  { path: '*', element: <NotFoundPage /> },
]
