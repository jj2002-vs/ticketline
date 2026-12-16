import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../../api/client'
import type { TicketComment, TicketDetail } from '../../../api/types'
import { agentUser, makeComment, makeTicketDetail, staffUser } from '../../../test/fixtures'
import { renderApp } from '../../../test/render'

vi.mock('../../../api/endpoints', async () => ({ api: (await import('../../../test/mockApi')).createMockApi() }))
import { api } from '../../../api/endpoints'

const tom = { id: agentUser.id, displayName: agentUser.displayName }

function openTicket(user = agentUser, comments: TicketComment[] = [], ticket: TicketDetail = makeTicketDetail()) {
  vi.mocked(api.getTicket).mockResolvedValue(ticket)
  vi.mocked(api.comments).mockResolvedValue(comments)
  return renderApp(`/tickets/${ticket.id}`, { user })
}

describe('Conversation', () => {
  it('marks internal notes so agents know staff can’t see them', async () => {
    openTicket(agentUser, [
      makeComment(),
      makeComment({ id: 2, author: tom, fromSupport: true, isInternal: true, body: "Supplier's status page shows an outage." }),
      makeComment({ id: 3, author: tom, fromSupport: true, body: "Thanks Priya. I'll update you by 10:30." }),
    ])

    const note = await screen.findByRole('article', { name: 'Internal note from Tom Reid' })
    expect(note).toHaveClass('comment--internal')
    expect(within(note).getByText(/only agents can see this/)).toBeInTheDocument()

    const reply = screen.getByRole('article', { name: 'Reply from Tom Reid' })
    expect(within(reply).getByText('IT Service Desk')).toBeInTheDocument()
    expect(reply).not.toHaveClass('comment--internal')
  })

  it('shows deleted and edited comments for what they are', async () => {
    openTicket(staffUser, [
      makeComment({ id: 1, isDeleted: true, body: null }),
      makeComment({ id: 2, editedAt: new Date().toISOString(), body: 'Corrected details' }),
    ])

    expect(await screen.findByText('This comment was deleted.')).toBeInTheDocument()
    expect(screen.getByText(/\(edited\)/)).toBeInTheDocument()
  })

  it('sends an internal note when Internal note is chosen', async () => {
    vi.mocked(api.addComment).mockResolvedValue(makeComment({ id: 9, isInternal: true }))
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Internal note' }))
    expect(screen.getByRole('button', { name: 'Internal note' })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('button', { name: 'Reply to Priya' })).toHaveAttribute('aria-pressed', 'false')
    await user.type(screen.getByRole('textbox', { name: /internal note/i }), 'Checked the server logs')
    await user.click(screen.getByRole('button', { name: 'Add internal note' }))

    expect(api.addComment).toHaveBeenCalledWith(1042, 'Checked the server logs', true)
  })

  it('keeps a separate draft for replies and internal notes, so a note never becomes a reply', async () => {
    vi.mocked(api.addComment).mockResolvedValue(makeComment({ id: 9, author: tom, fromSupport: true }))
    const { user } = openTicket()

    await user.click(await screen.findByRole('button', { name: 'Internal note' }))
    await user.type(screen.getByRole('textbox', { name: /internal note/i }), 'Requester sounds annoyed, be careful')

    await user.click(screen.getByRole('button', { name: 'Reply to Priya' }))
    const reply = screen.getByRole('textbox', { name: 'Reply to Priya' })
    expect(reply).toHaveValue('')
    await user.type(reply, 'On it now.')
    await user.click(screen.getByRole('button', { name: 'Send reply to Priya' }))
    expect(api.addComment).toHaveBeenCalledWith(1042, 'On it now.', false)

    // The note is still there, unsent, when switching back.
    await user.click(screen.getByRole('button', { name: 'Internal note' }))
    expect(screen.getByRole('textbox', { name: /internal note/i })).toHaveValue('Requester sounds annoyed, be careful')
    expect(api.addComment).toHaveBeenCalledTimes(1)
  })

  it('replies to the requester and can set the ticket to Pending', async () => {
    vi.mocked(api.addComment).mockResolvedValue(makeComment({ id: 9, author: tom, fromSupport: true }))
    vi.mocked(api.changeStatus).mockResolvedValue(makeTicketDetail({ status: 'Pending', version: 8 }))
    const { user } = openTicket()

    expect(await screen.findByRole('button', { name: 'Reply to Priya' })).toHaveAttribute('aria-pressed', 'true')
    await user.type(screen.getByRole('textbox', { name: 'Reply to Priya' }), 'Can you try again now?')
    await user.selectOptions(screen.getByRole('combobox', { name: /then set/i }), 'Pending')
    await user.click(screen.getByRole('button', { name: 'Send reply to Priya' }))

    expect(api.addComment).toHaveBeenCalledWith(1042, 'Can you try again now?', false)
    await waitFor(() => expect(api.changeStatus).toHaveBeenCalledWith(1042, 7, 'Pending', undefined))
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Reply to Priya' })).toHaveValue(''))
  })

  it("doesn't send an empty message", async () => {
    const { user } = openTicket(staffUser)

    await user.click(await screen.findByRole('button', { name: 'Send reply' }))

    expect(screen.getByText('Write a message first.')).toBeInTheDocument()
    expect(api.addComment).not.toHaveBeenCalled()
  })

  it('tells staff that replying reopens a Pending ticket', async () => {
    openTicket(staffUser, [], makeTicketDetail({ status: 'Pending' }))

    expect(await screen.findByText('Replying will reopen this ticket.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Internal note' })).not.toBeInTheDocument()
  })

  it('hides the composer on a closed ticket', async () => {
    openTicket(staffUser, [], makeTicketDetail({ status: 'Closed', closedAt: new Date().toISOString() }))

    expect(await screen.findByText(/This ticket is closed/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Send reply' })).not.toBeInTheDocument()
  })

  it('edits your own comment', async () => {
    vi.mocked(api.editComment).mockResolvedValue(makeComment({ body: 'Tried Chrome, Edge and Firefox.', editedAt: new Date().toISOString() }))
    const { user } = openTicket(staffUser, [makeComment({ canEdit: true, canDelete: true })])

    await user.click(await screen.findByRole('button', { name: 'Edit' }))
    const editor = screen.getByRole('textbox', { name: 'Edit comment' })
    expect(editor).toHaveValue('Tried Chrome and Edge, same blank screen.')
    await user.clear(editor)
    await user.type(editor, 'Tried Chrome, Edge and Firefox.')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(api.editComment).toHaveBeenCalledWith(1042, 1, 'Tried Chrome, Edge and Firefox.')
    await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Edit comment' })).not.toBeInTheDocument())
  })

  it('deletes your own comment after confirming', async () => {
    const { user } = openTicket(staffUser, [makeComment({ canEdit: true, canDelete: true })])

    await user.click(await screen.findByRole('button', { name: 'Delete' }))
    const dialog = screen.getByRole('dialog', { name: 'Delete this comment?' })
    await user.click(within(dialog).getByRole('button', { name: 'Delete comment' }))

    expect(api.deleteComment).toHaveBeenCalledWith(1042, 1)
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('shows a failed delete inside the dialog and keeps it open', async () => {
    vi.mocked(api.deleteComment).mockRejectedValue(new ApiError(400, 'Bad request', undefined, { comment: ['This comment has already been deleted.'] }))
    const { user } = openTicket(staffUser, [makeComment({ canEdit: true, canDelete: true })])

    await user.click(await screen.findByRole('button', { name: 'Delete' }))
    const dialog = screen.getByRole('dialog', { name: 'Delete this comment?' })
    await user.click(within(dialog).getByRole('button', { name: 'Delete comment' }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent('This comment has already been deleted.')
    expect(screen.getByRole('dialog', { name: 'Delete this comment?' })).toBeInTheDocument()
  })

  it('offers no edit or delete on comments you can’t change', async () => {
    openTicket(staffUser, [makeComment({ author: tom, fromSupport: true, canEdit: false, canDelete: false })])

    await screen.findByRole('article', { name: 'Reply from Tom Reid' })
    expect(screen.queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument()
  })
})
