/** An error response from the API, carrying its problem details. */
export class ApiError extends Error {
  readonly status: number
  readonly title: string
  readonly detail: string | undefined
  /** Validation messages by field name, e.g. { title: ['This is required.'] }. */
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, title: string, detail?: string, fieldErrors: Record<string, string[]> = {}) {
    super(detail ?? title)
    this.name = 'ApiError'
    this.status = status
    this.title = title
    this.detail = detail
    this.fieldErrors = fieldErrors
  }

  /** The first message worth showing a person. */
  get summary(): string {
    const firstFieldError = Object.values(this.fieldErrors)[0]?.[0]
    return firstFieldError ?? this.detail ?? this.title
  }

  /** The first message for each field, e.g. { title: 'This is required.' }, for forms that show one per field. */
  get fieldMessages(): Record<string, string | undefined> {
    return Object.fromEntries(Object.entries(this.fieldErrors).map(([field, messages]) => [field, messages[0]]))
  }
}

/** Shown when a request got no answer from the API (offline, or the server couldn't be reached). */
export const OFFLINE_MESSAGE = "Couldn't reach Ticketline. Check your connection and try again."

/** What to tell someone about a failed request: the API's own message, or `fallback` if it never answered. */
export function messageFor(error: unknown, fallback = OFFLINE_MESSAGE): string {
  return error instanceof ApiError ? error.summary : fallback
}

/** The body of an error response (RFC 9457 problem details), as the API sends it. */
export interface ProblemDetails {
  type?: string
  title?: string
  status?: number
  detail?: string
  instance?: string
  /** Validation messages by request field. */
  errors?: Record<string, string[]>
  traceId?: string
}

type Method = 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'

export interface RequestOptions {
  /** Let the request finish even if the page is closed or reloaded meanwhile (small bodies only). */
  keepalive?: boolean
  /**
   * 'low' for background extras (queue counts, notifications), so the browser sends what's on screen first.
   * Browsers allow only a few requests at a time to one server over HTTP/1.1.
   */
  priority?: RequestPriority
}

/**
 * Calls the API on the same origin, so the session cookie goes along automatically.
 * Throws ApiError for any non-2xx response.
 */
export async function request<T>(method: Method, path: string, body?: unknown, options: RequestOptions = {}): Promise<T> {
  const response = await fetch(path, {
    method,
    credentials: 'same-origin',
    ...(options.keepalive ? { keepalive: true } : {}),
    ...(options.priority ? { priority: options.priority } : {}),
    headers: body === undefined ? { Accept: 'application/json' } : { Accept: 'application/json', 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })

  const text = await response.text()
  let data: unknown = undefined
  if (text) {
    try {
      data = JSON.parse(text)
    } catch {
      data = undefined
    }
  }

  if (!response.ok) {
    const problem = (data ?? {}) as ProblemDetails
    throw new ApiError(
      response.status,
      problem.title ?? (response.statusText || 'Request failed'),
      problem.detail,
      problem.errors ?? {},
    )
  }

  return data as T
}

/** Builds "?a=1&status=Open&status=Pending", skipping empty values. */
export function toQueryString(params: Record<string, string | number | string[] | undefined>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value === undefined || value === '') continue
    if (Array.isArray(value)) {
      for (const item of value) search.append(key, item)
    } else {
      search.append(key, String(value))
    }
  }
  const query = search.toString()
  return query ? `?${query}` : ''
}
