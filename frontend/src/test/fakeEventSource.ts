import { vi } from 'vitest'

/**
 * A stand-in for the browser's EventSource (jsdom has none). Install it with `installFakeEventSource()`,
 * then drive connections from the test: `latest().open()`, `.send({...})`, `.fail()`.
 */
export class FakeEventSource {
  static instances: FakeEventSource[] = []

  onopen: ((event: Event) => void) | null = null
  onmessage: ((event: MessageEvent<string>) => void) | null = null
  onerror: ((event: Event) => void) | null = null
  closed = false
  readonly url: string

  constructor(url: string) {
    this.url = url
    FakeEventSource.instances.push(this)
  }

  close() {
    this.closed = true
  }

  open() {
    this.onopen?.(new Event('open'))
  }

  send(data: unknown) {
    this.onmessage?.(new MessageEvent('message', { data: JSON.stringify(data) }))
  }

  fail() {
    this.onerror?.(new Event('error'))
  }
}

export function installFakeEventSource() {
  FakeEventSource.instances = []
  vi.stubGlobal('EventSource', FakeEventSource)
}

/** The most recent connection the app opened. */
export function latestSource(): FakeEventSource {
  const source = FakeEventSource.instances.at(-1)
  if (!source) throw new Error('No live connection was opened.')
  return source
}

let nextId = 1

/** A live event as the server sends it. */
export function liveEvent(kind: string, extra: Record<string, unknown> = {}) {
  return { id: nextId++, kind, at: new Date().toISOString(), ...extra }
}
