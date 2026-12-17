import { describe, expect, it } from 'vitest'
import { seededPolicies } from '../../test/settingsFixtures'
import { checkDraft, toDraft, type Draft } from './policyDraft'

const p2 = toDraft(seededPolicies[1]!)

function draft(change: Partial<Draft>): Draft {
  return { ...p2, ...change }
}

describe('checkDraft', () => {
  it('splits targets into hours and minutes', () => {
    expect(toDraft({ ...seededPolicies[0]!, firstResponseMinutes: 90 })).toMatchObject({
      firstResponseHours: '1',
      firstResponseMinutes: '30',
      resolutionHours: '4',
      resolutionMinutes: '0',
      counts: 'business',
      atRiskPercent: '75',
    })
  })

  it('turns a valid draft into the request', () => {
    expect(checkDraft(draft({ firstResponseHours: ' 1 ', firstResponseMinutes: '30', counts: 'always', atRiskPercent: '80' }))).toEqual({
      input: { firstResponseMinutes: 90, resolutionMinutes: 480, usesBusinessHours: false, atRiskPercent: 80 },
    })
  })

  it('treats a blank part as zero but both blank as missing', () => {
    expect(checkDraft(draft({ firstResponseHours: '', firstResponseMinutes: '45' }))).toMatchObject({
      input: { firstResponseMinutes: 45 },
    })
    expect(checkDraft(draft({ firstResponseHours: '', firstResponseMinutes: ' ' }))).toEqual({
      errors: { firstResponseMinutes: 'Enter a target.' },
    })
  })

  it.each([
    [{ resolutionHours: '1.5' }, 'resolutionMinutes', 'Use whole numbers of hours and minutes.'],
    [{ resolutionHours: '-2' }, 'resolutionMinutes', 'Use whole numbers of hours and minutes.'],
    [{ firstResponseHours: '0', firstResponseMinutes: '4' }, 'firstResponseMinutes', 'Use a target from 5 minutes to 90 days.'],
    [{ resolutionHours: '2161', resolutionMinutes: '0' }, 'resolutionMinutes', 'Use a target from 5 minutes to 90 days.'],
    [{ firstResponseHours: '9' }, 'firstResponseMinutes', "The first response target can't be longer than the resolution target."],
    [{ atRiskPercent: '49' }, 'atRiskPercent', 'Use a whole percentage from 50 to 95.'],
    [{ atRiskPercent: '96' }, 'atRiskPercent', 'Use a whole percentage from 50 to 95.'],
    [{ atRiskPercent: '' }, 'atRiskPercent', 'Use a whole percentage from 50 to 95.'],
  ] as const)('rejects %j', (change, field, message) => {
    expect(checkDraft(draft(change))).toEqual({ errors: { [field]: message } })
  })

  it('accepts the limits themselves', () => {
    expect(checkDraft(draft({ firstResponseHours: '0', firstResponseMinutes: '5', atRiskPercent: '50' }))).toHaveProperty('input')
    expect(checkDraft(draft({ resolutionHours: '2160', resolutionMinutes: '0', atRiskPercent: '95' }))).toHaveProperty('input')
  })
})
