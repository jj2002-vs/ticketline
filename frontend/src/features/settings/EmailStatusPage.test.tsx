import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../api/client'
import { adminUser, makeMailStatus } from '../../test/fixtures'
import { renderApp } from '../../test/render'
import { waitedFor } from './format'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
import { api } from '../../api/endpoints'

const facts = (heading: string) => screen.getByRole('region', { name: heading })

describe('EmailStatusPage', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-12-17T10:00:00Z'))
    vi.mocked(api.mailStatus).mockResolvedValue(makeMailStatus())
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('shows the mail server, the outbox and the latest success and problem', async () => {
    renderApp('/admin/email', { user: adminUser })

    expect(await screen.findByRole('heading', { level: 1, name: 'Email' })).toHaveFocus()
    const server = await screen.findByRole('region', { name: 'Mail server' })
    expect(within(server).getByText('smtp.example.com:587')).toBeInTheDocument()
    expect(within(server).getByText('Ticketline <support@example.com>')).toBeInTheDocument()

    const outbox = facts('Outbox')
    expect(within(outbox).getByText('(oldest has waited 1 minute)')).toBeInTheDocument()
    expect(within(outbox).getByText('41')).toBeInTheDocument()
    expect(within(outbox).getByText(/Thu 17 Dec, \d\d:40/)).toBeInTheDocument()
    expect(within(outbox).getByText('451 4.3.0 Temporary local problem, please try again later')).toBeInTheDocument()
  })

  it('says when nothing has been sent or gone wrong yet', async () => {
    vi.mocked(api.mailStatus).mockResolvedValue(
      makeMailStatus({ outbox: { pending: 0, sending: 0, sent: 0, failed: 0, merged: 0 }, oldestPendingAgeSeconds: null, lastSentAt: null, lastFailure: null }),
    )
    renderApp('/admin/email', { user: adminUser })

    const outbox = await screen.findByRole('region', { name: 'Outbox' })
    expect(within(outbox).getByText('Nothing sent yet')).toBeInTheDocument()
    expect(within(outbox).getByText('None')).toBeInTheDocument()
    expect(within(outbox).queryByText(/oldest has waited/)).not.toBeInTheDocument()
  })

  it('explains how to switch email on when it is off', async () => {
    vi.mocked(api.mailStatus).mockResolvedValue(
      makeMailStatus({ enabled: false, smtpHost: null, smtpPort: null, from: null, lastSentAt: null, lastFailure: null }),
    )
    renderApp('/admin/email', { user: adminUser })

    expect(await screen.findByText(/Email is switched off, so nobody is sent notifications/)).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Mail server' })).not.toBeInTheDocument()
  })

  it('offers to try again when the status cannot be loaded', async () => {
    vi.mocked(api.mailStatus).mockRejectedValueOnce(new ApiError(500, 'Server error'))
    const { user } = renderApp('/admin/email', { user: adminUser })

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Couldn't load the email status.")
    await user.click(within(alert).getByRole('button', { name: 'Try again' }))
    expect(await screen.findByRole('region', { name: 'Mail server' })).toBeInTheDocument()
  })

  it.each([
    [0, '0 seconds'],
    [1, '1 second'],
    [59, '59 seconds'],
    [60, '1 minute'],
    [7_199, '1 hour'],
    [7_200, '2 hours'],
    [172_800, '2 days'],
  ])('describes %i seconds of waiting as "%s"', (seconds, text) => {
    expect(waitedFor(seconds)).toBe(text)
  })
})
