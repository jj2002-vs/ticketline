import { dateTime } from '../../../components/labels'

/** "just now", "12 minutes ago", "3 hours ago", "2 days ago", then "on 16 Dec, 09:14". */
export function timeAgo(iso: string, now: Date = new Date()): string {
  const minutes = Math.floor((now.getTime() - new Date(iso).getTime()) / 60_000)
  if (minutes < 1) return 'just now'
  if (minutes < 60) return `${minutes} minute${minutes === 1 ? '' : 's'} ago`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return `${hours} hour${hours === 1 ? '' : 's'} ago`
  const days = Math.floor(hours / 24)
  if (days < 7) return `${days} day${days === 1 ? '' : 's'} ago`
  return `on ${dateTime(iso, now)}`
}

/** First name for friendly labels, e.g. "Reply to Priya". */
export function firstName(displayName: string): string {
  return displayName.trim().split(/\s+/)[0] ?? displayName
}

/** Resolved tickets close themselves this long after resolving (matches TicketWorkflow.AutoCloseAfter). */
export const AUTO_CLOSE_DAYS = 7

export function autoCloseDate(resolvedAt: string): string {
  return new Date(new Date(resolvedAt).getTime() + AUTO_CLOSE_DAYS * 24 * 60 * 60_000).toISOString()
}
