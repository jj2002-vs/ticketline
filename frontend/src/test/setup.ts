import '@testing-library/jest-dom/vitest'
import { cleanup, configure } from '@testing-library/react'
import { afterEach, vi } from 'vitest'

// findBy*/waitFor give up after 1 s by default, which a busy two-core CI runner can miss while
// rendering a whole route. Waiting longer only matters when a test would otherwise fail.
configure({ asyncUtilTimeout: 3000 })

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
})

// jsdom has no <dialog> methods; give components the minimum they need.
if (typeof HTMLDialogElement !== 'undefined' && !HTMLDialogElement.prototype.showModal) {
  HTMLDialogElement.prototype.showModal = function showModal(this: HTMLDialogElement) {
    this.open = true
  }
  HTMLDialogElement.prototype.close = function close(this: HTMLDialogElement) {
    this.open = false
    this.dispatchEvent(new Event('close'))
  }
}

// jsdom doesn't implement window.scrollTo (React Router's ScrollRestoration calls it).
window.scrollTo = vi.fn() as unknown as typeof window.scrollTo
