import { describe, expect, it } from 'vitest'
import { makeCalendar } from '../../test/settingsFixtures'
import {
  describeCalendar,
  describeTarget,
  describeWorkDays,
  formatDuration,
  formatWorkDays,
  holidayDate,
  parseWorkDays,
  workingDayMinutes,
} from './format'

describe('work days', () => {
  it.each([
    ['Weekdays', ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday']],
    ['Weekdays, Saturday', ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']],
    ['Saturday, Sunday', ['Saturday', 'Sunday']],
    ['Monday, Wednesday', ['Monday', 'Wednesday']],
    ['weekdays,sunday', ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Sunday']],
    ['', []],
  ])('reads %j', (value, days) => {
    expect(parseWorkDays(value)).toEqual(days)
  })

  it.each([
    [['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'], 'Weekdays'],
    [['Saturday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'], 'Weekdays, Saturday'],
    [['Sunday', 'Saturday'], 'Saturday, Sunday'],
    [['Monday', 'Tuesday', 'Wednesday', 'Thursday'], 'Monday, Tuesday, Wednesday, Thursday'],
    [[], ''],
  ] as const)('writes %j as the server names', (days, value) => {
    expect(formatWorkDays(days)).toBe(value)
  })

  it.each([
    ['Weekdays', 'Mon–Fri'],
    ['Weekdays, Saturday', 'Mon–Sat'],
    ['Weekdays, Saturday, Sunday', 'Every day'],
    ['Saturday, Sunday', 'Sat, Sun'],
    ['Monday, Wednesday, Friday', 'Mon, Wed, Fri'],
    ['Monday, Tuesday, Wednesday, Saturday', 'Mon–Wed, Sat'],
    ['', 'No working days'],
  ])('describes %j as %j', (value, text) => {
    expect(describeWorkDays(value)).toBe(text)
  })
})

describe('calendars', () => {
  it('sums up a calendar in one line', () => {
    expect(describeCalendar(makeCalendar())).toBe('Mon–Fri, 09:00–17:00 · London (UK) · England and Wales bank holidays')
    expect(
      describeCalendar(makeCalendar({ timeZoneId: 'Asia/Tokyo', holidayDivision: 'scotland', workDays: 'Weekdays, Saturday' })),
    ).toBe('Mon–Sat, 09:00–17:00 · Asia/Tokyo · Scotland bank holidays')
  })

  it("counts a working day's minutes", () => {
    expect(workingDayMinutes(makeCalendar())).toBe(480)
    expect(workingDayMinutes(makeCalendar({ opensAt: '08:30', closesAt: '18:00' }))).toBe(570)
    expect(workingDayMinutes(makeCalendar({ opensAt: 'nonsense' }))).toBe(0)
    expect(workingDayMinutes(undefined)).toBe(0)
  })

  it('shows holiday dates the same in any time zone', () => {
    expect(holidayDate('2026-12-25')).toBe('Fri 25 Dec 2026')
    expect(holidayDate('2027-01-01')).toBe('Fri 1 Jan 2027')
  })
})

describe('targets', () => {
  it.each([
    [15, '15m'],
    [60, '1h'],
    [90, '1h 30m'],
    [4800, '80h'],
  ])('formats %i minutes as %s', (minutes, text) => {
    expect(formatDuration(minutes)).toBe(text)
  })

  it('says whether a target counts working time and roughly how many working days it is', () => {
    expect(describeTarget(240, true, 480)).toBe('4h of working time')
    expect(describeTarget(480, true, 480)).toBe('8h of working time, about 1 working day')
    expect(describeTarget(4800, true, 480)).toBe('80h of working time, about 10 working days')
    expect(describeTarget(1200, true, 480)).toBe('20h of working time, about 2.5 working days')
    expect(describeTarget(1440, true, 0)).toBe('24h of working time')
    expect(describeTarget(240, false, 480)).toBe('4h round the clock')
  })
})
