import { screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../api/client'
import { adminUser, agentUser, makeMember, makeTeam, staffUser } from '../../test/fixtures'
import { renderApp } from '../../test/render'
import { makeCalendar } from '../../test/settingsFixtures'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
vi.mock('../settings/api', async () => ({ settingsApi: (await import('../../test/settingsFixtures')).createMockSettingsApi() }))
import { api } from '../../api/endpoints'
import { settingsApi } from '../settings/api'

const serviceDesk = makeTeam()
const desktop = makeTeam({
  id: 2,
  name: 'Desktop Support',
  lead: null,
  members: [makeMember(), makeMember({ id: 'agent-3', displayName: 'Jo Park', isActive: false })],
  openTickets: 1,
})
const retired = makeTeam({ id: 4, name: 'Old Team', isActive: false, lead: null, members: [], openTickets: 0 })

beforeEach(() => {
  vi.mocked(api.teams).mockResolvedValue([serviceDesk, desktop, retired])
  vi.mocked(settingsApi.calendars).mockResolvedValue([makeCalendar()])
  vi.mocked(api.agents).mockResolvedValue([
    { id: 'agent-1', displayName: 'Tom Reid' },
    { id: 'admin-1', displayName: 'Alex Morgan' },
    { id: 'agent-2', displayName: 'Sam Lee' },
  ])
})

function page() {
  return screen.getByRole('main', { name: 'Teams' })
}

async function openPage() {
  const utils = renderApp('/admin/teams', { user: adminUser })
  await within(await screen.findByRole('main', { name: 'Teams' })).findByRole('region', { name: 'Service Desk' })
  return utils
}

function card(name: string) {
  return within(page()).getByRole('region', { name })
}

describe('TeamsAdminPage', () => {
  it.each([
    ['agents', agentUser],
    ['staff', staffUser],
  ])("is not found for %s", async (_, signedIn) => {
    renderApp('/admin/teams', { user: signedIn })

    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument()
    expect(screen.queryByRole('main', { name: 'Teams' })).not.toBeInTheDocument()
    expect(api.createTeam).not.toHaveBeenCalled()
  })

  it('sends admins from /admin to the teams screen', async () => {
    const { router } = renderApp('/admin', { user: adminUser })

    await waitFor(() => expect(router.state.location.pathname).toBe('/admin/teams'))
    expect(await screen.findByRole('heading', { level: 1, name: 'Teams' })).toHaveFocus()
  })

  it('shows each team with its lead, members and open tickets', async () => {
    await openPage()

    const desk = card('Service Desk')
    expect(within(desk).getByRole('combobox', { name: 'Team lead' })).toHaveValue('admin-1')
    expect(within(desk).getByText('Working hours: UK – England & Wales')).toBeInTheDocument()
    const members = within(desk).getByRole('list', { name: 'Members' })
    expect(within(members).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Tom ReidLast given a ticket 30 minutes agoRemove',
      'Alex MorganLeadNo tickets given yetRemove',
    ])
    expect(within(desk).queryByRole('list', { name: 'Former members' })).not.toBeInTheDocument()
    expect(within(desk).getByRole('link', { name: '4 open tickets' })).toHaveAttribute('href', '/tickets?view=team-1')
    expect(within(card('Desktop Support')).getByRole('link', { name: '1 open ticket' })).toBeInTheDocument()

    const old = card('Old Team')
    expect(within(old).getByText('Inactive')).toBeInTheDocument()
    expect(within(old).getByText('Nobody is in this team yet.')).toBeInTheDocument()
    expect(within(old).getByRole('combobox', { name: 'Team lead' })).toBeDisabled()
    expect(within(old).getByRole('button', { name: 'Make active' })).toBeInTheDocument()
  })

  it('adds a team on the working calendar and clears the form', async () => {
    const helpdesk = makeTeam({ id: 5, name: 'Applications', lead: null, members: [], openTickets: 0 })
    vi.mocked(api.createTeam).mockResolvedValue(helpdesk)
    const { user } = await openPage()
    vi.mocked(api.teams).mockResolvedValue([serviceDesk, desktop, retired, helpdesk])

    const name = within(page()).getByRole('textbox', { name: 'Team name' })
    await user.type(name, '  Applications ')
    await user.click(within(page()).getByRole('button', { name: 'Add team' }))

    expect(api.createTeam).toHaveBeenCalledWith({ name: 'Applications', calendarId: 1 })
    expect(await within(page()).findByRole('region', { name: 'Applications' })).toBeInTheDocument()
    expect(name).toHaveValue('')
  })

  it('lets an admin pick the working hours for a new team', async () => {
    vi.mocked(settingsApi.calendars).mockResolvedValue([
      makeCalendar(),
      makeCalendar({ id: 101, name: 'Glasgow office', holidayDivision: 'scotland', opensAt: '08:30', closesAt: '16:30' }),
    ])
    vi.mocked(api.createTeam).mockResolvedValue(makeTeam({ id: 6, name: 'Scotland Desk', lead: null, members: [] }))
    const { user } = await openPage()

    const hours = within(page()).getByRole('combobox', { name: 'Working hours' })
    await waitFor(() => expect(within(hours).getAllByRole('option')).toHaveLength(2))
    expect(hours).toHaveValue('1')
    expect(hours).toHaveAccessibleDescription(
      'Working hours: Mon–Fri, 09:00–17:00 · London (UK) · England and Wales bank holidays.',
    )

    await user.selectOptions(hours, 'Glasgow office')
    expect(hours).toHaveAccessibleDescription('Working hours: Mon–Fri, 08:30–16:30 · London (UK) · Scotland bank holidays.')
    await user.type(within(page()).getByRole('textbox', { name: 'Team name' }), 'Scotland Desk')
    await user.click(within(page()).getByRole('button', { name: 'Add team' }))

    expect(api.createTeam).toHaveBeenCalledWith({ name: 'Scotland Desk', calendarId: 101 })
  })

  it('still adds teams on the default working hours if the list of hours fails to load', async () => {
    vi.mocked(settingsApi.calendars).mockRejectedValue(new TypeError('Failed to fetch'))
    vi.mocked(api.createTeam).mockResolvedValue(makeTeam({ id: 7, name: 'Fallback', lead: null, members: [] }))
    const { user } = await openPage()

    const hours = within(page()).getByRole('combobox', { name: 'Working hours' })
    expect(within(hours).getByRole('option')).toHaveTextContent('UK – England & Wales')
    await user.type(within(page()).getByRole('textbox', { name: 'Team name' }), 'Fallback')
    await user.click(within(page()).getByRole('button', { name: 'Add team' }))

    expect(api.createTeam).toHaveBeenCalledWith({ name: 'Fallback', calendarId: 1 })
  })

  it('asks for a name before adding a team', async () => {
    const { user } = await openPage()

    await user.click(within(page()).getByRole('button', { name: 'Add team' }))

    expect(within(page()).getByRole('alert')).toHaveTextContent('Give the team a name.')
    expect(within(page()).getByRole('textbox', { name: 'Team name' })).toHaveAttribute('aria-invalid', 'true')
    expect(api.createTeam).not.toHaveBeenCalled()
  })

  it('shows why a team could not be added, next to the form', async () => {
    vi.mocked(api.createTeam).mockRejectedValue(new ApiError(409, 'Conflict', 'There is already a team called Service Desk.'))
    const { user } = await openPage()

    await user.type(within(page()).getByRole('textbox', { name: 'Team name' }), 'Service Desk')
    await user.click(within(page()).getByRole('button', { name: 'Add team' }))

    expect(await within(page()).findByRole('alert')).toHaveTextContent('There is already a team called Service Desk.')
    expect(within(page()).getByRole('textbox', { name: 'Team name' })).toHaveValue('Service Desk')
  })

  it('renames a team in place and puts focus back on Rename', async () => {
    const renamed = { ...serviceDesk, name: 'Help Desk' }
    vi.mocked(api.updateTeam).mockResolvedValue(renamed)
    const { user } = await openPage()
    vi.mocked(api.teams).mockResolvedValue([renamed, desktop, retired])

    await user.click(within(card('Service Desk')).getByRole('button', { name: 'Rename Service Desk' }))
    const input = screen.getByRole('textbox', { name: 'New name for Service Desk' })
    expect(input).toHaveFocus()
    expect(input).toHaveValue('Service Desk')
    await user.clear(input)
    await user.type(input, 'Help Desk')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(api.updateTeam).toHaveBeenCalledWith(1, { name: 'Help Desk' })
    const rename = await within(page()).findByRole('button', { name: 'Rename Help Desk' })
    await waitFor(() => expect(rename).toHaveFocus())
  })

  it('cancels a rename with Escape', async () => {
    const { user } = await openPage()

    await user.click(within(card('Service Desk')).getByRole('button', { name: 'Rename Service Desk' }))
    await user.type(screen.getByRole('textbox', { name: 'New name for Service Desk' }), ' 2{Escape}')

    expect(screen.queryByRole('textbox', { name: 'New name for Service Desk' })).not.toBeInTheDocument()
    expect(api.updateTeam).not.toHaveBeenCalled()
  })

  it('switches a team off', async () => {
    const off = { ...serviceDesk, isActive: false }
    vi.mocked(api.updateTeam).mockResolvedValue(off)
    const { user } = await openPage()
    vi.mocked(api.teams).mockResolvedValue([off, desktop, retired])

    await user.click(within(card('Service Desk')).getByRole('button', { name: 'Make inactive' }))

    expect(api.updateTeam).toHaveBeenCalledWith(1, { isActive: false })
    expect(await within(card('Service Desk')).findByRole('button', { name: 'Make active' })).toBeInTheDocument()
  })

  it('shows a failed change on the team it was for', async () => {
    vi.mocked(api.updateTeam).mockRejectedValue(
      new ApiError(400, 'Bad request', undefined, { isActive: ['Move its open tickets to another team first.'] }),
    )
    const { user } = await openPage()

    await user.click(within(card('Service Desk')).getByRole('button', { name: 'Make inactive' }))

    expect(await within(card('Service Desk')).findByRole('alert')).toHaveTextContent('Move its open tickets to another team first.')
    expect(within(card('Desktop Support')).queryByRole('alert')).not.toBeInTheDocument()
  })

  it('sets the lead once, after the last change', async () => {
    vi.mocked(api.updateTeam).mockResolvedValue({ ...serviceDesk, lead: { id: 'agent-1', displayName: 'Tom Reid' } })
    const { user } = await openPage()

    const lead = within(card('Service Desk')).getByRole('combobox', { name: 'Team lead' })
    await user.selectOptions(lead, 'Tom Reid')
    await user.selectOptions(lead, 'Alex Morgan')
    await user.selectOptions(lead, 'Tom Reid')

    await waitFor(() => expect(api.updateTeam).toHaveBeenCalledTimes(1), { timeout: 2000 })
    expect(api.updateTeam).toHaveBeenCalledWith(1, { leadId: 'agent-1' })
  })

  it('shows "No lead" when a team has none, and offers only active members', async () => {
    await openPage()

    const lead = within(card('Desktop Support')).getByRole('combobox', { name: 'Team lead' })
    expect(lead).toHaveValue('')
    expect(within(lead).getAllByRole('option').map((option) => option.textContent)).toEqual(['No lead', 'Tom Reid'])
  })

  it('clears the lead with "No lead"', async () => {
    vi.mocked(api.updateTeam).mockResolvedValue({ ...serviceDesk, lead: null })
    const { user } = await openPage()

    await user.selectOptions(within(card('Service Desk')).getByRole('combobox', { name: 'Team lead' }), 'No lead')

    await waitFor(() => expect(api.updateTeam).toHaveBeenCalledWith(1, { clearLead: true }), { timeout: 2000 })
    expect(api.updateTeam).toHaveBeenCalledTimes(1)
  })

  it('lists former members separately and can add them back', async () => {
    const back = { ...desktop, members: desktop.members.map((member) => ({ ...member, isActive: true })) }
    vi.mocked(api.addTeamMember).mockResolvedValue(back)
    const { user } = await openPage()

    const desk = card('Desktop Support')
    const members = within(desk).getByRole('list', { name: 'Members' })
    expect(within(members).getAllByRole('listitem')).toHaveLength(1)
    const former = within(desk).getByRole('list', { name: 'Former members' })
    expect(within(former).getByText('Jo Park')).toBeInTheDocument()
    // Jo already has a membership, so the picker doesn't offer them again.
    const picker = within(desk).getByRole('combobox', { name: 'Agent to add to Desktop Support' })
    expect(within(picker).queryByRole('option', { name: 'Jo Park' })).not.toBeInTheDocument()

    vi.mocked(api.teams).mockResolvedValue([serviceDesk, back, retired])
    await user.click(within(former).getByRole('button', { name: 'Add Jo Park back to Desktop Support' }))

    expect(api.addTeamMember).toHaveBeenCalledWith(2, 'agent-3')
    await waitFor(() => expect(within(card('Desktop Support')).queryByRole('list', { name: 'Former members' })).not.toBeInTheDocument())
  })

  it('limits team names to 80 characters', async () => {
    await openPage()
    expect(within(page()).getByRole('textbox', { name: 'Team name' })).toHaveAttribute('maxLength', '80')
  })

  it('adds an agent who is not in the team yet', async () => {
    const bigger = {
      ...serviceDesk,
      members: [...serviceDesk.members, makeMember({ id: 'agent-2', displayName: 'Sam Lee' })],
    }
    vi.mocked(api.addTeamMember).mockResolvedValue(bigger)
    const { user } = await openPage()
    vi.mocked(api.teams).mockResolvedValue([bigger, desktop, retired])

    const desk = card('Service Desk')
    const picker = await within(desk).findByRole('combobox', { name: 'Agent to add to Service Desk' })
    await within(picker).findByRole('option', { name: 'Sam Lee' })
    // Tom and Alex are already members, so only Sam is offered.
    expect(within(picker).getAllByRole('option').map((option) => option.textContent)).toEqual(['Choose an agent…', 'Sam Lee'])
    await user.selectOptions(picker, 'Sam Lee')
    await user.click(within(desk).getByRole('button', { name: 'Add to team' }))

    expect(api.addTeamMember).toHaveBeenCalledWith(1, 'agent-2')
    expect(await within(desk).findByText('Sam Lee', { selector: '.team-member__name' })).toBeInTheDocument()
  })

  it('confirms before removing a member', async () => {
    vi.mocked(api.removeTeamMember).mockResolvedValue(undefined)
    const { user } = await openPage()

    await user.click(within(card('Service Desk')).getByRole('button', { name: 'Remove Tom Reid from Service Desk' }))
    const dialog = screen.getByRole('dialog', { name: 'Remove Tom Reid from Service Desk?' })
    expect(api.removeTeamMember).not.toHaveBeenCalled()
    await user.click(within(dialog).getByRole('button', { name: 'Remove from team' }))

    expect(api.removeTeamMember).toHaveBeenCalledWith(1, 'agent-1')
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    // The list reloads from the server afterwards.
    await waitFor(() => expect(vi.mocked(api.teams).mock.calls.length).toBeGreaterThanOrEqual(2))
  })

  it('shows a failed removal inside the dialog', async () => {
    vi.mocked(api.removeTeamMember).mockRejectedValue(
      new ApiError(409, 'Conflict', "Choose another lead before removing this team's lead."),
    )
    const { user } = await openPage()

    await user.click(within(card('Service Desk')).getByRole('button', { name: 'Remove Alex Morgan from Service Desk' }))
    const dialog = screen.getByRole('dialog', { name: 'Remove Alex Morgan from Service Desk?' })
    await user.click(within(dialog).getByRole('button', { name: 'Remove from team' }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent("Choose another lead before removing this team's lead.")
  })

  it('offers to try again when the teams fail to load', async () => {
    vi.mocked(api.teams).mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { user } = renderApp('/admin/teams', { user: adminUser })

    const main = await screen.findByRole('main', { name: 'Teams' })
    expect(await within(main).findByRole('alert')).toHaveTextContent("Couldn't load teams.")
    await user.click(within(main).getByRole('button', { name: 'Try again' }))

    expect(await within(main).findByRole('region', { name: 'Service Desk' })).toBeInTheDocument()
  })
})
