import { useEffect, useEffectEvent, useRef, useState } from 'react'

/** How long a select waits after the last change before saving. */
export const SAVE_DELAY_MS = 400

/** How long "Saved" stays up before the status goes quiet again. */
export const SAVED_NOTICE_MS = 2500

/** What a deferred select is doing, for a small "Saving…" / "Saved" note beside it. */
export type SaveStatus = 'idle' | 'saving' | 'saved' | 'error'

export interface SaveContext {
  /**
   * The page is going away (closed, reloaded or hidden), so the request must outlive it:
   * pass this through to fetch's `keepalive`.
   */
  keepalive: boolean
}

/**
 * A save failed if it threw, or if it resolved to `{ ok: false }` (the shape useTicketChange's `run`
 * resolves to, since it never throws).
 */
function failed(result: unknown): boolean {
  return typeof result === 'object' && result !== null && 'ok' in result && (result as { ok: unknown }).ok === false
}

interface Choice<T> {
  value: T
  /** Already handed to `save`; waiting for it to finish. */
  sent: boolean
}

/**
 * Inline selects save shortly after the LAST change, not on every change. On Windows, arrow keys on a
 * closed <select> fire a change for each option they pass, so saving straight away would send a burst of
 * PATCHes (each one bumping the version and risking 409s). The select also stays enabled while saving, so
 * keyboard users keep their focus; aria-busy says a save is pending. A change made while another save is
 * in flight waits for it to finish, so it goes out with the ticket's new version.
 *
 * A change still waiting for its timer is never dropped: it's sent at once if the select unmounts (the
 * agent moves to another ticket), and with `keepalive` if the page is hidden or unloaded (tab closed,
 * reload). The one exception is a change made while an earlier save is still in flight: it needs the
 * version that save returns, so it can only go out once that save finishes, and leaving before then
 * loses it rather than sending a request that is bound to fail with a conflict.
 */
export function useDeferredSave<T extends string | number>(
  serverValue: T,
  save: (value: T, context: SaveContext) => Promise<unknown>,
  busy: boolean,
) {
  const [choice, setChoice] = useState<Choice<T> | null>(null)
  const [status, setStatus] = useState<SaveStatus>('idle')
  // The choice still waiting to be sent, readable from unmount and page-hide handlers (which can run
  // before React has re-rendered with the latest state). Cleared the moment it's sent, so nothing is
  // ever sent twice.
  const unsent = useRef<{ value: T } | null>(null)

  // Reads the latest `save` (and so the latest ticket version) when it runs.
  const send = useEffectEvent((value: T, keepalive: boolean) => {
    unsent.current = null
    setChoice((current) => (current?.value === value ? { value, sent: true } : current))
    setStatus('saving')
    void save(value, { keepalive })
      .then(
        (result) => setStatus(failed(result) ? 'error' : 'saved'),
        () => setStatus('error'),
      )
      .finally(() => {
        // The same value picked again while this save was in flight is now saved too.
        if (unsent.current?.value === value) unsent.current = null
        setChoice((current) => (current?.value === value ? null : current))
      })
  })

  // Sends whatever is still waiting, unless a save is in flight (see above).
  const flush = useEffectEvent((keepalive: boolean) => {
    const pending = unsent.current
    if (pending && !busy) send(pending.value, keepalive)
  })

  useEffect(() => {
    if (choice === null || choice.sent || busy) return
    const timer = setTimeout(() => send(choice.value, false), SAVE_DELAY_MS)
    return () => clearTimeout(timer)
  }, [choice, busy])

  useEffect(() => {
    if (status !== 'saved') return
    const timer = setTimeout(() => setStatus('idle'), SAVED_NOTICE_MS)
    return () => clearTimeout(timer)
  }, [status])

  useEffect(() => {
    const onPageHide = () => flush(true)
    const onVisibilityChange = () => {
      if (document.visibilityState === 'hidden') flush(true)
    }
    window.addEventListener('pagehide', onPageHide)
    document.addEventListener('visibilitychange', onVisibilityChange)
    return () => {
      window.removeEventListener('pagehide', onPageHide)
      document.removeEventListener('visibilitychange', onVisibilityChange)
      // Unmounting (another ticket opened, the pane closed): don't wait for the timer.
      flush(false)
    }
  }, [])

  return {
    value: choice ? choice.value : serverValue,
    pending: choice !== null,
    status,
    choose: (value: T) => {
      // Picking the saved value again cancels a waiting change, but not one already on its way: that
      // one will land, so the old value has to be sent back after it.
      const next = value === serverValue && !choice?.sent ? null : { value, sent: false }
      unsent.current = next && { value: next.value }
      setChoice(next)
    },
  }
}
