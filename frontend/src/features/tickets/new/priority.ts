import type { Impact, Priority, Urgency } from '../../../api/types'

// Same matrix as the API's PriorityMatrix: rows are impact, columns urgency (High, Medium, Low).
const MATRIX: Record<Impact, Record<Urgency, Priority>> = {
  High: { High: 'Critical', Medium: 'High', Low: 'Medium' },
  Medium: { High: 'High', Medium: 'Medium', Low: 'Low' },
  Low: { High: 'Medium', Medium: 'Low', Low: 'Planning' },
}

/** A preview only: the API works out the real priority when the ticket is saved. */
export function previewPriority(impact: Impact, urgency: Urgency): Priority {
  return MATRIX[impact][urgency]
}
