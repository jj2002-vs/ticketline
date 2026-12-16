import { screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../api/client'
import { adminUser } from '../../test/fixtures'
import { renderApp } from '../../test/render'
import { makeCalendar, makeHoliday } from '../../test/settingsFixtures'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
vi.mock('./api', async () => ({ settingsApi: (await import('../../test/settingsFixtures')).createMockSettingsApi() }))
import { settingsApi } from './api'

const uk = makeCalendar()
const glasgow = makeCalendar({
  id: 101,
  name: 'Glasgow office',
  holidayDivision: 'scotland',
  workDays: 'Weekdays, Saturday',
  opensAt: '08:30',
  closesAt: '16:30',
  teamCount: 1,
})
const tokyo = makeCalendar({ id: 102, name: 'Tokyo desk', timeZoneId: 'Asia/Tokyo', teamCount: 0 })

beforeEach(() => {
  vi.mocked(settingsApi.calendars).mockResolvedValue([uk, glasgow, tokyo])
  vi.mocked(settingsApi.calendarHolidays).mockResolvedValue([])
})

async function openPage() {
  const utils = renderApp('/admin/calendars', { user: adminUser })
  await screen.findByRole('region', { name: 'UK – England & Wales' })
  return utils
}

function card(name: string) {
  return screen.getByRole('region', { name })
}

function addForm() {
  return screen.getByRole('form', { name: 'Add working hours' })
}

function days(scope: HTMLElement) {
  return within(within(scope).getByRole('group', { name: 'Working days' }))
}

describe('CalendarsPage', () => {
  it('shows each set of working hours with its summary and the teams using it', async () => {
    await openPage()

    expect(screen.getByText(/Tickets already being timed keep the due times they have/)).toBeInTheDocument()

    const ukCard = card('UK – England & Wales')
    expect(within(ukCard).getByText('Mon–Fri, 09:00–17:00 · London (UK) · England and Wales bank holidays')).toBeInTheDocument()
    expect(within(ukCard).getByText('Used by 3 teams')).toBeInTheDocument()
    expect(within(card('Glasgow office')).getByText('Used by 1 team')).toBeInTheDocument()
    expect(within(card('Tokyo desk')).getByText('Not used by any team yet')).toBeInTheDocument()

    const edit = within(card('Glasgow office')).getByRole('form', { name: 'Edit Glasgow office' })
    expect(within(edit).getByRole('textbox', { name: 'Name' })).toHaveValue('Glasgow office')
    expect(within(edit).getByRole('combobox', { name: 'Time zone' })).toHaveValue('Europe/London')
    expect(within(edit).getByRole('combobox', { name: 'Bank holidays' })).toHaveValue('scotland')
    expect(days(edit).getAllByRole('checkbox').filter((box) => (box as HTMLInputElement).checked).map((box) => box.getAttribute('aria-label'))).toEqual([
      'Monday',
      'Tuesday',
      'Wednesday',
      'Thursday',
      'Friday',
      'Saturday',
    ])
    expect(within(edit).getByLabelText('Opens')).toHaveValue('08:30')
    expect(within(edit).getByLabelText('Closes')).toHaveValue('16:30')
    expect(within(edit).getByRole('button', { name: 'Save' })).toBeDisabled()

    // A zone that isn't in the usual list stays selectable.
    expect(within(card('Tokyo desk')).getByRole('combobox', { name: 'Time zone' })).toHaveValue('Asia/Tokyo')
  })

  it('saves only the fields that changed', async () => {
    const updated = { ...glasgow, workDays: 'Weekdays', closesAt: '17:30' }
    vi.mocked(settingsApi.updateCalendar).mockResolvedValue(updated)
    vi.mocked(settingsApi.calendars).mockResolvedValueOnce([uk, glasgow, tokyo]).mockResolvedValue([uk, updated, tokyo])
    const { user } = await openPage()
    const edit = within(card('Glasgow office')).getByRole('form', { name: 'Edit Glasgow office' })

    await user.click(days(edit).getByRole('checkbox', { name: 'Saturday' }))
    await user.clear(within(edit).getByLabelText('Closes'))
    await user.type(within(edit).getByLabelText('Closes'), '17:30')
    await user.click(within(edit).getByRole('button', { name: 'Save' }))

    expect(settingsApi.updateCalendar).toHaveBeenCalledWith(101, { workDays: 'Weekdays', closesAt: '17:30' })
    expect(await within(edit).findByRole('status')).toHaveTextContent('Saved.')
    expect(within(card('Glasgow office')).getByText('Mon–Fri, 08:30–17:30 · London (UK) · Scotland bank holidays')).toBeInTheDocument()
    expect(within(edit).getByRole('button', { name: 'Save' })).toBeDisabled()
  })

  it('checks hours and days before saving', async () => {
    const { user } = await openPage()
    const edit = within(card('UK – England & Wales')).getByRole('form', { name: 'Edit UK – England & Wales' })

    for (const day of ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday']) {
      await user.click(days(edit).getByRole('checkbox', { name: day }))
    }
    await user.clear(within(edit).getByLabelText('Opens'))
    await user.type(within(edit).getByLabelText('Opens'), '18:00')
    await user.click(within(edit).getByRole('button', { name: 'Save' }))

    expect(settingsApi.updateCalendar).not.toHaveBeenCalled()
    expect(within(edit).getByRole('group', { name: 'Working days' })).toHaveAccessibleDescription('Choose at least one working day.')
    expect(within(edit).getByLabelText('Closes')).toHaveAccessibleDescription('Closing time has to be after opening time.')
  })

  it('adds working hours with sensible defaults and clears the form', async () => {
    const belfast = makeCalendar({ id: 103, name: 'Belfast', holidayDivision: 'northern-ireland', teamCount: 0 })
    vi.mocked(settingsApi.createCalendar).mockResolvedValue(belfast)
    vi.mocked(settingsApi.calendars).mockResolvedValueOnce([uk, glasgow, tokyo]).mockResolvedValue([uk, glasgow, tokyo, belfast])
    const { user } = await openPage()
    const form = addForm()

    expect(within(form).getByRole('combobox', { name: 'Time zone' })).toHaveValue('Europe/London')
    expect(within(form).getByLabelText('Opens')).toHaveValue('09:00')
    await user.type(within(form).getByRole('textbox', { name: 'Name' }), '  Belfast ')
    await user.selectOptions(within(form).getByRole('combobox', { name: 'Bank holidays' }), 'Northern Ireland')
    await user.click(within(form).getByRole('button', { name: 'Add working hours' }))

    expect(settingsApi.createCalendar).toHaveBeenCalledWith({
      name: 'Belfast',
      timeZoneId: 'Europe/London',
      holidayDivision: 'northern-ireland',
      workDays: 'Weekdays',
      opensAt: '09:00',
      closesAt: '17:00',
    })
    expect(await within(form).findByRole('status')).toHaveTextContent('Added Belfast.')
    expect(within(form).getByRole('textbox', { name: 'Name' })).toHaveValue('')
    expect(within(form).getByRole('combobox', { name: 'Bank holidays' })).toHaveValue('england-and-wales')
    expect(await screen.findByRole('region', { name: 'Belfast' })).toBeInTheDocument()
  })

  it('asks for a name, and shows a clash on the name field', async () => {
    vi.mocked(settingsApi.createCalendar).mockRejectedValue(
      new ApiError(409, 'That name is already used', 'There are already working hours called "Tokyo desk". Choose another name.'),
    )
    const { user } = await openPage()
    const form = addForm()
    const name = within(form).getByRole('textbox', { name: 'Name' })

    await user.click(within(form).getByRole('button', { name: 'Add working hours' }))
    expect(name).toHaveAccessibleDescription('Give these working hours a name.')
    expect(settingsApi.createCalendar).not.toHaveBeenCalled()

    await user.type(name, 'Tokyo desk')
    await user.click(within(form).getByRole('button', { name: 'Add working hours' }))
    await waitFor(() =>
      expect(name).toHaveAccessibleDescription('There are already working hours called "Tokyo desk". Choose another name.'),
    )
    expect(name).toHaveAttribute('aria-invalid', 'true')
  })

  it('loads upcoming bank holidays only when the list is opened', async () => {
    vi.mocked(settingsApi.calendarHolidays).mockResolvedValue([
      makeHoliday(),
      makeHoliday({ date: '2026-12-28', title: 'Boxing Day (substitute day)' }),
    ])
    const { user } = await openPage()
    const glasgowCard = card('Glasgow office')
    expect(settingsApi.calendarHolidays).not.toHaveBeenCalled()

    await user.click(within(glasgowCard).getByText('Upcoming bank holidays'))

    const list = await within(glasgowCard).findByRole('list', { name: 'Bank holidays for Glasgow office' })
    expect(settingsApi.calendarHolidays).toHaveBeenCalledWith(101)
    expect(within(list).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Fri 25 Dec 2026Christmas Day',
      'Mon 28 Dec 2026Boxing Day (substitute day)',
    ])
  })

  it('says when there are no bank holidays coming up', async () => {
    const { user } = await openPage()
    const tokyoCard = card('Tokyo desk')

    await user.click(within(tokyoCard).getByText('Upcoming bank holidays'))

    expect(await within(tokyoCard).findByText('No bank holidays in the next 12 months.')).toBeInTheDocument()
  })
})
