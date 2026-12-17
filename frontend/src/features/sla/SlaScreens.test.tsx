import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { TicketSla } from '../../api/types'
import {
  agentUser,
  makeSla,
  makeStaffSla,
  makeTicketDetail,
  makeTicketSummary,
  NO_SLA,
  paged,
  staffUser,
} from '../../test/fixtures'
import { renderApp } from '../../test/render'

vi.mock('../../api/endpoints', async () => ({ api: (await import('../../test/mockApi')).createMockApi() }))
import { api } from '../../api/endpoints'

// Local times, so the labels hold in any time zone. Only Date is faked; timers stay real.
const at = (hours: number, minutes = 0) => new Date(2026, 11, 17, hours, minutes).toISOString()
const OPEN = ['New', 'Open', 'Pending']

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date(2026, 11, 17, 10, 0)) // Thursday 17 December, 10:00
})

afterEach(() => {
  vi.useRealTimers()
})

function listPane() {
  return screen.getByRole('region', { name: 'Ticket list' })
}

/** The list pane's own queries (queue counts ask for pageSize 1). */
function listCalls() {
  return vi.mocked(api.listTickets).mock.calls.map(([query]) => query).filter((query) => query?.pageSize === 25)
}

const breached = makeTicketSummary({
  id: 1,
  title: 'Breached ticket',
  sla: makeSla({ state: 'Met' }, { state: 'Breached', dueAt: at(9), breachedAt: at(9) }),
})
const atRisk = makeTicketSummary({
  id: 2,
  title: 'At risk ticket',
  sla: makeSla({ state: 'AtRisk', dueAt: at(11, 20) }, { dueAt: at(16) }),
})
const running = makeTicketSummary({ id: 3, title: 'Running ticket', sla: makeSla({ state: 'Met' }, { dueAt: at(13) }) })
const done = makeTicketSummary({ id: 4, title: 'Done ticket', sla: makeSla({ state: 'Met' }, { state: 'Met' }) })
const old = makeTicketSummary({ id: 5, title: 'Old ticket', sla: NO_SLA })

describe('SLA in the ticket list', () => {
  it('shows agents a chip for the most urgent unmet target, in words as well as colour', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([breached, atRisk, running, done, old]))
    renderApp('/tickets', { user: agentUser })

    const breachedRow = await within(listPane()).findByRole('link', { name: /Breached ticket/ })
    expect(breachedRow).toHaveAccessibleName(expect.stringContaining('Resolution target breached'))
    const breachedChip = within(breachedRow).getByText('Breached').closest('.sla-chip')
    expect(breachedChip).toHaveClass('sla-chip--breached')
    expect(breachedChip).toHaveAttribute('title', 'Resolution was due Thu 17 Dec, 09:00')

    const riskRow = within(listPane()).getByRole('link', { name: /At risk ticket/ })
    expect(within(riskRow).getByText('At risk · 1h 20m')).toBeInTheDocument()
    expect(riskRow).toHaveAccessibleName(expect.stringContaining('First response at risk, due in 1h 20m, Thu 17 Dec, 11:20'))

    const runningRow = within(listPane()).getByRole('link', { name: /Running ticket/ })
    const runningChip = within(runningRow).getByText('Due 3h').closest('.sla-chip')
    expect(runningChip).toHaveClass('sla-chip--ok')
    expect(runningChip).toHaveAttribute('title', 'Resolution due Thu 17 Dec, 13:00')

    for (const title of [/Done ticket/, /Old ticket/]) {
      const row = within(listPane()).getByRole('link', { name: title })
      expect(row.querySelector('.sla-chip')).toBeNull()
    }
  })

  it("doesn't show staff the chips", async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([makeTicketSummary({ sla: makeStaffSla({ state: 'Breached', dueAt: at(9) }) })]))
    renderApp('/tickets', { user: staffUser })

    const row = await within(listPane()).findByRole('link', { name: /Payroll system/ })
    expect(row.querySelector('.sla-chip')).toBeNull()
    expect(row).not.toHaveAccessibleName(expect.stringMatching(/breach/i))
  })

  it('lets agents sort by the soonest due target', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([running]))
    const { user, router } = renderApp('/tickets', { user: agentUser })

    const sort = await within(listPane()).findByRole('combobox', { name: 'Sort' })
    expect(sort).toHaveValue('priority')
    expect(within(sort).getByRole('option', { name: 'Due soonest' })).toBeInTheDocument()
    await user.selectOptions(sort, 'Due soonest')

    await waitFor(() => expect(listCalls().at(-1)).toMatchObject({ status: OPEN, sort: 'due' }))
    expect(router.state.location.search).toBe('?sort=due')
  })

  it("doesn't offer staff the due sort, and ignores it in the URL", async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))
    renderApp('/tickets?sort=due', { user: staffUser })

    const sort = await within(listPane()).findByRole('combobox', { name: 'Sort' })
    expect(sort).toHaveValue('newest')
    expect(within(sort).queryByRole('option', { name: 'Due soonest' })).not.toBeInTheDocument()
    await waitFor(() => expect(listCalls().at(-1)).toMatchObject({ sort: 'newest' }))
  })

  it.each([
    ['at-risk', 'At risk', 'atRisk', 'No open tickets are at risk of missing a target.'],
    ['breached', 'Breached', 'breached', 'No open tickets have missed a target.'],
  ])('has a %s view of open tickets', async (view, label, sla, empty) => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))
    renderApp(`/tickets?view=${view}`, { user: agentUser })

    expect(await within(listPane()).findByText(empty)).toBeInTheDocument()
    expect(within(listPane()).getByRole('heading', { name: new RegExp(`^${label}`) })).toBeInTheDocument()
    expect(listCalls().at(-1)).toEqual({ status: OPEN, sla, sort: 'priority', page: 1, pageSize: 25 })
    const nav = screen.getByRole('navigation', { name: 'Ticket views' })
    expect(within(nav).getByRole('link', { name: new RegExp(`^${label}`) })).toHaveAttribute('aria-current', 'page')
  })

  it("doesn't give staff the SLA views", async () => {
    vi.mocked(api.listTickets).mockResolvedValue(paged([]))
    renderApp('/tickets?view=breached', { user: staffUser })

    expect(await within(listPane()).findByRole('heading', { name: /^My open tickets/ })).toBeInTheDocument()
    expect(listCalls().every((query) => query?.sla === undefined)).toBe(true)
  })
})

function openTicket(sla: TicketSla, user = agentUser) {
  vi.mocked(api.getTicket).mockResolvedValue(makeTicketDetail({ sla }))
  return renderApp('/tickets/1042', { user })
}

async function slaPanel() {
  return screen.findByRole('region', { name: 'Service targets' })
}

function clock(panel: HTMLElement, name: string) {
  return within(panel).getByText(name, { selector: 'dt' }).parentElement!
}

describe('SLA in the ticket detail (agents)', () => {
  it('shows each target with its state, due time and time left', async () => {
    openTicket(makeSla({ state: 'Met', metAt: at(9, 23) }, { state: 'AtRisk', dueAt: at(11, 20), targetMinutes: 240 }))

    const panel = await slaPanel()
    const first = clock(panel, 'First response')
    expect(within(first).getByText('Met')).toHaveClass('sla-state--met')
    expect(within(first).getByText('Met at 09:23')).toBeInTheDocument()
    expect(within(first).getByText('Target: 1 working hour')).toBeInTheDocument()

    const resolution = clock(panel, 'Resolution')
    expect(within(resolution).getByText('At risk')).toHaveClass('sla-state--atrisk')
    expect(within(resolution).getByText('Due Thu 17 Dec, 11:20 · 1h 20m left')).toBeInTheDocument()
    expect(within(resolution).getByText('Target: 4 working hours')).toBeInTheDocument()

    expect(within(panel).getByText('Counts Mon–Fri 9–5, excluding UK bank holidays.')).toBeInTheDocument()
  })

  it('shows a breach, a late answer and a pause', async () => {
    openTicket(
      makeSla(
        { state: 'Met', metAt: at(9, 50), breachedAt: at(9, 30) },
        { state: 'Paused', dueAt: null },
      ),
    )

    const panel = await slaPanel()
    expect(within(clock(panel, 'First response')).getByText('Met late')).toBeInTheDocument()
    expect(within(clock(panel, 'First response')).getByText('Met at 09:50, after the target (breached at 09:30)')).toBeInTheDocument()
    expect(within(clock(panel, 'Resolution')).getByText('Paused')).toBeInTheDocument()
    expect(within(clock(panel, 'Resolution')).getByText('Paused while waiting for the requester')).toBeInTheDocument()
  })

  it('shows when a target was breached', async () => {
    openTicket(makeSla({ state: 'Breached', dueAt: at(9, 45), breachedAt: at(9, 45) }, null))

    const panel = await slaPanel()
    expect(within(clock(panel, 'First response')).getByText('Breached')).toHaveClass('sla-state--breached')
    expect(within(panel).getByText('Breached at 09:45')).toBeInTheDocument()
    expect(within(panel).queryByText('Resolution', { selector: 'dt' })).not.toBeInTheDocument()
  })

  it('leaves out the working-hours note for round-the-clock targets', async () => {
    openTicket(makeSla({ usesBusinessHours: false, targetMinutes: 15 }, { usesBusinessHours: false, targetMinutes: 240 }))

    const panel = await slaPanel()
    expect(within(panel).getByText('Target: 15 minutes, round the clock')).toBeInTheDocument()
    expect(within(panel).queryByText(/Mon–Fri/)).not.toBeInTheDocument()
  })

  it('shows no panel for a ticket without targets', async () => {
    openTicket(NO_SLA)

    await screen.findByRole('heading', { level: 1 })
    expect(screen.queryByRole('region', { name: 'Service targets' })).not.toBeInTheDocument()
  })
})

describe('SLA in the ticket detail (staff)', () => {
  it.each([
    [makeStaffSla({ state: 'Running', dueAt: at(14) }), 'We aim to fix this by Thu 17 Dec, 14:00'],
    [makeStaffSla({ state: 'AtRisk', dueAt: at(14) }), 'We aim to fix this by Thu 17 Dec, 14:00'],
    [makeStaffSla({ state: 'Paused', dueAt: null }), 'Paused while we wait for your reply'],
    [makeStaffSla({ state: 'Met', dueAt: null }), 'Fixed'],
    [makeStaffSla({ state: 'Breached', dueAt: at(9) }), "We're still working on this. Thanks for your patience."],
  ])('gives one friendly line (%#)', async (sla, line) => {
    openTicket(sla, staffUser)

    const article = await screen.findByRole('article')
    expect(await within(article).findByText(line)).toBeInTheDocument()
    expect(within(article).queryByRole('region', { name: 'Service targets' })).not.toBeInTheDocument()
    expect(article).not.toHaveTextContent(/breach|missed|overdue|at risk/i)
  })

  it('says nothing about targets when the clock has stopped', async () => {
    openTicket(makeStaffSla({ state: 'Stopped', dueAt: null }), staffUser)

    const article = await screen.findByRole('article')
    expect(within(article).queryByText(/We aim|Paused while|Fixed/)).not.toBeInTheDocument()
  })

  it("doesn't show agents the staff line", async () => {
    openTicket(makeSla({}, { dueAt: at(14) }))

    await slaPanel()
    expect(screen.queryByText(/We aim to fix this/)).not.toBeInTheDocument()
  })
})

describe('SLA when the API sends no sla block', () => {
  // An API from before M2 (or one where the timers aren't wired up yet) leaves `sla` out entirely.
  const withoutSla = <T extends { sla?: TicketSla | null }>(ticket: T): T => {
    const copy = { ...ticket }
    delete copy.sla
    return copy
  }

  it('lists the tickets with no chip and no error', async () => {
    vi.mocked(api.listTickets).mockResolvedValue(
      paged([withoutSla(makeTicketSummary({ id: 7, title: 'No SLA here' })), makeTicketSummary({ id: 8, title: 'Null SLA', sla: null })]),
    )
    renderApp('/tickets', { user: agentUser })

    const row = await within(listPane()).findByRole('link', { name: /No SLA here/ })
    expect(row.querySelector('.sla-chip')).toBeNull()
    expect(within(listPane()).getByRole('link', { name: /Null SLA/ }).querySelector('.sla-chip')).toBeNull()
  })

  it('shows agents the ticket without a Service targets panel', async () => {
    vi.mocked(api.getTicket).mockResolvedValue(withoutSla(makeTicketDetail()))
    renderApp('/tickets/1042', { user: agentUser })

    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument()
    expect(screen.getByRole('combobox', { name: 'Team' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Service targets' })).not.toBeInTheDocument()
  })

  it('shows staff the ticket without a due line', async () => {
    vi.mocked(api.getTicket).mockResolvedValue(withoutSla(makeTicketDetail()))
    renderApp('/tickets/1042', { user: staffUser })

    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument()
    expect(screen.queryByText(/We aim to fix this by/)).not.toBeInTheDocument()
    expect(document.querySelector('.sla-line')).toBeNull()
  })
})
