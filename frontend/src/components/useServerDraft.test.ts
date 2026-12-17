import { act, renderHook } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { useServerDraft } from './useServerDraft'

interface Saved {
  version: number
  name: string
}

const options = {
  toDraft: (saved: Saved) => ({ name: saved.name }),
  isDirty: (draft: { name: string }, synced: Saved) => draft.name !== synced.name,
  same: (a: Saved, b: Saved) => a.version === b.version && a.name === b.name,
}

function render(initial: Saved) {
  return renderHook(({ server }) => useServerDraft(server, options), { initialProps: { server: initial } })
}

describe('useServerDraft', () => {
  it('starts from the server copy, clean', () => {
    const { result } = render({ version: 1, name: 'Service Desk' })

    expect(result.current.draft).toEqual({ name: 'Service Desk' })
    expect(result.current.dirty).toBe(false)
  })

  it('is dirty once edited, and clean again when edited back', () => {
    const { result } = render({ version: 1, name: 'Service Desk' })

    act(() => result.current.edit({ name: 'Help Desk' }))
    expect(result.current.dirty).toBe(true)

    act(() => result.current.edit({ name: 'Service Desk' }))
    expect(result.current.dirty).toBe(false)
  })

  it('follows a new server copy when there are no unsaved edits', () => {
    const { result, rerender } = render({ version: 1, name: 'Service Desk' })

    rerender({ server: { version: 2, name: 'IT Service Desk' } })

    expect(result.current.draft).toEqual({ name: 'IT Service Desk' })
    expect(result.current.synced).toEqual({ version: 2, name: 'IT Service Desk' })
    expect(result.current.dirty).toBe(false)
  })

  it('keeps unsaved edits when the server copy changes, comparing them with the new copy', () => {
    const { result, rerender } = render({ version: 1, name: 'Service Desk' })
    act(() => result.current.edit({ name: 'Help Desk' }))

    rerender({ server: { version: 2, name: 'IT Service Desk' } })

    expect(result.current.draft).toEqual({ name: 'Help Desk' })
    expect(result.current.synced.version).toBe(2)
    expect(result.current.dirty).toBe(true)
  })

  it('ignores a refetch that brings nothing new', () => {
    const { result, rerender } = render({ version: 1, name: 'Service Desk' })
    act(() => result.current.edit({ name: 'Help Desk' }))

    rerender({ server: { version: 1, name: 'Service Desk' } })

    expect(result.current.draft).toEqual({ name: 'Help Desk' })
  })

  it('takes the saved copy as both draft and synced copy after a save', () => {
    const { result, rerender } = render({ version: 1, name: 'Service Desk' })
    act(() => result.current.edit({ name: 'Help Desk ' }))

    // The save also puts the saved copy in the query cache, so the next render's server copy is the saved one.
    const saved = { version: 2, name: 'Help Desk' }
    act(() => result.current.accept(saved))
    rerender({ server: saved })

    expect(result.current.draft).toEqual({ name: 'Help Desk' })
    expect(result.current.synced.version).toBe(2)
    expect(result.current.dirty).toBe(false)
  })
})
