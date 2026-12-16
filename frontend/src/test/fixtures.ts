import type { CurrentUser, Paged, TicketComment, TicketDetail, TicketSummary } from '../api/types'

export const staffUser: CurrentUser = {
  id: 'staff-1',
  email: 'staff@ticketline.test',
  displayName: 'Priya Shah',
  department: 'Finance',
  roles: ['Staff'],
}

export const agentUser: CurrentUser = {
  id: 'agent-1',
  email: 'agent@ticketline.test',
  displayName: 'Tom Reid',
  department: 'IT Service Desk',
  roles: ['Agent'],
}

export const adminUser: CurrentUser = {
  id: 'admin-1',
  email: 'admin@ticketline.test',
  displayName: 'Alex Morgan',
  department: 'IT Service Desk',
  roles: ['Admin'],
}

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString()

export function makeTicketSummary(overrides: Partial<TicketSummary> = {}): TicketSummary {
  const id = overrides.id ?? 1042
  return {
    id,
    reference: `TL-${id}`,
    title: "Payroll system won't load for anyone in Finance",
    status: 'Open',
    priority: 'Critical',
    category: 'Software',
    requester: { id: staffUser.id, displayName: staffUser.displayName },
    assignee: { id: agentUser.id, displayName: agentUser.displayName },
    createdAt: minutesAgo(12),
    updatedAt: minutesAgo(5),
    ...overrides,
  }
}

export function makeTicketDetail(overrides: Partial<TicketDetail> = {}): TicketDetail {
  const id = overrides.id ?? 1042
  return {
    id,
    reference: `TL-${id}`,
    title: "Payroll system won't load for anyone in Finance",
    description: 'Since about 9:10 the payroll app shows a blank screen after signing in.',
    status: 'Open',
    impact: 'High',
    urgency: 'High',
    priority: 'Critical',
    category: { id: 2, name: 'Software' },
    affectedDevice: null,
    department: 'Finance',
    location: 'Floor 3, east wing',
    requester: { id: staffUser.id, displayName: staffUser.displayName },
    assignee: { id: agentUser.id, displayName: agentUser.displayName },
    resolution: null,
    createdAt: minutesAgo(12),
    updatedAt: minutesAgo(5),
    resolvedAt: null,
    closedAt: null,
    version: 7,
    ...overrides,
  }
}

export function makeComment(overrides: Partial<TicketComment> = {}): TicketComment {
  return {
    id: 1,
    author: { id: staffUser.id, displayName: staffUser.displayName },
    fromSupport: false,
    body: 'Tried Chrome and Edge, same blank screen.',
    isInternal: false,
    isDeleted: false,
    createdAt: minutesAgo(10),
    editedAt: null,
    canEdit: false,
    canDelete: false,
    ...overrides,
  }
}

export function paged<T>(items: T[], totalCount = items.length): Paged<T> {
  return { items, page: 1, pageSize: 25, totalCount }
}
