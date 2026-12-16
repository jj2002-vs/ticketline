// Shapes of the Ticketline API's JSON. Enums arrive as their names, e.g. "Resolved".

export type Role = 'Staff' | 'Agent' | 'Admin'
export type TicketStatus = 'New' | 'Open' | 'Pending' | 'Resolved' | 'Closed'
export type Impact = 'Low' | 'Medium' | 'High'
export type Urgency = 'Low' | 'Medium' | 'High'
export type Priority = 'Critical' | 'High' | 'Medium' | 'Low' | 'Planning'
export type TicketSort = 'newest' | 'oldest' | 'priority' | 'updated'

export const TICKET_STATUSES: TicketStatus[] = ['New', 'Open', 'Pending', 'Resolved', 'Closed']
export const LEVELS: Impact[] = ['High', 'Medium', 'Low']

export interface CurrentUser {
  id: string
  email: string
  displayName: string
  department: string | null
  roles: Role[]
}

export interface PersonRef {
  id: string
  displayName: string
}

export interface Category {
  id: number
  name: string
}

export interface TicketSummary {
  id: number
  reference: string
  title: string
  status: TicketStatus
  priority: Priority
  category: string
  requester: PersonRef
  assignee: PersonRef | null
  createdAt: string
  updatedAt: string
}

export interface TicketDetail {
  id: number
  reference: string
  title: string
  description: string
  status: TicketStatus
  impact: Impact
  urgency: Urgency
  priority: Priority
  category: Category
  affectedDevice: string | null
  department: string | null
  location: string | null
  requester: PersonRef
  assignee: PersonRef | null
  resolution: string | null
  createdAt: string
  updatedAt: string
  resolvedAt: string | null
  closedAt: string | null
  /** Send this back with any change, so the API can refuse edits based on a stale copy (409). */
  version: number
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
}

export interface TicketComment {
  id: number
  author: PersonRef
  /** The author is an agent or admin. */
  fromSupport: boolean
  /** Null once deleted. */
  body: string | null
  isInternal: boolean
  isDeleted: boolean
  createdAt: string
  editedAt: string | null
  canEdit: boolean
  canDelete: boolean
}

export interface TicketListQuery {
  status?: TicketStatus[]
  priority?: Priority[]
  categoryId?: number
  /** "me", "unassigned" or a user ID. */
  assignee?: string
  search?: string
  sort?: TicketSort
  page?: number
  pageSize?: number
}

export interface CreateTicketInput {
  title: string
  description: string
  categoryId: number
  urgency: Urgency
  affectedDevice?: string
  location?: string
  /** Agents only. */
  impact?: Impact
}

export interface UpdateTicketInput {
  version: number
  title?: string
  description?: string
  categoryId?: number
  impact?: Impact
  urgency?: Urgency
  /** An empty string clears it. */
  affectedDevice?: string
  location?: string
}
