import type { TeamRef, TicketListQuery, TicketSort, TicketStatus } from '../../api/types'

export type ViewId =
  | 'open'
  | 'mine'
  | 'unassigned'
  | 'at-risk'
  | 'breached'
  | 'pending'
  | 'resolved'
  | 'closed'
  | `team-${number}`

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
  // Open tickets with a target at risk (75% used, not yet missed), and those that have missed one.
  { id: 'at-risk', label: 'At risk', query: { status: OPEN, sla: 'atRisk' } },
  { id: 'breached', label: 'Breached', query: { status: OPEN, sla: 'breached' } },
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

/** A team's open tickets. Only agents get team views. */
export function teamView(teamId: number, name?: string): QueueView {
  return {
    id: `team-${teamId}`,
    label: name ?? 'Team',
    query: { status: OPEN, teamId },
  }
}

const TEAM_VIEW = /^team-(\d+)$/

/** The view named in the URL (?view=), or the first one. */
export function findView(
  isAgent: boolean,
  id: string | null,
  teams: readonly TeamRef[] = [],
): QueueView {
  const views = viewsFor(isAgent)
  const fixed = views.find((view) => view.id === id)
  if (fixed) return fixed
  const match = isAgent && id ? TEAM_VIEW.exec(id) : null
  if (match) {
    const teamId = Number(match[1])
    if (Number.isSafeInteger(teamId) && teamId > 0) {
      return teamView(teamId, teams.find((team) => team.id === teamId)?.name)
    }
  }
  return views[0]!
}

/** Agents work the queue by priority; staff mostly want their newest ticket first. */
export function defaultSort(isAgent: boolean): TicketSort {
  return isAgent ? 'priority' : 'newest'
}

export interface SortOption {
  value: TicketSort
  label: string
}

export const SORT_OPTIONS: SortOption[] = [
  { value: 'priority', label: 'Priority' },
  { value: 'newest', label: 'Newest' },
  { value: 'oldest', label: 'Oldest' },
  { value: 'updated', label: 'Recently updated' },
]

/** Agents can also order by the soonest unmet service target. */
const AGENT_SORT_OPTIONS: SortOption[] = [...SORT_OPTIONS, { value: 'due', label: 'Due soonest' }]

export function sortOptionsFor(isAgent: boolean): SortOption[] {
  return isAgent ? AGENT_SORT_OPTIONS : SORT_OPTIONS
}
