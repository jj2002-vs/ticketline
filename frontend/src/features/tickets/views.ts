import type { TicketListQuery, TicketSort, TicketStatus } from '../../api/types'

export type ViewId = 'open' | 'mine' | 'unassigned' | 'pending' | 'resolved' | 'closed'

export interface QueueView {
  id: ViewId
  label: string
  query: TicketListQuery
}

const OPEN: TicketStatus[] = ['New', 'Open', 'Pending']

export const AGENT_VIEWS: QueueView[] = [
  { id: 'open', label: 'All open', query: { status: OPEN } },
  { id: 'mine', label: 'Assigned to me', query: { status: OPEN, assignee: 'me' } },
  { id: 'unassigned', label: 'Unassigned', query: { status: OPEN, assignee: 'unassigned' } },
  { id: 'pending', label: 'Pending', query: { status: ['Pending'] } },
  { id: 'resolved', label: 'Resolved', query: { status: ['Resolved'] } },
  { id: 'closed', label: 'Closed', query: { status: ['Closed'] } },
]

export const STAFF_VIEWS: QueueView[] = [
  { id: 'open', label: 'My open tickets', query: { status: OPEN } },
  { id: 'resolved', label: 'Resolved', query: { status: ['Resolved'] } },
  { id: 'closed', label: 'Closed', query: { status: ['Closed'] } },
]

export function viewsFor(isAgent: boolean): QueueView[] {
  return isAgent ? AGENT_VIEWS : STAFF_VIEWS
}

/** The view named in the URL (?view=), or the first one. */
export function findView(isAgent: boolean, id: string | null): QueueView {
  const views = viewsFor(isAgent)
  return views.find((view) => view.id === id) ?? views[0]!
}

/** Agents work the queue by priority; staff mostly want their newest ticket first. */
export function defaultSort(isAgent: boolean): TicketSort {
  return isAgent ? 'priority' : 'newest'
}

export const SORT_OPTIONS: { value: TicketSort; label: string }[] = [
  { value: 'priority', label: 'Priority' },
  { value: 'newest', label: 'Newest' },
  { value: 'oldest', label: 'Oldest' },
  { value: 'updated', label: 'Recently updated' },
]
