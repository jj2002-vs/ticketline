import type { SlaPolicy, SlaPolicyInput } from '../../api/types'

const MINUTES_PER_DAY = 24 * 60

/** The limits the API enforces, checked here first so mistakes show without a round trip. */
export const MIN_TARGET_MINUTES = 5
export const MAX_TARGET_MINUTES = 90 * MINUTES_PER_DAY
export const MIN_AT_RISK = 50
export const MAX_AT_RISK = 95

const TARGET_RANGE = `Use a target from ${MIN_TARGET_MINUTES} minutes to ${MAX_TARGET_MINUTES / MINUTES_PER_DAY} days.`

export type Counts = 'business' | 'always'

export interface Draft {
  firstResponseHours: string
  firstResponseMinutes: string
  resolutionHours: string
  resolutionMinutes: string
  counts: Counts
  atRiskPercent: string
}

export type FieldErrors = Partial<Record<'firstResponseMinutes' | 'resolutionMinutes' | 'usesBusinessHours' | 'atRiskPercent', string>>

export function toDraft(policy: SlaPolicy): Draft {
  return {
    firstResponseHours: String(Math.floor(policy.firstResponseMinutes / 60)),
    firstResponseMinutes: String(policy.firstResponseMinutes % 60),
    resolutionHours: String(Math.floor(policy.resolutionMinutes / 60)),
    resolutionMinutes: String(policy.resolutionMinutes % 60),
    counts: policy.usesBusinessHours ? 'business' : 'always',
    atRiskPercent: String(policy.atRiskPercent),
  }
}

export function sameDraft(a: Draft, b: Draft): boolean {
  return (Object.keys(a) as (keyof Draft)[]).every((key) => a[key].trim() === b[key].trim())
}

export function samePolicy(a: SlaPolicy, b: SlaPolicy): boolean {
  return (
    a.firstResponseMinutes === b.firstResponseMinutes &&
    a.resolutionMinutes === b.resolutionMinutes &&
    a.usesBusinessHours === b.usesBusinessHours &&
    a.atRiskPercent === b.atRiskPercent
  )
}

const WHOLE_NUMBER = /^\d{1,6}$/

/** Hours and minutes as a total, or null if either isn't a whole number (blank counts as 0, both blank as missing). */
export function totalMinutes(hours: string, minutes: string): number | null | 'missing' {
  const h = hours.trim()
  const m = minutes.trim()
  if (!h && !m) return 'missing'
  if ((h && !WHOLE_NUMBER.test(h)) || (m && !WHOLE_NUMBER.test(m))) return null
  return Number(h || 0) * 60 + Number(m || 0)
}

/** Checks a draft the way the API does. Returns the input to send, or the problems by field. */
export function checkDraft(draft: Draft): { input: SlaPolicyInput } | { errors: FieldErrors } {
  const errors: FieldErrors = {}

  const target = (hours: string, minutes: string, field: 'firstResponseMinutes' | 'resolutionMinutes') => {
    const total = totalMinutes(hours, minutes)
    if (total === 'missing') errors[field] = 'Enter a target.'
    else if (total === null) errors[field] = 'Use whole numbers of hours and minutes.'
    else if (total < MIN_TARGET_MINUTES || total > MAX_TARGET_MINUTES) errors[field] = TARGET_RANGE
    else return total
    return null
  }

  const firstResponse = target(draft.firstResponseHours, draft.firstResponseMinutes, 'firstResponseMinutes')
  const resolution = target(draft.resolutionHours, draft.resolutionMinutes, 'resolutionMinutes')
  if (firstResponse !== null && resolution !== null && firstResponse > resolution) {
    errors.firstResponseMinutes = "The first response target can't be longer than the resolution target."
  }

  const atRiskText = draft.atRiskPercent.trim()
  const atRisk = WHOLE_NUMBER.test(atRiskText) ? Number(atRiskText) : Number.NaN
  if (!(atRisk >= MIN_AT_RISK && atRisk <= MAX_AT_RISK)) {
    errors.atRiskPercent = `Use a whole percentage from ${MIN_AT_RISK} to ${MAX_AT_RISK}.`
  }

  if (Object.keys(errors).length > 0 || firstResponse === null || resolution === null) return { errors }
  return {
    input: {
      firstResponseMinutes: firstResponse,
      resolutionMinutes: resolution,
      usesBusinessHours: draft.counts === 'business',
      atRiskPercent: atRisk,
    },
  }
}
