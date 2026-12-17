import { useState } from 'react'

/**
 * A local, editable draft of something saved on the server. When the server copy changes (a save elsewhere or a
 * refetch) the draft follows it, unless it has edits that haven't been saved.
 *
 * - `toDraft` turns the server copy into form values.
 * - `isDirty` says whether the draft differs from the server copy it was last synced with.
 * - `same` says whether two server copies are the same (so a refetch with nothing new doesn't reset anything).
 */
export function useServerDraft<TServer, TDraft extends object>(
  server: TServer,
  {
    toDraft,
    isDirty,
    same,
  }: {
    toDraft: (server: TServer) => TDraft
    isDirty: (draft: TDraft, synced: TServer) => boolean
    same: (a: TServer, b: TServer) => boolean
  },
) {
  const [draft, setDraft] = useState(() => toDraft(server))
  const [synced, setSynced] = useState(server)
  const dirty = isDirty(draft, synced)

  if (!same(server, synced)) {
    setSynced(server)
    if (!dirty) setDraft(toDraft(server))
  }

  return {
    draft,
    /** The server copy the draft is compared with. */
    synced,
    dirty,
    edit: (change: Partial<TDraft>) => setDraft((current) => ({ ...current, ...change })),
    /** After a save, the saved copy becomes both the synced copy and the draft. */
    accept: (saved: TServer) => {
      setSynced(saved)
      setDraft(toDraft(saved))
    },
  }
}
