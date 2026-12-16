import { useEffect, useEffectEvent, useState } from 'react'

/** How long a select waits after the last change before saving. */
export const SAVE_DELAY_MS = 400

/**
 * Inline selects save shortly after the LAST change, not on every change. On Windows, arrow keys on a
 * closed <select> fire a change for each option they pass, so saving straight away would send a burst of
 * PATCHes (each one bumping the version and risking 409s). The select also stays enabled while saving, so
 * keyboard users keep their focus; aria-busy says a save is pending. A change made while another save is
 * in flight waits for it to finish, so it goes out with the ticket's new version.
 */
export function useDeferredSave<T extends string | number>(serverValue: T, save: (value: T) => Promise<unknown>, busy: boolean) {
  const [choice, setChoice] = useState<{ value: T } | null>(null)

  // Reads the latest `save` (and so the latest ticket version) when the timer fires.
  const saveNow = useEffectEvent((value: T) => {
    void save(value).finally(() => setChoice((current) => (current?.value === value ? null : current)))
  })

  useEffect(() => {
    if (choice === null || busy) return
    const timer = setTimeout(() => saveNow(choice.value), SAVE_DELAY_MS)
    return () => clearTimeout(timer)
  }, [choice, busy])

  return {
    value: choice ? choice.value : serverValue,
    pending: choice !== null,
    choose: (value: T) => setChoice(value === serverValue ? null : { value }),
  }
}
