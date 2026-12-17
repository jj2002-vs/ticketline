import { act, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { agentUser, staffUser } from '../test/fixtures'
import { FakeEventSource, installFakeEventSource, latestSource, liveEvent } from '../test/fakeEventSource'
import { renderApp } from '../test/render'
import { INVALIDATE_DEBOUNCE_MS, LIVE_EVENTS_URL, RECONNECT_BASE_MS } from './useLiveEvents'

vi.mock('../api/endpoints', async () => ({ api: (await import('../test/mockApi')).createMockApi() }))

function indicator() {
  return within(screen.getByRole('banner')).getAllByRole('status')[0]
}

function invalidatedKeys(spy: { mock: { calls: unknown[][] } }) {
  return spy.mock.calls.map(([filters]) => (filters as { queryKey: unknown }).queryKey)
}

describe('live updates', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    installFakeEventSource()
  })

  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('opens one stream when signed in and says when it is live', async () => {
    renderApp('/tickets', { user: staffUser })

    expect(FakeEventSource.instances).toHaveLength(1)
    expect(latestSource().url).toBe(LIVE_EVENTS_URL)
    expect(indicator()).toHaveTextContent('')

    act(() => latestSource().open())

    expect(indicator()).toHaveTextContent('Live')
  })

  it('reconnects with growing waits and refetches everything once it is back', async () => {
    const { queryClient } = renderApp('/tickets', { user: agentUser })
    act(() => latestSource().open())
    const spy = vi.spyOn(queryClient, 'invalidateQueries')

    act(() => latestSource().fail())
    expect(indicator()).toHaveTextContent('Reconnecting…')
    expect(FakeEventSource.instances[0].closed).toBe(true)

    await act(() => vi.advanceTimersByTimeAsync(RECONNECT_BASE_MS))
    expect(FakeEventSource.instances).toHaveLength(2)
    act(() => latestSource().fail())
    // The second wait is twice as long.
    await act(() => vi.advanceTimersByTimeAsync(RECONNECT_BASE_MS))
    expect(FakeEventSource.instances).toHaveLength(2)
    await act(() => vi.advanceTimersByTimeAsync(RECONNECT_BASE_MS))
    expect(FakeEventSource.instances).toHaveLength(3)

    act(() => latestSource().open())
    expect(indicator()).toHaveTextContent('Live')
    await act(() => vi.advanceTimersByTimeAsync(INVALIDATE_DEBOUNCE_MS))
    expect(invalidatedKeys(spy)).toEqual([['tickets'], ['escalations'], ['teams']])
  })

  it('turns events into refreshes, once per query for a burst of events', async () => {
    const { queryClient } = renderApp('/tickets', { user: agentUser })
    act(() => latestSource().open())
    const spy = vi.spyOn(queryClient, 'invalidateQueries')

    act(() => {
      latestSource().send(liveEvent('comment.added', { ticketId: 7 }))
      latestSource().send(liveEvent('ticket.updated', { ticketId: 7, fields: ['status'] }))
      latestSource().send(liveEvent('escalation.created', { ticketId: 7 }))
    })
    expect(spy).not.toHaveBeenCalled()
    await act(() => vi.advanceTimersByTimeAsync(INVALIDATE_DEBOUNCE_MS))

    expect(invalidatedKeys(spy)).toEqual([
      ['tickets', 'list'],
      ['tickets', 'detail', 7],
      ['tickets', 'comments', 7],
      ['teams'],
      ['escalations'],
    ])
  })

  it('refetches everything when told to resync, and ignores messages it cannot read', async () => {
    const { queryClient } = renderApp('/tickets', { user: agentUser })
    act(() => latestSource().open())
    const spy = vi.spyOn(queryClient, 'invalidateQueries')

    act(() => {
      latestSource().onmessage?.(new MessageEvent('message', { data: 'not json' }))
      latestSource().send(liveEvent('resync'))
    })
    await act(() => vi.advanceTimersByTimeAsync(INVALIDATE_DEBOUNCE_MS))

    expect(invalidatedKeys(spy)).toEqual([['tickets'], ['escalations'], ['teams']])
  })

  it('closes the stream on sign-out', async () => {
    const { user } = renderApp('/tickets', { user: staffUser })
    act(() => latestSource().open())

    await user.click(screen.getByRole('button', { name: 'Sign out' }))

    expect(FakeEventSource.instances[0].closed).toBe(true)
  })
})
