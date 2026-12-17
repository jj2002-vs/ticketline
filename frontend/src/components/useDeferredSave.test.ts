import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { SAVE_DELAY_MS, SAVED_NOTICE_MS, useDeferredSave, type SaveContext } from './useDeferredSave'

type Save = (value: string, context: SaveContext) => Promise<unknown>

function setup(options: { save?: Save; busy?: boolean; serverValue?: string } = {}) {
  const save = vi.fn<Save>(options.save ?? (() => Promise.resolve({ ok: true })))
  const hook = renderHook(
    ({ serverValue, busy }: { serverValue: string; busy: boolean }) => useDeferredSave(serverValue, save, busy),
    { initialProps: { serverValue: options.serverValue ?? 'Low', busy: options.busy ?? false } },
  )
  return { save, ...hook }
}

/** A save that stays in flight until the test settles it. */
function deferredSave() {
  let resolve: (value: unknown) => void = () => {}
  let reject: (reason: unknown) => void = () => {}
  const save = vi.fn<Save>(
    () =>
      new Promise((res, rej) => {
        resolve = res
        reject = rej
      }),
  )
  return { save, resolve: (value: unknown) => resolve(value), reject: (reason: unknown) => reject(reason) }
}

function setVisibility(state: DocumentVisibilityState) {
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state })
}

beforeEach(() => {
  vi.useFakeTimers()
})

afterEach(() => {
  vi.useRealTimers()
  setVisibility('visible')
})

describe('useDeferredSave', () => {
  it('saves only the last choice, once the delay has passed', async () => {
    const { result, save } = setup()

    act(() => result.current.choose('Medium'))
    act(() => result.current.choose('High'))
    expect(result.current.value).toBe('High')
    expect(result.current.pending).toBe(true)
    expect(save).not.toHaveBeenCalled()

    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))

    expect(save).toHaveBeenCalledTimes(1)
    expect(save).toHaveBeenCalledWith('High', { keepalive: false })
  })

  it('picking the saved value again cancels a waiting change', async () => {
    const { result, save } = setup()

    act(() => result.current.choose('High'))
    act(() => result.current.choose('Low'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2))

    expect(save).not.toHaveBeenCalled()
    expect(result.current.pending).toBe(false)
  })

  it('sends a waiting change straight away when the select unmounts', () => {
    const { result, save, unmount } = setup()

    act(() => result.current.choose('High'))
    unmount()

    expect(save).toHaveBeenCalledTimes(1)
    expect(save).toHaveBeenCalledWith('High', { keepalive: false })
  })

  it('sends a waiting change with keepalive when the page is unloaded', async () => {
    const { result, save } = setup()

    act(() => result.current.choose('High'))
    act(() => {
      window.dispatchEvent(new Event('pagehide'))
    })

    expect(save).toHaveBeenCalledTimes(1)
    expect(save).toHaveBeenCalledWith('High', { keepalive: true })

    // The timer that was waiting doesn't send it again.
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2))
    expect(save).toHaveBeenCalledTimes(1)
  })

  it('sends a waiting change with keepalive when the tab is hidden, but not when it comes back', () => {
    const { result, save } = setup()

    act(() => result.current.choose('High'))
    setVisibility('visible')
    act(() => {
      document.dispatchEvent(new Event('visibilitychange'))
    })
    expect(save).not.toHaveBeenCalled()

    setVisibility('hidden')
    act(() => {
      document.dispatchEvent(new Event('visibilitychange'))
    })
    expect(save).toHaveBeenCalledTimes(1)
    expect(save).toHaveBeenCalledWith('High', { keepalive: true })
  })

  it('never sends the same change twice: a save already in flight is not repeated on unmount or page hide', async () => {
    const pending = deferredSave()
    const { result, save, unmount } = setup({ save: pending.save })

    act(() => result.current.choose('High'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))
    expect(save).toHaveBeenCalledTimes(1)

    act(() => {
      window.dispatchEvent(new Event('pagehide'))
    })
    unmount()

    expect(save).toHaveBeenCalledTimes(1)
  })

  it('does nothing on unmount or page hide when nothing is waiting', () => {
    const { save, unmount } = setup()

    act(() => {
      window.dispatchEvent(new Event('pagehide'))
    })
    unmount()

    expect(save).not.toHaveBeenCalled()
  })

  it('holds a change made while another save is in flight until that one finishes', async () => {
    const { result, save, rerender } = setup({ busy: true })

    act(() => result.current.choose('High'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 3))
    expect(save).not.toHaveBeenCalled()

    rerender({ serverValue: 'Low', busy: false })
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))
    expect(save).toHaveBeenCalledWith('High', { keepalive: false })
  })

  it("doesn't send a change it would have to send with an out-of-date version when unmounted mid-save", () => {
    const { result, save, unmount } = setup({ busy: true })

    act(() => result.current.choose('High'))
    unmount()

    expect(save).not.toHaveBeenCalled()
  })

  it('reports saving, then saved, then goes quiet', async () => {
    const pending = deferredSave()
    const { result } = setup({ save: pending.save })
    expect(result.current.status).toBe('idle')

    act(() => result.current.choose('High'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))
    expect(result.current.status).toBe('saving')

    await act(async () => pending.resolve({ ok: true }))
    expect(result.current.status).toBe('saved')
    expect(result.current.pending).toBe(false)

    await act(() => vi.advanceTimersByTimeAsync(SAVED_NOTICE_MS))
    expect(result.current.status).toBe('idle')
  })

  it('reports an error when the save resolves to { ok: false }', async () => {
    const { result } = setup({ save: () => Promise.resolve({ ok: false, conflict: false, message: 'Nope' }) })

    act(() => result.current.choose('High'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))

    expect(result.current.status).toBe('error')
    expect(result.current.pending).toBe(false)
    expect(result.current.value).toBe('Low')
  })

  it('reports an error when the save throws', async () => {
    const pending = deferredSave()
    const { result } = setup({ save: pending.save })

    act(() => result.current.choose('High'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))
    await act(async () => pending.reject(new Error('offline')))

    expect(result.current.status).toBe('error')
    // An error stays up until the next change; it doesn't fade like "Saved".
    await act(() => vi.advanceTimersByTimeAsync(SAVED_NOTICE_MS * 2))
    expect(result.current.status).toBe('error')
  })

  it('sends the old value back if it is picked again while a save of another value is in flight', async () => {
    const pending = deferredSave()
    const { result, save, rerender } = setup({ save: pending.save })

    act(() => result.current.choose('High'))
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))
    rerender({ serverValue: 'Low', busy: true })

    act(() => result.current.choose('Low'))
    expect(result.current.value).toBe('Low')

    await act(async () => pending.resolve({ ok: true }))
    rerender({ serverValue: 'High', busy: false })
    await act(() => vi.advanceTimersByTimeAsync(SAVE_DELAY_MS))

    expect(save).toHaveBeenCalledTimes(2)
    expect(save).toHaveBeenLastCalledWith('Low', { keepalive: false })
  })
})
