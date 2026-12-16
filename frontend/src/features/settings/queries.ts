import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Priority } from '../../api/types'
import { teamKeys } from '../teams/queries'
import { settingsApi, type CalendarInput, type SlaPolicy, type SlaPolicyInput, type WorkingCalendar } from './api'

export const settingsKeys = {
  policies: ['sla-policies'] as const,
  calendars: ['calendars'] as const,
  holidays: (calendarId: number) => ['calendars', calendarId, 'holidays'] as const,
}

/** The SLA targets for P1–P5, in priority order. Agents and admins only. */
export function useSlaPolicies() {
  return useQuery({ queryKey: settingsKeys.policies, queryFn: settingsApi.slaPolicies, staleTime: 60_000 })
}

/** Saves one priority's targets. The saved row replaces the cached one. */
export function useUpdateSlaPolicy(priority: Priority) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: SlaPolicyInput) => settingsApi.updateSlaPolicy(priority, input),
    onSuccess: (saved) => {
      queryClient.setQueryData<SlaPolicy[]>(settingsKeys.policies, (policies) =>
        policies?.map((policy) => (policy.priority === saved.priority ? saved : policy)),
      )
    },
  })
}

/** Every working calendar, oldest first. Agents and admins only. */
export function useCalendars(enabled = true) {
  return useQuery({ queryKey: settingsKeys.calendars, queryFn: settingsApi.calendars, enabled, staleTime: 60_000 })
}

/**
 * Runs a calendar change and keeps the cache in step. Teams refresh too, because each team shows the
 * name of the working hours it uses.
 */
function useCalendarMutation<TVariables>(mutate: (variables: TVariables) => Promise<WorkingCalendar>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: mutate,
    onSuccess: (saved) => {
      queryClient.setQueryData<WorkingCalendar[]>(settingsKeys.calendars, (calendars) => {
        if (!calendars) return calendars
        return calendars.some((calendar) => calendar.id === saved.id)
          ? calendars.map((calendar) => (calendar.id === saved.id ? saved : calendar))
          : [...calendars, saved]
      })
    },
    onSettled: (saved) => {
      void queryClient.invalidateQueries({ queryKey: settingsKeys.calendars, exact: true })
      void queryClient.invalidateQueries({ queryKey: teamKeys.all })
      // A new bank-holiday list changes which days show under the calendar.
      if (saved) void queryClient.invalidateQueries({ queryKey: settingsKeys.holidays(saved.id) })
    },
  })
}

export function useCreateCalendar() {
  return useCalendarMutation((input: CalendarInput) => settingsApi.createCalendar(input))
}

export function useUpdateCalendar(id: number) {
  return useCalendarMutation((input: Partial<CalendarInput>) => settingsApi.updateCalendar(id, input))
}

/** Bank holidays in the next 12 months for one calendar, fetched only when asked for. */
export function useCalendarHolidays(calendarId: number, enabled: boolean) {
  return useQuery({
    queryKey: settingsKeys.holidays(calendarId),
    queryFn: () => settingsApi.calendarHolidays(calendarId),
    enabled,
    staleTime: 60 * 60_000,
  })
}
