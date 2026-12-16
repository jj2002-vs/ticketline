import { describe, expect, it } from 'vitest'
// The API's own matrix, read as text, so this test fails if the preview and the API ever disagree.
// Source of truth: backend/src/Ticketline.Api/Tickets/PriorityMatrix.cs
import backendMatrixSource from '../../../../../backend/src/Ticketline.Api/Tickets/PriorityMatrix.cs?raw'
import type { Impact, Priority, Urgency } from '../../../api/types'
import { previewPriority } from './priority'

const URGENCY_COLUMNS: Urgency[] = ['High', 'Medium', 'Low']

// Reads each row of the C# array, which carries an "Impact High" style comment followed by
// { Priority.Critical, Priority.High, Priority.Medium } in urgency order High, Medium, Low.
function parseBackendMatrix(source: string): Map<Impact, Priority[]> {
  const rows = new Map<Impact, Priority[]>()
  for (const row of source.matchAll(/Impact (High|Medium|Low)\s*\*\/\s*\{([^}]*)\}/g)) {
    const cells = [...row[2]!.matchAll(/Priority\.(\w+)/g)].map((cell) => cell[1] as Priority)
    rows.set(row[1] as Impact, cells)
  }
  return rows
}

describe('previewPriority matches the API', () => {
  const backend = parseBackendMatrix(backendMatrixSource)

  it('finds the full 3 × 3 matrix in PriorityMatrix.cs', () => {
    expect([...backend.keys()]).toEqual(['High', 'Medium', 'Low'])
    for (const cells of backend.values()) expect(cells).toHaveLength(3)
  })

  for (const impact of ['High', 'Medium', 'Low'] as Impact[]) {
    for (const [column, urgency] of URGENCY_COLUMNS.entries()) {
      it(`impact ${impact} × urgency ${urgency}`, () => {
        expect(previewPriority(impact, urgency)).toBe(backend.get(impact)?.[column])
      })
    }
  }
})
