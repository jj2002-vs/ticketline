import { Suspense } from 'react'
import { NavLink, Outlet } from 'react-router'
import { RouteLoading } from '../../components/RouteLoading'
import './AdminLayout.css'

const SECTIONS = [
  { to: '/admin/teams', label: 'Teams' },
  { to: '/admin/sla', label: 'SLA targets' },
  { to: '/admin/calendars', label: 'Working hours' },
  { to: '/admin/email', label: 'Email' },
] as const

/**
 * The admin screens share one sub-nav above the page. NavLink marks the current one with aria-current.
 * The screens themselves are a separate download, so the tabs show straight away and the screen follows.
 */
export function AdminLayout() {
  return (
    <div className="admin-layout">
      <nav className="admin-tabs" aria-label="Admin settings">
        <ul className="admin-tabs__list">
          {SECTIONS.map((section) => (
            <li key={section.to}>
              <NavLink to={section.to} className="admin-tabs__link">
                {section.label}
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <Suspense fallback={<RouteLoading label="Loading admin settings" className="admin" />}>
        <Outlet />
      </Suspense>
    </div>
  )
}
