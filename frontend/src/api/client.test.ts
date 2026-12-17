import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, request, toQueryString } from './client'

function jsonResponse(status: number, body: unknown) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('toQueryString', () => {
  it('repeats array values and skips empty ones', () => {
    expect(
      toQueryString({ status: ['Open', 'Pending'], assignee: 'me', search: '', categoryId: undefined, page: 2 }),
    ).toBe('?status=Open&status=Pending&assignee=me&page=2')
  })

  it('returns an empty string when there is nothing to send', () => {
    expect(toQueryString({ search: '', status: undefined })).toBe('')
  })

  it('encodes characters that need it', () => {
    expect(toQueryString({ search: 'printer & scanner' })).toBe('?search=printer+%26+scanner')
  })
})

describe('request', () => {
  it('sends JSON and returns the parsed body', async () => {
    const fetchMock = vi.fn().mockResolvedValue(jsonResponse(200, { id: 1042 }))
    vi.stubGlobal('fetch', fetchMock)

    const result = await request<{ id: number }>('POST', '/api/tickets', { title: 'VPN' })

    expect(result).toEqual({ id: 1042 })
    const [path, init] = fetchMock.mock.calls[0]!
    expect(path).toBe('/api/tickets')
    expect(init.method).toBe('POST')
    expect(init.credentials).toBe('same-origin')
    expect(init.headers['Content-Type']).toBe('application/json')
    expect(init.body).toBe(JSON.stringify({ title: 'VPN' }))
  })

  it('asks the browser for low priority when told to, and leaves it alone otherwise', async () => {
    const fetchMock = vi.fn().mockImplementation(async () => jsonResponse(200, {}))
    vi.stubGlobal('fetch', fetchMock)

    await request('GET', '/api/tickets?pageSize=1', undefined, { priority: 'low' })
    await request('GET', '/api/tickets/1')

    expect(fetchMock.mock.calls[0]![1].priority).toBe('low')
    expect(fetchMock.mock.calls[1]![1]).not.toHaveProperty('priority')
  })

  it('returns undefined for an empty 204 response', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 204 })))

    await expect(request('POST', '/api/auth/logout')).resolves.toBeUndefined()
  })

  it('throws ApiError with the field errors from a problem-details body', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(
        jsonResponse(400, {
          title: 'One or more validation errors occurred.',
          status: 400,
          errors: { title: ['This is required.'], categoryId: ['Choose a category from the list.'] },
        }),
      ),
    )

    const error = await request('POST', '/api/tickets', {}).catch((caught: unknown) => caught)

    expect(error).toBeInstanceOf(ApiError)
    const apiError = error as ApiError
    expect(apiError.status).toBe(400)
    expect(apiError.fieldErrors).toEqual({
      title: ['This is required.'],
      categoryId: ['Choose a category from the list.'],
    })
    expect(apiError.summary).toBe('This is required.')
  })

  it('uses the detail as the summary when there are no field errors', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(
        jsonResponse(409, {
          title: 'Ticket changed',
          detail: 'Someone else updated this ticket while you were editing it. Reload it and try again.',
        }),
      ),
    )

    const error = (await request('PATCH', '/api/tickets/1042', {}).catch((caught: unknown) => caught)) as ApiError

    expect(error.status).toBe(409)
    expect(error.title).toBe('Ticket changed')
    expect(error.summary).toMatch(/Someone else updated this ticket/)
  })

  it('copes with an error response that has no JSON body', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('Bad gateway', { status: 502, statusText: 'Bad Gateway' })))

    const error = (await request('GET', '/api/tickets').catch((caught: unknown) => caught)) as ApiError

    expect(error).toBeInstanceOf(ApiError)
    expect(error.status).toBe(502)
    expect(error.summary).toBe('Bad Gateway')
  })
})

describe('ApiError.summary', () => {
  it('prefers the first field error, then the detail, then the title', () => {
    expect(new ApiError(400, 'Bad', 'Detail', { body: ['Write a message first.'] }).summary).toBe('Write a message first.')
    expect(new ApiError(401, 'Sign-in failed', 'Email or password is incorrect.').summary).toBe('Email or password is incorrect.')
    expect(new ApiError(403, 'Forbidden').summary).toBe('Forbidden')
  })
})
