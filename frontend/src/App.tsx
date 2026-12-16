import { useEffect, useState } from 'react'
import { getApiStatus, getHealth, type ApiStatus, type HealthState } from './api'
import './App.css'

type Check<T> =
  | { state: 'loading' }
  | { state: 'ok'; data: T }
  | { state: 'error'; message: string }

type Checks = { api: Check<ApiStatus>; db: Check<HealthState> }

type Tone = 'loading' | 'up' | 'down'

const LOADING: Checks = { api: { state: 'loading' }, db: { state: 'loading' } }

function toCheck<T>(result: PromiseSettledResult<T>): Check<T> {
  if (result.status === 'fulfilled') return { state: 'ok', data: result.value }
  const reason: unknown = result.reason
  return { state: 'error', message: reason instanceof Error ? reason.message : 'Request failed' }
}

async function loadChecks(signal?: AbortSignal): Promise<Checks> {
  const [api, db] = await Promise.allSettled([getApiStatus(signal), getHealth(signal)])
  return { api: toCheck(api), db: toCheck(db) }
}

function StatusCard(props: { title: string; tone: Tone; headline: string; detail?: string }) {
  return (
    <article className={`card card--${props.tone}`} aria-busy={props.tone === 'loading'}>
      <header className="card__header">
        <span className="card__dot" aria-hidden="true" />
        <h2>{props.title}</h2>
      </header>
      <p className="card__headline">{props.headline}</p>
      {props.detail && <p className="card__detail">{props.detail}</p>}
    </article>
  )
}

function App() {
  const [checks, setChecks] = useState<Checks>(LOADING)
  const { api, db } = checks

  useEffect(() => {
    const controller = new AbortController()
    void loadChecks(controller.signal).then((result) => {
      if (!controller.signal.aborted) setChecks(result)
    })
    return () => controller.abort()
  }, [])

  function checkAgain() {
    setChecks(LOADING)
    void loadChecks().then(setChecks)
  }

  const apiCard =
    api.state === 'loading'
      ? { tone: 'loading' as const, headline: 'Checking…' }
      : api.state === 'ok'
        ? {
            tone: 'up' as const,
            headline: `${api.data.name} v${api.data.version}`,
            detail: `Environment: ${api.data.environment}`,
          }
        : { tone: 'down' as const, headline: 'Unreachable', detail: api.message }

  const dbCard =
    db.state === 'loading'
      ? { tone: 'loading' as const, headline: 'Checking…' }
      : db.state === 'ok' && db.data === 'Healthy'
        ? { tone: 'up' as const, headline: 'Connected', detail: 'PostgreSQL is reachable from the API' }
        : {
            tone: 'down' as const,
            headline: 'Not reachable',
            detail: db.state === 'ok' ? `Health check reported ${db.data}` : db.message,
          }

  const checking = api.state === 'loading' || db.state === 'loading'

  return (
    <main className="shell">
      <header className="masthead">
        <p className="masthead__eyebrow">IT helpdesk &amp; ticketing</p>
        <h1>Ticketline</h1>
        <p className="masthead__lede">
          Milestone 0: the API, database and frontend are wired together. Tickets arrive in M1.
        </p>
      </header>

      <section className="grid" aria-label="System status">
        <StatusCard title="API" {...apiCard} />
        <StatusCard title="Database" {...dbCard} />
      </section>

      <button type="button" className="refresh" onClick={checkAgain} disabled={checking}>
        {checking ? 'Checking…' : 'Check again'}
      </button>
    </main>
  )
}

export default App
