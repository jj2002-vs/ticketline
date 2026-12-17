import { describe, expect, it } from 'vitest'
import { findView, teamView } from './views'

const OPEN = ['New', 'Open', 'Pending']

describe('views', () => {
  it("builds a team's view of its open tickets", () => {
    expect(teamView(3, 'Infrastructure')).toEqual({
      id: 'team-3',
      label: 'Infrastructure',
      query: { status: OPEN, teamId: 3 },
    })
  })

  it('finds a team view for agents, named from the teams list', () => {
    const view = findView(true, 'team-2', [{ id: 2, name: 'Desktop Support' }])
    expect(view.label).toBe('Desktop Support')
    expect(view.query).toEqual({ status: OPEN, teamId: 2 })
  })

  it('still finds a team view before the teams have loaded', () => {
    const view = findView(true, 'team-2')
    expect(view.id).toBe('team-2')
    expect(view.label).toBe('Team')
  })

  it("doesn't give staff team views", () => {
    expect(findView(false, 'team-2').id).toBe('open')
  })

  it.each(['team-', 'team-0', 'team-x', 'team-1.5', 'team-99999999999999999999', 'xteam-1'])(
    'falls back to the first view for %s',
    (id) => {
      expect(findView(true, id).id).toBe('open')
    },
  )

  it('keeps finding the fixed views', () => {
    expect(findView(true, 'pending').id).toBe('pending')
    expect(findView(true, null).id).toBe('open')
  })
})
