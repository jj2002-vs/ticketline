import { NavLink, Outlet } from 'react-router'
import './settings.css'

const SECTIONS = [
  { to: '/admin/teams', label: 'Teams' },
  { to: '/admin/sla', label: 'SLA targets' },
  { to: '/admin/calendars', label: 'Working hours' },
] as const

/** The admin screens share one sub-nav above the page. NavLink marks the current one with aria-current. */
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
      <Outlet />
    </div>
  )
}
