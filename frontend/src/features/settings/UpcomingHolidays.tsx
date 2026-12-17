import { useState } from 'react'
import type { WorkingCalendar } from '../../api/types'
import { LoadError } from '../../components/LoadError'
import { holidayDate } from './format'
import { useCalendarHolidays } from './queries'

/** The next 12 months of bank holidays for this calendar, loaded the first time the list is opened. */
export function UpcomingHolidays({ calendar }: { calendar: WorkingCalendar }) {
  const [opened, setOpened] = useState(false)
  const holidays = useCalendarHolidays(calendar.id, opened)

  return (
    <details className="calendar-card__holidays" onToggle={(event) => event.currentTarget.open && setOpened(true)}>
      <summary>Upcoming bank holidays</summary>
      {!opened ? null : holidays.isPending ? (
        <p className="muted small" role="status">
          Loading bank holidays…
        </p>
      ) : holidays.isError ? (
        <LoadError what="bank holidays" onRetry={() => void holidays.refetch()} />
      ) : holidays.data.length === 0 ? (
        <p className="muted small">No bank holidays in the next 12 months.</p>
      ) : (
        <ul className="holiday-list" aria-label={`Bank holidays for ${calendar.name}`}>
          {holidays.data.map((holiday) => (
            <li key={holiday.date}>
              <time dateTime={holiday.date}>{holidayDate(holiday.date)}</time>
              <span>{holiday.title}</span>
            </li>
          ))}
        </ul>
      )}
    </details>
  )
}
