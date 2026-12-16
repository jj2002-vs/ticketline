import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../api/client'
import { adminUser } from '../../test/fixtures'
import { renderApp } from '../../test/render'
import { makeCalendar, seededPolicies } from '../../test/settingsFixtures'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
vi.mock('./api', async () => ({ settingsApi: (await import('../../test/settingsFixtures')).createMockSettingsApi() }))
import { settingsApi } from './api'

async function openPage() {
  const utils = renderApp('/admin/sla', { user: adminUser })
  await screen.findByRole('form', { name: 'P1 Critical' })
  return utils
}

function row(name: string) {
  return screen.getByRole('form', { name })
}

function part(form: HTMLElement, legend: string, unit: 'Hours' | 'Minutes') {
  return within(within(form).getByRole('group', { name: legend })).getByRole('textbox', { name: unit })
}

describe('SlaTargetsPage', () => {
  it('lists every priority with its targets and says changes only affect new tickets', async () => {
    await openPage()

    const main = screen.getByRole('main', { name: 'SLA targets' })
    expect(within(main).getByText('Changes apply to tickets created after you save. Existing tickets keep their targets.')).toBeInTheDocument()
    expect(within(main).getAllByRole('form').map((form) => within(form).getByRole('heading').textContent)).toEqual([
      'P1 Critical',
      'P2 High',
      'P3 Medium',
      'P4 Low',
      'P5 Planning',
    ])

    const p1 = row('P1 Critical')
    expect(part(p1, 'First response', 'Hours')).toHaveValue('0')
    expect(part(p1, 'First response', 'Minutes')).toHaveValue('15')
    expect(part(p1, 'Resolution', 'Hours')).toHaveValue('4')
    expect(part(p1, 'Resolution', 'Minutes')).toHaveValue('0')
    expect(within(p1).getByRole('combobox', { name: 'Counts' })).toHaveValue('business')
    expect(within(p1).getByRole('textbox', { name: 'At risk at' })).toHaveValue('75')
    expect(within(p1).getByRole('button', { name: 'Save' })).toBeDisabled()

    // Hints use the default working hours (8h a day) to show roughly how long a target is.
    expect(within(p1).getByRole('group', { name: 'First response' })).toHaveAccessibleDescription('15m of working time')
    expect(within(row('P5 Planning')).getByRole('group', { name: 'Resolution' })).toHaveAccessibleDescription(
      '80h of working time, about 10 working days',
    )
  })

  it('saves a changed row and confirms it', async () => {
    vi.mocked(settingsApi.updateSlaPolicy).mockResolvedValue({
      ...seededPolicies[1]!,
      firstResponseMinutes: 90,
      usesBusinessHours: false,
      atRiskPercent: 80,
    })
    const { user } = await openPage()
    const p2 = row('P2 High')

    await user.clear(part(p2, 'First response', 'Hours'))
    await user.type(part(p2, 'First response', 'Hours'), '1')
    await user.clear(part(p2, 'First response', 'Minutes'))
    await user.type(part(p2, 'First response', 'Minutes'), '30')
    await user.selectOptions(within(p2).getByRole('combobox', { name: 'Counts' }), '24/7')
    await user.clear(within(p2).getByRole('textbox', { name: 'At risk at' }))
    await user.type(within(p2).getByRole('textbox', { name: 'At risk at' }), '80')
    expect(within(p2).getByRole('group', { name: 'First response' })).toHaveAccessibleDescription('1h 30m round the clock')
    await user.click(within(p2).getByRole('button', { name: 'Save' }))

    expect(settingsApi.updateSlaPolicy).toHaveBeenCalledWith('High', {
      firstResponseMinutes: 90,
      resolutionMinutes: 480,
      usesBusinessHours: false,
      atRiskPercent: 80,
    })
    expect(await within(p2).findByRole('status')).toHaveTextContent('Saved. New P2 High tickets use these targets.')
    expect(within(p2).getByRole('button', { name: 'Save' })).toBeDisabled()
    expect(within(p2).getByRole('combobox', { name: 'Counts' })).toHaveValue('always')
  })

  it('checks a row before sending it', async () => {
    const { user } = await openPage()
    const p3 = row('P3 Medium')

    await user.clear(part(p3, 'First response', 'Hours'))
    await user.type(part(p3, 'First response', 'Hours'), '30')
    await user.clear(within(p3).getByRole('textbox', { name: 'At risk at' }))
    await user.type(within(p3).getByRole('textbox', { name: 'At risk at' }), '99')
    await user.click(within(p3).getByRole('button', { name: 'Save' }))

    expect(settingsApi.updateSlaPolicy).not.toHaveBeenCalled()
    expect(within(p3).getByRole('group', { name: 'First response' })).toHaveAccessibleDescription(
      "The first response target can't be longer than the resolution target.",
    )
    expect(part(p3, 'First response', 'Hours')).toHaveAttribute('aria-invalid', 'true')
    expect(within(p3).getByRole('textbox', { name: 'At risk at' })).toHaveAccessibleDescription(
      'Use a whole percentage from 50 to 95.',
    )
  })

  it("shows the server's field messages, and a plain message when it can't be reached", async () => {
    vi.mocked(settingsApi.updateSlaPolicy)
      .mockRejectedValueOnce(
        new ApiError(400, 'One or more validation errors occurred.', undefined, {
          resolutionMinutes: ['Use a target from 5 minutes to 90 days.'],
        }),
      )
      .mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { user } = await openPage()
    const p4 = row('P4 Low')

    await user.type(part(p4, 'Resolution', 'Minutes'), '5')
    await user.click(within(p4).getByRole('button', { name: 'Save' }))
    expect(await within(p4).findByText('Use a target from 5 minutes to 90 days.')).toBeInTheDocument()
    expect(within(p4).getByRole('group', { name: 'Resolution' })).toHaveAccessibleDescription(
      'Use a target from 5 minutes to 90 days.',
    )

    await user.click(within(p4).getByRole('button', { name: 'Save' }))
    expect(await within(p4).findByRole('alert')).toHaveTextContent("Couldn't reach Ticketline.")
    expect(within(p4).getByRole('button', { name: 'Save' })).toBeEnabled()
  })

  it('offers a retry when the targets fail to load', async () => {
    vi.mocked(settingsApi.slaPolicies).mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { user } = renderApp('/admin/sla', { user: adminUser })

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Couldn't load SLA targets.")
    await user.click(within(alert).getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('form', { name: 'P1 Critical' })).toBeInTheDocument()
  })

  it('uses the default working hours for the working-day hint', async () => {
    vi.mocked(settingsApi.calendars).mockResolvedValue([makeCalendar({ opensAt: '08:00', closesAt: '18:00' })])
    await openPage()

    await waitFor(() =>
      expect(within(row('P5 Planning')).getByRole('group', { name: 'Resolution' })).toHaveAccessibleDescription(
        '80h of working time, about 8 working days',
      ),
    )
  })
})
