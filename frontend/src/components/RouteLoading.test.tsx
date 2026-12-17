import { act, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { RouteLoading } from './RouteLoading'

afterEach(() => {
  vi.useRealTimers()
})

describe('RouteLoading', () => {
  it('holds the screen’s place and says it’s loading only if the wait is noticeable', () => {
    vi.useFakeTimers()
    render(<RouteLoading label="Loading admin settings" className="admin" />)

    const main = screen.getByRole('main')
    expect(main).toHaveClass('route-loading', 'admin')
    expect(main).toHaveAttribute('aria-busy', 'true')
    expect(screen.getByRole('status')).toHaveTextContent('')

    act(() => vi.advanceTimersByTime(300))
    expect(screen.getByRole('status')).toHaveTextContent('Loading admin settings…')
  })
})
