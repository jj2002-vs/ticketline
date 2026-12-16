import { useId, useState } from 'react'
import { ApiError } from '../../../api/client'
import { api } from '../../../api/endpoints'
import type { TicketComment } from '../../../api/types'
import { Avatar } from '../../../components/Badges'
import { dateTime } from '../../../components/labels'
import { useComments, useRefreshTickets } from '../queries'
import { ConfirmDialog } from './ConfirmDialog'

/** The ticket's replies and internal notes, oldest first. */
export function Conversation({ ticketId }: { ticketId: number }) {
  const comments = useComments(ticketId)

  return (
    <section className="thread" aria-labelledby="conversation-heading">
      <h2 id="conversation-heading" className="detail__section-title" tabIndex={-1}>
        Conversation
      </h2>
      {comments.isPending && (
        <p className="muted" role="status">
          Loading conversation…
        </p>
      )}
      {comments.isError && (
        <p className="error-banner" role="alert">
          The conversation couldn't be loaded.{' '}
          <button type="button" className="btn btn--ghost btn--small" onClick={() => void comments.refetch()}>
            Try again
          </button>
        </p>
      )}
      {comments.data?.length === 0 && <p className="muted">No replies yet.</p>}
      {comments.data?.map((comment) => (
        <CommentItem key={comment.id} ticketId={ticketId} comment={comment} />
      ))}
    </section>
  )
}

function CommentItem({ ticketId, comment }: { ticketId: number; comment: TicketComment }) {
  const refresh = useRefreshTickets()
  const editId = useId()
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState('')
  const [error, setError] = useState<string | null>(null)
  // The delete confirmation: mounted while `confirmingDelete`, shown while `deleteOpen`.
  const [confirmingDelete, setConfirmingDelete] = useState(false)
  const [deleteOpen, setDeleteOpen] = useState(false)
  const [deleteError, setDeleteError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const classes = ['comment']
  if (comment.isInternal) classes.push('comment--internal')
  if (comment.isDeleted) classes.push('comment--deleted')

  async function save() {
    if (!draft.trim()) {
      setError('Write a message first.')
      return
    }
    setBusy(true)
    try {
      await api.editComment(ticketId, comment.id, draft.trim())
      setEditing(false)
      setError(null)
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.summary : 'The comment couldn’t be saved. Try again.')
    } finally {
      setBusy(false)
    }
  }

  async function remove() {
    setBusy(true)
    setDeleteError(null)
    try {
      await api.deleteComment(ticketId, comment.id)
      setDeleteOpen(false)
      await refresh()
    } catch (caught) {
      // Shown inside the dialog: a message behind a modal can't be seen.
      setDeleteError(caught instanceof ApiError ? caught.summary : 'The comment couldn’t be deleted. Try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <article className={classes.join(' ')} aria-label={`${comment.isInternal ? 'Internal note' : 'Reply'} from ${comment.author.displayName}`}>
      <Avatar name={comment.author.displayName} support={comment.fromSupport} />
      <div className="comment__main">
        <div className="comment__head">
          <strong>{comment.author.displayName}</strong>
          {comment.isInternal ? (
            <span className="comment__tag comment__tag--internal">
              Internal note<span className="visually-hidden"> (only agents can see this)</span>
            </span>
          ) : (
            comment.fromSupport && <span className="comment__tag comment__tag--support">IT Service Desk</span>
          )}
          <span className="muted small">
            · <time dateTime={comment.createdAt}>{dateTime(comment.createdAt)}</time>
            {comment.editedAt && !comment.isDeleted && ' (edited)'}
          </span>
        </div>

        {comment.isDeleted ? (
          <p className="comment__body muted">This comment was deleted.</p>
        ) : editing ? (
          <div className="comment__edit">
            <label className="visually-hidden" htmlFor={editId}>
              Edit comment
            </label>
            <textarea
              id={editId}
              className="textarea"
              rows={3}
              value={draft}
              onChange={(event) => {
                setDraft(event.target.value)
                setError(null)
              }}
              autoFocus
            />
            <div className="comment__actions">
              <button type="button" className="btn btn--ghost btn--small" onClick={() => { setEditing(false); setError(null) }} disabled={busy}>
                Cancel
              </button>
              <button type="button" className="btn btn--primary btn--small" onClick={() => void save()} disabled={busy}>
                Save
              </button>
            </div>
          </div>
        ) : (
          <p className="comment__body">{comment.body}</p>
        )}

        {error && (
          <p className="field__error" role="alert">
            {error}
          </p>
        )}

        {!editing && !comment.isDeleted && (comment.canEdit || comment.canDelete) && (
          <div className="comment__actions">
            {comment.canEdit && (
              <button
                type="button"
                className="btn btn--ghost btn--small"
                onClick={() => {
                  setDraft(comment.body ?? '')
                  setEditing(true)
                }}
              >
                Edit
              </button>
            )}
            {comment.canDelete && (
              <button
                type="button"
                className="btn btn--ghost btn--small btn--danger-text"
                onClick={() => {
                  setDeleteError(null)
                  setConfirmingDelete(true)
                  setDeleteOpen(true)
                }}
              >
                Delete
              </button>
            )}
          </div>
        )}
      </div>

      {confirmingDelete && (
        <ConfirmDialog
          open={deleteOpen}
          title="Delete this comment?"
          message="The conversation will show that a comment was deleted, but not what it said."
          confirmLabel="Delete comment"
          danger
          busy={busy}
          error={deleteError}
          onConfirm={() => void remove()}
          onClosed={() => {
            setDeleteOpen(false)
            setConfirmingDelete(false)
          }}
          fallbackFocusId="conversation-heading"
        />
      )}
    </article>
  )
}
