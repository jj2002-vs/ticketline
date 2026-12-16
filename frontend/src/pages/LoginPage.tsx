import { useState, type FormEvent } from 'react'
import { Link, Navigate, useLocation, useNavigate } from 'react-router'
import { ApiError } from '../api/client'
import { useAuth } from '../auth/useAuth'
import { Logo } from '../components/Badges'

// Must match the API's Seed:DemoPassword; override with VITE_DEMO_PASSWORD (see .env.example).
const DEMO_PASSWORD = import.meta.env.VITE_DEMO_PASSWORD || 'Demo#Password1'
const DEMO_ACCOUNTS = [
  { role: 'Staff', email: 'staff@ticketline.test', who: 'Priya Shah, Finance' },
  { role: 'Agent', email: 'agent@ticketline.test', who: 'Tom Reid, IT Service Desk' },
  { role: 'Admin', email: 'admin@ticketline.test', who: 'Alex Morgan, IT Service Desk' },
]
const SHOW_DEMO_ACCOUNTS = import.meta.env.DEV || import.meta.env.VITE_SHOW_DEMO_ACCOUNTS === 'true'

export function LoginPage() {
  const { user, signIn } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const from = (location.state as { from?: string } | null)?.from ?? '/tickets'

  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  if (user) return <Navigate to={from} replace />

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await signIn(email, password, rememberMe)
      navigate(from, { replace: true })
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.summary : 'Sign-in failed. Check your connection and try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <main className="login">
      <div className="login__card">
        <Logo />
        <h1>Sign in</h1>
        <p className="muted">IT help, tracked from first report to fix.</p>

        <form onSubmit={submit} noValidate>
          {error && (
            <p className="error-banner" role="alert">
              {error}
            </p>
          )}
          <label className="field">
            <span className="field__label">Email</span>
            <input className="input" type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} required />
          </label>
          <label className="field">
            <span className="field__label">Password</span>
            <input className="input" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
          </label>
          <label className="checkbox">
            <input type="checkbox" checked={rememberMe} onChange={(e) => setRememberMe(e.target.checked)} />
            <span>Keep me signed in</span>
          </label>
          <button type="submit" className="btn btn--primary btn--block" disabled={busy}>
            {busy ? 'Signing in…' : 'Sign in'}
          </button>
        </form>

        {SHOW_DEMO_ACCOUNTS && (
          <section className="demo" aria-label="Demo accounts">
            <h2>Try a demo account</h2>
            <ul>
              {DEMO_ACCOUNTS.map((account) => (
                <li key={account.email}>
                  <button
                    type="button"
                    className="demo__account"
                    onClick={() => {
                      setEmail(account.email)
                      setPassword(DEMO_PASSWORD)
                    }}
                  >
                    <strong>{account.role}</strong>
                    <span className="muted small">{account.who}</span>
                  </button>
                </li>
              ))}
            </ul>
          </section>
        )}
      </div>
    </main>
  )
}

export function NotFoundPage() {
  return (
    <main className="login">
      <div className="login__card">
        <h1>Page not found</h1>
        <p className="muted">That address doesn't match anything in Ticketline.</p>
        <Link className="btn btn--primary" to="/tickets">
          Go to tickets
        </Link>
      </div>
    </main>
  )
}
