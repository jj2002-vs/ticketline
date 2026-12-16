import { screen, waitFor } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client'
import { agentUser } from '../test/fixtures'
import { renderApp } from '../test/render'

vi.mock('../api/endpoints', async () => ({ api: (await import('../test/mockApi')).createMockApi() }))
import { api } from '../api/endpoints'

beforeEach(() => {
  vi.mocked(api.me).mockRejectedValue(new ApiError(401, 'Unauthorized'))
})

describe('LoginPage', () => {
  it('sends signed-out visitors to the sign-in page', async () => {
    const { router } = renderApp('/tickets', { user: null })

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })

  it("shows the API's message when sign-in fails", async () => {
    vi.mocked(api.login).mockRejectedValue(
      new ApiError(401, 'Sign-in failed', 'Email or password is incorrect, or the account is temporarily locked.'),
    )
    const { user } = renderApp('/login', { user: null })

    await user.type(screen.getByLabelText('Email'), 'agent@ticketline.test')
    await user.type(screen.getByLabelText('Password'), 'wrong-password')
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Email or password is incorrect, or the account is temporarily locked.',
    )
    expect(api.login).toHaveBeenCalledWith('agent@ticketline.test', 'wrong-password', false)
  })

  it('fills the form from a demo account', async () => {
    const { user } = renderApp('/login', { user: null })

    await user.click(screen.getByRole('button', { name: /Agent/ }))

    expect(screen.getByLabelText('Email')).toHaveValue('agent@ticketline.test')
    expect(screen.getByLabelText('Password')).toHaveValue('Demo#Password1')
  })

  it('lands on the tickets page after signing in', async () => {
    vi.mocked(api.login).mockResolvedValue(agentUser)
    const { user, router } = renderApp('/login', { user: null })

    await user.type(screen.getByLabelText('Email'), 'agent@ticketline.test')
    await user.type(screen.getByLabelText('Password'), 'Demo#Password1')
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByRole('button', { name: 'Sign out' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/tickets')
  })

  it('returns to the page you were trying to open', async () => {
    vi.mocked(api.login).mockResolvedValue(agentUser)
    const { user, router } = renderApp('/tickets?view=closed', { user: null })

    await screen.findByRole('heading', { name: 'Sign in' })
    await user.type(screen.getByLabelText('Email'), 'agent@ticketline.test')
    await user.type(screen.getByLabelText('Password'), 'Demo#Password1')
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    await waitFor(() => expect(router.state.location.pathname).toBe('/tickets'))
    expect(router.state.location.search).toBe('?view=closed')
  })

  it('skips the form for someone already signed in', async () => {
    const { router } = renderApp('/login', { user: agentUser })

    await waitFor(() => expect(router.state.location.pathname).toBe('/tickets'))
  })

  it('asks the API for a lasting session when "Keep me signed in" is ticked', async () => {
    vi.mocked(api.login).mockResolvedValue(agentUser)
    const { user } = renderApp('/login', { user: null })

    await user.type(screen.getByLabelText('Email'), 'agent@ticketline.test')
    await user.type(screen.getByLabelText('Password'), 'Demo#Password1')
    await user.click(screen.getByRole('checkbox', { name: 'Keep me signed in' }))
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    await waitFor(() => expect(api.login).toHaveBeenCalledWith('agent@ticketline.test', 'Demo#Password1', true))
  })
})

describe('NotFoundPage', () => {
  it('links back to tickets without reloading the app', async () => {
    const { user, router } = renderApp('/no-such-page', { user: agentUser })

    await user.click(await screen.findByRole('link', { name: 'Go to tickets' }))

    await waitFor(() => expect(router.state.location.pathname).toBe('/tickets'))
  })
})
