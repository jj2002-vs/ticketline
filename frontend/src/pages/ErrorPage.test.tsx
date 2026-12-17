import { render, screen } from '@testing-library/react'
import { createMemoryRouter, Link, Outlet, RouterProvider } from 'react-router'
import { describe, expect, it, vi } from 'vitest'
import { routes } from '../router'
import { PageErrorPane, RouteErrorPage } from './ErrorPage'

function Broken(): never {
  throw new Error('Cannot read properties of undefined')
}

function Frame() {
  return (
    <div>
      <nav>
        <Link to="/fine">Somewhere else</Link>
      </nav>
      <Outlet />
    </div>
  )
}

describe('error pages', () => {
  it('keeps the frame and shows a page error when one page fails', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const router = createMemoryRouter(
      [
        {
          element: <Frame />,
          errorElement: <RouteErrorPage />,
          children: [
            {
              errorElement: <PageErrorPane />,
              children: [
                { path: '/broken', element: <Broken /> },
                { path: '/fine', element: <p>All good</p> },
              ],
            },
          ],
        },
      ],
      { initialEntries: ['/broken'] },
    )
    render(<RouterProvider router={router} />)

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Something went wrong')
    expect(alert).toHaveTextContent('Cannot read properties of undefined') // development builds only
    expect(screen.getByRole('button', { name: 'Reload' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Go to tickets' })).toHaveAttribute('href', '/tickets')
    expect(screen.getByRole('link', { name: 'Somewhere else' })).toBeInTheDocument()
  })

  it('catches errors anywhere in the app', () => {
    const [login, app] = routes
    expect(login.errorElement).toBeDefined()
    expect(app.errorElement).toBeDefined()
    // Inside the frame (AppShell), every page sits under one route that shows the page error.
    const shell = app.children?.[0]
    expect(shell?.children).toHaveLength(1)
    expect(shell?.children?.[0].errorElement).toBeDefined()
  })
})
