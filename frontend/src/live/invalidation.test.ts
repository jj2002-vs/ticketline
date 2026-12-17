import { describe, expect, it } from 'vitest'
import { keysFor, RESYNC_KEYS } from './invalidation'
import type { LiveEvent, LiveEventKind } from './liveEvents'

const event = (kind: LiveEventKind, ticketId?: number): LiveEvent => ({ id: 1, kind, ticketId, at: '2026-12-17T10:00:00Z' })

describe('keysFor', () => {
  it('refreshes lists and team counts for a new ticket', () => {
    expect(keysFor(event('ticket.created', 5))).toEqual([['tickets', 'list'], ['teams']])
  })

  it('refreshes lists, the ticket and team counts when a ticket changes or closes', () => {
    for (const kind of ['ticket.updated', 'ticket.closed'] as const) {
      expect(keysFor(event(kind, 5))).toEqual([['tickets', 'list'], ['tickets', 'detail', 5], ['teams']])
    }
  })

  it('refreshes the conversation as well for comment changes', () => {
    for (const kind of ['comment.added', 'comment.edited', 'comment.deleted'] as const) {
      expect(keysFor(event(kind, 5))).toEqual([['tickets', 'list'], ['tickets', 'detail', 5], ['tickets', 'comments', 5]])
    }
  })

  it('refreshes SLA chips and the ticket for SLA changes, and the bell for escalations', () => {
    expect(keysFor(event('sla.changed', 5))).toEqual([['tickets', 'list'], ['tickets', 'detail', 5]])
    expect(keysFor(event('escalation.created', 5))).toEqual([['escalations']])
  })

  it('refreshes everything on resync', () => {
    expect(keysFor(event('resync'))).toEqual(RESYNC_KEYS)
    expect(RESYNC_KEYS).toEqual([['tickets'], ['escalations'], ['teams']])
  })
})
