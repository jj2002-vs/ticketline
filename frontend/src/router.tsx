import { Navigate, type RouteObject } from 'react-router'
import { RequireAdmin } from './auth/RequireAdmin'
import { RequireAuth } from './auth/RequireAuth'
import { AdminLayout } from './features/settings/AdminLayout'
import { CalendarsPage } from './features/settings/CalendarsPage'
import { SlaTargetsPage } from './features/settings/SlaTargetsPage'
import { TeamsAdminPage } from './features/teams/TeamsAdminPage'
import { TicketDetailPane } from './features/tickets/detail/TicketDetailPane'
import { NewTicketPane } from './features/tickets/new/NewTicketPane'
import { AppShell } from './layout/AppShell'
import { PageErrorPane, RouteErrorPage } from './pages/ErrorPage'
import { LoginPage, NotFoundPage } from './pages/LoginPage'
import { SelectTicketPrompt, TicketsPage } from './pages/TicketsPage'

export const routes: RouteObject[] = [
  { path: '/login', element: <LoginPage />, errorElement: <RouteErrorPage /> },
  {
    element: <RequireAuth />,
    errorElement: <RouteErrorPage />,
    children: [
      {
        element: <AppShell />,
        children: [
          {
            // A page that fails shows an error inside the frame, so the header and navigation still work.
            errorElement: <PageErrorPane />,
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
              {
                path: 'admin',
                element: <RequireAdmin />,
                children: [
                  {
                    element: <AdminLayout />,
                    children: [
                      {
                        index: true,
                        element: <Navigate to="/admin/teams" replace />,
                      },
                      { path: 'teams', element: <TeamsAdminPage /> },
                      { path: 'sla', element: <SlaTargetsPage /> },
                      { path: 'calendars', element: <CalendarsPage /> },
                    ],
                  },
                ],
              },
            ],
          },
        ],
      },
    ],
  },
  { path: '*', element: <NotFoundPage /> },
]
