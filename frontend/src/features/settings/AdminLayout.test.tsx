import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { adminUser, agentUser, staffUser } from '../../test/fixtures'
import { renderApp } from '../../test/render'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
vi.mock('./api', async () => ({ settingsApi: (await import('../../test/settingsFixtures')).createMockSettingsApi() }))
import { settingsApi } from './api'

function subNav() {
  return screen.getByRole('navigation', { name: 'Admin settings' })
}

describe('AdminLayout', () => {
  it.each([
    ['/admin/teams', 'Teams'],
    ['/admin/sla', 'SLA targets'],
    ['/admin/calendars', 'Working hours'],
  ])('shows the sub-nav on %s and marks the current screen', async (path, current) => {
    renderApp(path, { user: adminUser })

    expect(await screen.findByRole('heading', { level: 1, name: current })).toHaveFocus()
    const links = within(subNav()).getAllByRole('link')
    expect(links.map((link) => link.textContent)).toEqual(['Teams', 'SLA targets', 'Working hours'])
    expect(links.map((link) => link.getAttribute('href'))).toEqual(['/admin/teams', '/admin/sla', '/admin/calendars'])
    expect(links.filter((link) => link.getAttribute('aria-current') === 'page').map((link) => link.textContent)).toEqual([
      current,
    ])
  })

  it('moves between the admin screens', async () => {
    const { user, router } = renderApp('/admin/teams', { user: adminUser })
    await screen.findByRole('heading', { level: 1, name: 'Teams' })

    await user.click(within(subNav()).getByRole('link', { name: 'SLA targets' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'SLA targets' })).toHaveFocus()
    expect(router.state.location.pathname).toBe('/admin/sla')

    await user.click(within(subNav()).getByRole('link', { name: 'Working hours' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Working hours' })).toHaveFocus()
  })

  it('still sends /admin to the teams screen', async () => {
    const { router } = renderApp('/admin', { user: adminUser })

    await waitFor(() => expect(router.state.location.pathname).toBe('/admin/teams'))
    expect(subNav()).toBeInTheDocument()
  })

  it.each([
    ['agents', agentUser, '/admin/sla'],
    ['agents', agentUser, '/admin/calendars'],
    ['staff', staffUser, '/admin/sla'],
    ['staff', staffUser, '/admin/calendars'],
  ])('is not found for %s at %s', async (_, signedIn, path) => {
    renderApp(path, { user: signedIn })

    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Admin settings' })).not.toBeInTheDocument()
    expect(settingsApi.slaPolicies).not.toHaveBeenCalled()
    expect(settingsApi.calendars).not.toHaveBeenCalled()
  })
})
