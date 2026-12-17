import type { Escalation } from '../../api/types'
import { PRIORITY_CODE } from '../../components/labels'

/** "Missed its resolution target", "First response at risk". */
export function escalationText(escalation: Pick<Escalation, 'kind' | 'clockKind'>): string {
  const target = escalation.clockKind === 'FirstResponse' ? 'first-response' : 'resolution'
  if (escalation.kind === 'Breached') return `Missed its ${target} target`
  return escalation.clockKind === 'FirstResponse' ? 'First response at risk' : 'Resolution target at risk'
}

/** "Priority raised P2 → P1 · " when the breach bumped the ticket up, otherwise "". */
export function raisedText(escalation: Pick<Escalation, 'priorityBefore' | 'priorityAfter'>): string {
  const { priorityBefore: before, priorityAfter: after } = escalation
  return before && after && before !== after ? `Priority raised ${PRIORITY_CODE[before]} → ${PRIORITY_CODE[after]} · ` : ''
}
