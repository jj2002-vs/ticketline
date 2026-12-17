import type { QueryKey } from '@tanstack/react-query'
import { escalationKeys } from '../features/escalations/queries'
import { teamKeys } from '../features/teams/queries'
import { ticketKeys } from '../features/tickets/queries'
import type { LiveEvent } from './liveEvents'

const lists = ['tickets', 'list'] as const

/** Everything a resync (after reconnecting, or after falling behind) refetches. */
export const RESYNC_KEYS: QueryKey[] = [ticketKeys.all, escalationKeys.all, teamKeys.all]

/**
 * Which cached queries an event makes stale. Lists include the queue counts (they are one-row list
 * queries); teams carry open-ticket counts. Queries nobody is showing just get marked stale.
 */
export function keysFor(event: LiveEvent): QueryKey[] {
  const id = event.ticketId
  switch (event.kind) {
    case 'ticket.created':
      return [lists, teamKeys.all]
    case 'ticket.updated':
    case 'ticket.closed':
      return id === undefined ? [lists, teamKeys.all] : [lists, ticketKeys.detail(id), teamKeys.all]
    case 'comment.added':
    case 'comment.edited':
    case 'comment.deleted':
      return id === undefined ? [lists] : [lists, ticketKeys.detail(id), ticketKeys.comments(id)]
    case 'sla.changed':
      return id === undefined ? [lists] : [lists, ticketKeys.detail(id)]
    case 'escalation.created':
      return [escalationKeys.all]
    case 'resync':
      return RESYNC_KEYS
    default:
      return []
  }
}
