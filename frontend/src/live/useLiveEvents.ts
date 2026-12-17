import { useQueryClient, type QueryKey } from '@tanstack/react-query'
import { useEffect, useEffectEvent, useState } from 'react'
import { keysFor, RESYNC_KEYS } from './invalidation'
import { liveEvents, parseLiveEvent, type LiveStatus } from './liveEvents'

/** The server's stream of changes (Server-Sent Events). Same origin, so the session cookie goes with it. */
export const LIVE_EVENTS_URL = '/api/events'

/** Events arriving close together refresh each query once. */
export const INVALIDATE_DEBOUNCE_MS = 250

/** First wait before reconnecting; it doubles after each failure up to the maximum. */
export const RECONNECT_BASE_MS = 1_000
export const RECONNECT_MAX_MS = 30_000

/**
 * Keeps one live connection open while signed in and turns each event into cache invalidations, so lists,
 * counts, the open ticket and the bell refresh by themselves. After a dropped connection it reconnects with
 * growing waits and refetches everything once it's back, since events sent in between were missed.
 */
export function useLiveEvents(enabled: boolean): LiveStatus {
  const queryClient = useQueryClient()
  const [status, setStatus] = useState<LiveStatus>('connecting')
  const supported = typeof EventSource !== 'undefined'

  const invalidate = useEffectEvent((keys: QueryKey[]) => {
    for (const queryKey of keys) void queryClient.invalidateQueries({ queryKey })
  })

  useEffect(() => {
    if (!enabled || !supported) return

    let source: EventSource | null = null
    let retryTimer: ReturnType<typeof setTimeout> | undefined
    let flushTimer: ReturnType<typeof setTimeout> | undefined
    let failures = 0
    let connectedBefore = false
    const pending = new Map<string, QueryKey>()

    const flush = () => {
      flushTimer = undefined
      const keys = [...pending.values()]
      pending.clear()
      invalidate(keys)
    }

    const queue = (keys: QueryKey[]) => {
      for (const key of keys) pending.set(JSON.stringify(key), key)
      flushTimer ??= setTimeout(flush, INVALIDATE_DEBOUNCE_MS)
    }

    const connect = () => {
      source = new EventSource(LIVE_EVENTS_URL)
      source.onopen = () => {
        // Anything that changed while we were disconnected was missed: refetch it all.
        if (connectedBefore || failures > 0) queue(RESYNC_KEYS)
        connectedBefore = true
        failures = 0
        setStatus('live')
      }
      source.onmessage = (message: MessageEvent<string>) => {
        const event = parseLiveEvent(message.data)
        if (!event) return
        queue(keysFor(event))
        if (event.kind !== 'resync') liveEvents.emit(event)
      }
      source.onerror = () => {
        // EventSource would retry by itself, but not after a refusal (401, 429). Retry here, backing off.
        source?.close()
        setStatus('reconnecting')
        const wait = Math.min(RECONNECT_MAX_MS, RECONNECT_BASE_MS * 2 ** failures)
        failures += 1
        retryTimer = setTimeout(connect, wait)
      }
    }

    connect()
    return () => {
      source?.close()
      clearTimeout(retryTimer)
      clearTimeout(flushTimer)
    }
  }, [enabled, supported])

  return enabled && supported ? status : 'off'
}

/** Calls `listener` for every live event while the component is mounted. */
export function useLiveEvent(listener: Parameters<typeof liveEvents.subscribe>[0]) {
  const onEvent = useEffectEvent(listener)
  useEffect(() => liveEvents.subscribe((event) => onEvent(event)), [])
}
