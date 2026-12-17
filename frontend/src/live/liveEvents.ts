/** One change, as the server's live stream reports it: a hint to refetch, never the data itself. */
export interface LiveEvent {
  id: number
  kind: LiveEventKind
  ticketId?: number
  actorId?: string
  actorName?: string
  at: string
  /** For ticket.updated: which kinds of field changed. */
  fields?: string[]
}

export type LiveEventKind =
  | 'ticket.created'
  | 'ticket.updated'
  | 'ticket.closed'
  | 'comment.added'
  | 'comment.edited'
  | 'comment.deleted'
  | 'sla.changed'
  | 'escalation.created'
  | 'resync'

export type LiveStatus = 'off' | 'connecting' | 'live' | 'reconnecting'

type Listener = (event: LiveEvent) => void

const listeners = new Set<Listener>()

/** Lets components react to events (say, a toast on the open ticket) without opening a second stream. */
export const liveEvents = {
  subscribe(listener: Listener): () => void {
    listeners.add(listener)
    return () => listeners.delete(listener)
  },
  emit(event: LiveEvent) {
    for (const listener of listeners) listener(event)
  },
}

/** Parses one message from the stream; anything malformed is ignored. */
export function parseLiveEvent(data: string): LiveEvent | null {
  try {
    const value: unknown = JSON.parse(data)
    if (typeof value !== 'object' || value === null) return null
    const event = value as Partial<LiveEvent>
    return typeof event.kind === 'string' ? (event as LiveEvent) : null
  } catch {
    return null
  }
}
