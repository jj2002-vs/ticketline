import { fireEvent, screen } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client'
import { adminUser } from '../test/fixtures'
import { renderApp } from '../test/render'

vi.mock('../api/endpoints', async () => ({ api: (await import('../test/mockApi')).createMockApi() }))
vi.mock('../features/settings/lazyAdminPages', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../features/settings/lazyAdminPages')>()),
  prefetchAdminPages: vi.fn(),
}))
import { api } from '../api/endpoints'
import { prefetchAdminPages } from '../features/settings/lazyAdminPages'

beforeEach(() => {
  vi.mocked(api.me).mockRejectedValue(new ApiError(401, 'Unauthorized'))
})

describe('Admin settings link', () => {
  it('starts downloading the admin screens when the pointer or keyboard focus reaches it', async () => {
    const { user } = renderApp('/tickets', { user: adminUser })
    const link = screen.getByRole('link', { name: 'Admin settings' })
    expect(prefetchAdminPages).not.toHaveBeenCalled()

    await user.hover(link)
    expect(prefetchAdminPages).toHaveBeenCalledTimes(1)

    fireEvent.focus(link)
    expect(prefetchAdminPages).toHaveBeenCalledTimes(2)
  })

  it('shows the admin tabs straight away while a screen loads', async () => {
    renderApp('/admin/sla', { user: adminUser })

    expect(screen.getByRole('navigation', { name: 'Admin settings' })).toBeInTheDocument()
    expect(await screen.findByRole('heading', { level: 1, name: 'SLA targets' })).toBeInTheDocument()
  })
})
