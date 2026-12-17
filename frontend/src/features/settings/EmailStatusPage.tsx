import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/endpoints'
import type { MailStatus } from '../../api/types'
import { LoadError } from '../../components/LoadError'
import { dueLabel } from '../sla/sla'
import { AdminPage } from './AdminPage'
import { waitedFor } from './format'

/** How often the page checks again while it's open, so a backlog or a new failure shows up on its own. */
const REFRESH_MS = 30_000

/** Admin screen: whether notification emails are going out. Read-only: mail is set up in the server's settings. */
export function EmailStatusPage() {
  const status = useQuery({ queryKey: ['mail-status'], queryFn: api.mailStatus, refetchInterval: REFRESH_MS })

  return (
    <AdminPage
      id="email"
      title="Email"
      intro="Whether Ticketline's notification emails are going out. Mail is set up in the server's settings, not here."
    >
      {status.isPending ? (
        <p className="muted" role="status">
          Loading email status…
        </p>
      ) : status.isError ? (
        <LoadError what="the email status" onRetry={() => void status.refetch()} />
      ) : (
        <MailStatusDetails status={status.data} />
      )}
    </AdminPage>
  )
}

function MailStatusDetails({ status }: { status: MailStatus }) {
  if (!status.enabled) {
    return (
      <p className="settings-note">
        Email is switched off, so nobody is sent notifications. To turn it on, set <code>Mail__Enabled</code> and the
        other mail settings on the server (see the deployment guide).
      </p>
    )
  }

  const { outbox } = status
  return (
    <>
      <section className="mail-status" aria-labelledby="mail-server-heading">
        <h2 id="mail-server-heading" className="mail-status__heading">
          Mail server
        </h2>
        <dl className="mail-status__facts">
          <dt>Server</dt>
          <dd>
            {status.smtpHost}
            {status.smtpPort ? `:${status.smtpPort}` : ''}
          </dd>
          <dt>Sent from</dt>
          <dd>{status.from}</dd>
        </dl>
      </section>

      <section className="mail-status" aria-labelledby="mail-queue-heading">
        <h2 id="mail-queue-heading" className="mail-status__heading">
          Outbox
        </h2>
        <dl className="mail-status__facts">
          <dt>Waiting</dt>
          <dd>
            {outbox.pending}
            {status.oldestPendingAgeSeconds !== null && (
              <span className="muted"> (oldest has waited {waitedFor(status.oldestPendingAgeSeconds)})</span>
            )}
          </dd>
          <dt>Sending now</dt>
          <dd>{outbox.sending}</dd>
          <dt>Sent</dt>
          <dd>{outbox.sent}</dd>
          <dt>Sent together with another email</dt>
          <dd>{outbox.merged}</dd>
          <dt>Gave up</dt>
          <dd>{outbox.failed}</dd>
          <dt>Last sent</dt>
          <dd>{status.lastSentAt ? dueLabel(status.lastSentAt) : 'Nothing sent yet'}</dd>
          <dt>Last problem</dt>
          <dd>
            {status.lastFailure ? (
              <>
                {dueLabel(status.lastFailure.at)}: <span className="mail-status__error">{status.lastFailure.error}</span>
              </>
            ) : (
              'None'
            )}
          </dd>
        </dl>
      </section>
    </>
  )
}
