import type { SlaClockKind, SlaClockView, SlaState, TicketSla } from '../../api/types'

const MINUTE = 60_000

export const CLOCK_NAMES: Record<SlaClockKind, string> = {
  FirstResponse: 'First response',
  Resolution: 'Resolution',
}

/** Business-hours targets count only the ticket's team's working hours (Admin settings → Working hours). */
export const BUSINESS_HOURS_NOTE = "Counts the team's working hours only, excluding bank holidays."

/** "Thu 17 Dec, 14:00" (or "Mon 4 Jan 2027, 09:30" in another year), in the viewer's own time zone. */
export function dueLabel(iso: string, now: Date = new Date()): string {
  const date = new Date(iso)
  const parts = new Intl.DateTimeFormat('en-GB', {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(date)
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find((item) => item.type === type)?.value ?? ''
  const year = date.getFullYear() === now.getFullYear() ? '' : ` ${part('year')}`
  return `${part('weekday')} ${part('day')} ${part('month')}${year}, ${part('hour')}:${part('minute')}`
}

/** "14:00" when it's today, otherwise "Thu 17 Dec, 14:00". */
export function whenLabel(iso: string, now: Date = new Date()): string {
  const date = new Date(iso)
  return date.toDateString() === now.toDateString()
    ? date.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })
    : dueLabel(iso, now)
}

/** Wall-clock time left, compact for list rows: "45m", "1h 20m" (under 4 hours), "7h", "3d". */
export function shortCountdown(ms: number): string {
  const minutes = Math.max(0, Math.floor(ms / MINUTE))
  if (minutes < 60) return `${minutes}m`
  const hours = Math.floor(minutes / 60)
  if (hours < 4) return minutes % 60 ? `${hours}h ${minutes % 60}m` : `${hours}h`
  if (hours < 48) return `${hours}h`
  return `${Math.floor(hours / 24)}d`
}

/** Wall-clock time left, for the detail pane: "45m", "2h 15m", "3d 4h". */
export function countdown(ms: number): string {
  const minutes = Math.max(0, Math.floor(ms / MINUTE))
  if (minutes < 60) return `${minutes}m`
  const hours = Math.floor(minutes / 60)
  if (hours < 48) return minutes % 60 ? `${hours}h ${minutes % 60}m` : `${hours}h`
  const days = Math.floor(hours / 24)
  return hours % 24 ? `${days}d ${hours % 24}h` : `${days}d`
}

/** "Target: 4 working hours", "Target: 15 minutes, round the clock". Null when the target isn't shared (staff). */
export function targetLabel(clock: Pick<SlaClockView, 'targetMinutes' | 'usesBusinessHours'>): string | null {
  const { targetMinutes: minutes } = clock
  if (minutes === null) return null
  const hours = Math.floor(minutes / 60)
  const rest = minutes % 60
  const working = clock.usesBusinessHours ? 'working ' : ''
  let amount: string
  if (hours === 0) amount = `${minutes} ${working}minute${minutes === 1 ? '' : 's'}`
  else if (rest === 0) amount = `${hours} ${working}hour${hours === 1 ? '' : 's'}`
  else amount = `${hours}h ${rest}m${clock.usesBusinessHours ? ' of working time' : ''}`
  return clock.usesBusinessHours ? `Target: ${amount}` : `Target: ${amount}, round the clock`
}

/** Clocks that still need meeting, most urgent first. */
const UNMET_RANK: Partial<Record<SlaState, number>> = { Breached: 0, AtRisk: 1, Running: 2 }

export interface NamedClock {
  kind: SlaClockKind
  clock: SlaClockView
}

/** The ticket's clocks that exist (and that this person may see), first response first. */
export function namedClocks(sla: TicketSla | null | undefined): NamedClock[] {
  const clocks: NamedClock[] = []
  if (sla?.firstResponse) clocks.push({ kind: 'FirstResponse', clock: sla.firstResponse })
  if (sla?.resolution) clocks.push({ kind: 'Resolution', clock: sla.resolution })
  return clocks
}

/** The clock a list row should warn about: a breach first, then at risk, then whichever is due soonest. */
export function urgentClock(sla: TicketSla | null | undefined): NamedClock | null {
  const unmet = namedClocks(sla).filter(({ clock }) => UNMET_RANK[clock.state] !== undefined)
  unmet.sort((a, b) => {
    const rank = UNMET_RANK[a.clock.state]! - UNMET_RANK[b.clock.state]!
    if (rank !== 0) return rank
    return dueTime(a.clock) - dueTime(b.clock)
  })
  return unmet[0] ?? null
}

function dueTime(clock: SlaClockView): number {
  return clock.dueAt ? new Date(clock.dueAt).getTime() : Number.POSITIVE_INFINITY
}

export type ChipTone = 'breached' | 'risk' | 'ok'

export interface SlaChipContent {
  tone: ChipTone
  /** Short text on the chip. */
  text: string
  /** The full sentence for screen readers. */
  spoken: string
  /** Tooltip with the exact due time. */
  title: string | undefined
}

/** What a list row's chip says about its most urgent clock, or null when nothing is outstanding. */
export function chipContent(sla: TicketSla | null | undefined, now: Date = new Date()): SlaChipContent | null {
  const urgent = urgentClock(sla)
  if (!urgent) return null
  const { kind, clock } = urgent
  const name = CLOCK_NAMES[kind]
  const due = clock.dueAt ? dueLabel(clock.dueAt, now) : null
  const left = clock.dueAt ? new Date(clock.dueAt).getTime() - now.getTime() : null
  const title = due ? `${name} due ${due}` : undefined

  if (clock.state === 'Breached') {
    return { tone: 'breached', text: 'Breached', spoken: `${name} target breached`, title: due ? `${name} was due ${due}` : undefined }
  }
  if (left !== null && left <= 0) {
    return { tone: 'breached', text: 'Overdue', spoken: `${name} overdue, was due ${due}`, title }
  }
  if (clock.state === 'AtRisk') {
    return left === null
      ? { tone: 'risk', text: 'At risk', spoken: `${name} at risk`, title }
      : {
          tone: 'risk',
          text: `At risk · ${shortCountdown(left)}`,
          spoken: `${name} at risk, due in ${shortCountdown(left)}, ${due}`,
          title,
        }
  }
  if (left === null) return null
  return { tone: 'ok', text: `Due ${shortCountdown(left)}`, spoken: `${name} due in ${shortCountdown(left)}, ${due}`, title }
}

export const STATE_LABELS: Record<SlaState, string> = {
  Running: 'On track',
  AtRisk: 'At risk',
  Breached: 'Breached',
  Met: 'Met',
  Paused: 'Paused',
  Stopped: 'Stopped',
}

/** The agent-facing line under a clock's state in the detail pane. */
export function clockDetail(clock: SlaClockView, now: Date = new Date()): string {
  switch (clock.state) {
    case 'Running':
    case 'AtRisk': {
      if (!clock.dueAt) return 'Counting'
      const left = new Date(clock.dueAt).getTime() - now.getTime()
      return `Due ${dueLabel(clock.dueAt, now)} · ${left > 0 ? `${countdown(left)} left` : 'overdue'}`
    }
    case 'Breached': {
      const at = clock.breachedAt ?? clock.dueAt
      return at ? `Breached at ${whenLabel(at, now)}` : 'Breached'
    }
    case 'Met': {
      const met = clock.metAt ? `Met at ${whenLabel(clock.metAt, now)}` : 'Met'
      return clock.breachedAt ? `${met}, after the target (breached at ${whenLabel(clock.breachedAt, now)})` : met
    }
    case 'Paused':
      return 'Paused while waiting for the requester'
    case 'Stopped':
      return 'No longer counting: the ticket was closed'
  }
}

/** A met clock that had already breached reads "Met late". */
export function stateLabel(clock: SlaClockView): string {
  return clock.state === 'Met' && clock.breachedAt ? 'Met late' : STATE_LABELS[clock.state]
}

/**
 * The one friendly line staff see about when their ticket should be fixed. Never mentions breaches:
 * once the due time has passed it just says the work goes on. Null when there's nothing worth saying.
 */
export function staffLine(clock: SlaClockView | null | undefined, now: Date = new Date()): string | null {
  if (!clock) return null
  switch (clock.state) {
    case 'Paused':
      return 'Paused while we wait for your reply'
    case 'Met':
      return 'Fixed'
    case 'Stopped':
      return null
    case 'Running':
    case 'AtRisk':
    case 'Breached':
      if (clock.dueAt && new Date(clock.dueAt).getTime() > now.getTime()) {
        return `We aim to fix this by ${dueLabel(clock.dueAt, now)}`
      }
      return "We're still working on this. Thanks for your patience."
  }
}
