import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { makeClock } from '../../test/fixtures'
import {
  chipContent,
  clockDetail,
  countdown,
  dueLabel,
  shortCountdown,
  staffLine,
  stateLabel,
  targetLabel,
  urgentClock,
  whenLabel,
} from './sla'

// Times are built in local time, so the expected labels hold in any time zone.
const at = (hours: number, minutes = 0, day = 17) => new Date(2026, 11, day, hours, minutes).toISOString()
const NOW = new Date(2026, 11, 17, 10, 0) // Thursday 17 December 2026, 10:00

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(NOW)
})

afterEach(() => {
  vi.useRealTimers()
})

describe('time labels', () => {
  it('names the due day and time, adding the year only when it differs', () => {
    expect(dueLabel(at(14), NOW)).toBe('Thu 17 Dec, 14:00')
    expect(dueLabel(new Date(2027, 0, 4, 9, 30).toISOString(), NOW)).toBe('Mon 4 Jan 2027, 09:30')
  })

  it('gives just the time for today', () => {
    expect(whenLabel(at(9, 23), NOW)).toBe('09:23')
    expect(whenLabel(at(9, 23, 16), NOW)).toBe('Wed 16 Dec, 09:23')
  })

  it.each([
    [45, '45m'],
    [80, '1h 20m'],
    [180, '3h'],
    [7 * 60 + 40, '7h'],
    [50 * 60, '2d'],
    [-5, '0m'],
  ])('shortens %i minutes to %s for list rows', (minutes, label) => {
    expect(shortCountdown(minutes * 60_000)).toBe(label)
  })

  it.each([
    [45, '45m'],
    [135, '2h 15m'],
    [240, '4h'],
    [76 * 60, '3d 4h'],
    [72 * 60, '3d'],
  ])('counts down %i minutes as %s in the detail pane', (minutes, label) => {
    expect(countdown(minutes * 60_000)).toBe(label)
  })

  it.each([
    [240, true, 'Target: 4 working hours'],
    [60, true, 'Target: 1 working hour'],
    [90, true, 'Target: 1h 30m of working time'],
    [15, false, 'Target: 15 minutes, round the clock'],
    [1440, false, 'Target: 24 hours, round the clock'],
  ])('describes a %i-minute target (business hours: %s)', (targetMinutes, usesBusinessHours, label) => {
    expect(targetLabel({ targetMinutes, usesBusinessHours })).toBe(label)
  })

  it('has no target label when the target is not shared', () => {
    expect(targetLabel({ targetMinutes: null, usesBusinessHours: null })).toBeNull()
  })
})

describe('urgentClock', () => {
  it('puts a breach before a clock at risk, and at risk before one that is just running', () => {
    expect(
      urgentClock({ firstResponse: makeClock({ state: 'AtRisk', dueAt: at(10, 30) }), resolution: makeClock({ state: 'Breached' }) })
        ?.kind,
    ).toBe('Resolution')
    expect(
      urgentClock({ firstResponse: makeClock({ state: 'Running', dueAt: at(10, 30) }), resolution: makeClock({ state: 'AtRisk', dueAt: at(16) }) })
        ?.kind,
    ).toBe('Resolution')
  })

  it('picks whichever running clock is due first', () => {
    expect(
      urgentClock({ firstResponse: makeClock({ dueAt: at(15) }), resolution: makeClock({ dueAt: at(12) }) })?.kind,
    ).toBe('Resolution')
  })

  it('ignores clocks that are met, paused or stopped', () => {
    expect(urgentClock({ firstResponse: makeClock({ state: 'Met' }), resolution: makeClock({ state: 'Paused', dueAt: null }) })).toBeNull()
    expect(urgentClock({ firstResponse: null, resolution: makeClock({ state: 'Stopped' }) })).toBeNull()
    expect(urgentClock(undefined)).toBeNull()
  })
})

describe('chipContent', () => {
  it('says "Breached" in red, and which target', () => {
    expect(chipContent({ firstResponse: makeClock({ state: 'Breached', dueAt: at(9) }), resolution: null }, NOW)).toEqual({
      tone: 'breached',
      text: 'Breached',
      spoken: 'First response target breached',
      title: 'First response was due Thu 17 Dec, 09:00',
    })
  })

  it('counts down a clock at risk', () => {
    expect(chipContent({ firstResponse: null, resolution: makeClock({ state: 'AtRisk', dueAt: at(11, 20) }) }, NOW)).toEqual({
      tone: 'risk',
      text: 'At risk · 1h 20m',
      spoken: 'Resolution at risk, due in 1h 20m, Thu 17 Dec, 11:20',
      title: 'Resolution due Thu 17 Dec, 11:20',
    })
  })

  it('shows how long is left on a running clock', () => {
    const chip = chipContent({ firstResponse: null, resolution: makeClock({ dueAt: at(13) }) }, NOW)
    expect(chip).toMatchObject({ tone: 'ok', text: 'Due 3h', spoken: 'Resolution due in 3h, Thu 17 Dec, 13:00' })
  })

  it('calls a clock past its due time overdue even before the server flags it', () => {
    expect(chipContent({ firstResponse: makeClock({ dueAt: at(9, 59) }), resolution: null }, NOW)).toMatchObject({
      tone: 'breached',
      text: 'Overdue',
    })
  })

  it('shows nothing once every target is met', () => {
    expect(chipContent({ firstResponse: makeClock({ state: 'Met' }), resolution: makeClock({ state: 'Met' }) }, NOW)).toBeNull()
  })
})

describe('clockDetail', () => {
  it.each([
    [makeClock({ state: 'Running', dueAt: at(12, 15) }), 'Due Thu 17 Dec, 12:15 · 2h 15m left'],
    [makeClock({ state: 'AtRisk', dueAt: at(9, 50) }), 'Due Thu 17 Dec, 09:50 · overdue'],
    [makeClock({ state: 'Breached', breachedAt: at(9, 45) }), 'Breached at 09:45'],
    [makeClock({ state: 'Met', metAt: at(9, 23) }), 'Met at 09:23'],
    [makeClock({ state: 'Met', metAt: at(9, 50), breachedAt: at(9, 30) }), 'Met at 09:50, after the target (breached at 09:30)'],
    [makeClock({ state: 'Paused', dueAt: null }), 'Paused while waiting for the requester'],
    [makeClock({ state: 'Stopped' }), 'No longer counting: the ticket was closed'],
  ])('describes %#', (clock, text) => {
    expect(clockDetail(clock, NOW)).toBe(text)
  })

  it('calls a late answer "Met late"', () => {
    expect(stateLabel(makeClock({ state: 'Met', breachedAt: at(9) }))).toBe('Met late')
    expect(stateLabel(makeClock({ state: 'Running' }))).toBe('On track')
  })
})

describe('staffLine', () => {
  it('gives the target time while the work is on', () => {
    expect(staffLine(makeClock({ state: 'Running', dueAt: at(14) }), NOW)).toBe('We aim to fix this by Thu 17 Dec, 14:00')
    expect(staffLine(makeClock({ state: 'AtRisk', dueAt: at(14) }), NOW)).toBe('We aim to fix this by Thu 17 Dec, 14:00')
  })

  it('never mentions a breach, even once the time has passed', () => {
    const line = staffLine(makeClock({ state: 'Breached', dueAt: at(9) }), NOW)
    expect(line).toBe("We're still working on this. Thanks for your patience.")
    expect(line).not.toMatch(/breach|miss|late|overdue/i)
  })

  it('explains a pause and confirms a fix', () => {
    expect(staffLine(makeClock({ state: 'Paused', dueAt: null }), NOW)).toBe('Paused while we wait for your reply')
    expect(staffLine(makeClock({ state: 'Met' }), NOW)).toBe('Fixed')
  })

  it('says nothing when the clock stopped or there is none', () => {
    expect(staffLine(makeClock({ state: 'Stopped' }), NOW)).toBeNull()
    expect(staffLine(null, NOW)).toBeNull()
  })
})
