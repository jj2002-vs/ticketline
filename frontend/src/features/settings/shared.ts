import { ApiError } from '../../api/client'

/** The working hours every new team starts with: UK – England & Wales, Mon–Fri 09:00–17:00. */
export const DEFAULT_CALENDAR_ID = 1

export const OFFLINE = "Couldn't reach Ticketline. Check your connection and try again."

export function messageFor(error: unknown): string {
  return error instanceof ApiError ? error.summary : OFFLINE
}
