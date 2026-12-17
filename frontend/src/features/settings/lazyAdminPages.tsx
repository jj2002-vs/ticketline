import { lazy, useState, type ComponentType } from 'react'

type AdminPages = typeof import('./adminPages')
type PageName = 'TeamsAdminPage' | 'SlaTargetsPage' | 'CalendarsPage' | 'EmailStatusPage'

/**
 * The admin screens are a separate download: only admins open them, so nobody else pays for their code.
 * They all come from one chunk, so the first one loaded brings the others with it.
 */
let loading: Promise<AdminPages> | undefined
let loaded: AdminPages | undefined

function loadAdminPages(): Promise<AdminPages> {
  loading ??= import('./adminPages').then(
    (pages) => (loaded = pages),
    (error: unknown) => {
      loading = undefined // let the next attempt try the network again
      throw error
    },
  )
  return loading
}

/**
 * A screen that renders straight away once its code has arrived (from an earlier visit or a prefetch), and
 * otherwise suspends while it downloads. Each mount decides once, so a screen is never swapped for another
 * copy of itself mid-use, which would throw away what someone had typed.
 */
function adminPage(name: PageName): ComponentType {
  const Lazy = lazy(() => loadAdminPages().then((pages) => ({ default: pages[name] })))

  function AdminScreen() {
    const [Ready] = useState<ComponentType | undefined>(() => loaded?.[name])
    return Ready ? <Ready /> : <Lazy />
  }
  AdminScreen.displayName = `Lazy(${name})`
  return AdminScreen
}

export const TeamsAdminPage = adminPage('TeamsAdminPage')
export const SlaTargetsPage = adminPage('SlaTargetsPage')
export const CalendarsPage = adminPage('CalendarsPage')
export const EmailStatusPage = adminPage('EmailStatusPage')

/**
 * Starts the download early: when the pointer or keyboard focus reaches the Admin settings link, or at start-up
 * when the address is an admin one. A failure here is ignored: opening the page tries again and shows the page
 * error if it still can't load.
 */
export function prefetchAdminPages(): void {
  loadAdminPages().catch(() => undefined)
}
