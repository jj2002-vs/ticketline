import { useEffect, useRef, type ReactNode } from 'react'

/**
 * The frame every admin settings screen shares: its own main landmark, the page title, and a heading that takes
 * focus on arrival (from the header link or the sub-nav), so screen readers start at the top of the new page.
 */
export function AdminPage({
  id,
  title,
  intro,
  children,
}: {
  /** Used for the heading's id: admin-{id}-heading. */
  id: string
  title: string
  intro: ReactNode
  children: ReactNode
}) {
  const heading = useRef<HTMLHeadingElement>(null)
  const headingId = `admin-${id}-heading`

  useEffect(() => {
    heading.current?.focus()
  }, [])

  return (
    <main className="admin" aria-labelledby={headingId}>
      <title>{`${title} · Ticketline`}</title>
      <div className="admin__inner">
        <header className="admin__header">
          <h1 id={headingId} className="admin__heading" tabIndex={-1} ref={heading}>
            {title}
          </h1>
          <p className="muted">{intro}</p>
        </header>

        {children}
      </div>
    </main>
  )
}
