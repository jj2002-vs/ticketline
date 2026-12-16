import { vi } from 'vitest'
import type { Holiday, SlaPolicy, WorkingCalendar, settingsApi as realSettingsApi } from '../features/settings/api'

/** The seeded targets: business hours, flagged at 75%. */
export const seededPolicies: SlaPolicy[] = [
  { priority: 'Critical', priorityLabel: 'P1 Critical', firstResponseMinutes: 15, resolutionMinutes: 240, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'High', priorityLabel: 'P2 High', firstResponseMinutes: 60, resolutionMinutes: 480, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'Medium', priorityLabel: 'P3 Medium', firstResponseMinutes: 240, resolutionMinutes: 1440, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'Low', priorityLabel: 'P4 Low', firstResponseMinutes: 480, resolutionMinutes: 2880, usesBusinessHours: true, atRiskPercent: 75 },
  { priority: 'Planning', priorityLabel: 'P5 Planning', firstResponseMinutes: 960, resolutionMinutes: 4800, usesBusinessHours: true, atRiskPercent: 75 },
]

export function makeCalendar(overrides: Partial<WorkingCalendar> = {}): WorkingCalendar {
  return {
    id: 1,
    name: 'UK – England & Wales',
    timeZoneId: 'Europe/London',
    holidayDivision: 'england-and-wales',
    workDays: 'Weekdays',
    opensAt: '09:00',
    closesAt: '17:00',
    teamCount: 3,
    ...overrides,
  }
}

export function makeHoliday(overrides: Partial<Holiday> = {}): Holiday {
  return { date: '2026-12-25', title: 'Christmas Day', source: 'GovUk', ...overrides }
}

/**
 * A stand-in for `settingsApi` where every call is a vi.fn with a harmless default:
 *
 *   vi.mock('../settings/api', async () => ({ settingsApi: (await import('../../test/settingsFixtures')).createMockSettingsApi() }))
 */
export function createMockSettingsApi(): typeof realSettingsApi {
  return {
    slaPolicies: vi.fn().mockResolvedValue(seededPolicies),
    updateSlaPolicy: vi.fn(),
    calendars: vi.fn().mockResolvedValue([makeCalendar()]),
    createCalendar: vi.fn(),
    updateCalendar: vi.fn(),
    calendarHolidays: vi.fn().mockResolvedValue([]),
  }
}
