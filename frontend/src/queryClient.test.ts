import { describe, expect, it } from 'vitest'
import { ApiError } from './api/client'
import { ME_KEY } from './auth/useAuth'
import { createQueryClient, FRESH_FOR_MS, shouldRetry } from './queryClient'

describe('shouldRetry', () => {
  it('retries network failures and server errors, up to twice', () => {
    expect(shouldRetry(0, new TypeError('Failed to fetch'))).toBe(true)
    expect(shouldRetry(1, new ApiError(503, 'Service Unavailable'))).toBe(true)
    expect(shouldRetry(2, new ApiError(503, 'Service Unavailable'))).toBe(false)
  })

  it('never retries an answer the API meant, like 400, 401, 403, 404 or 409', () => {
    for (const status of [400, 401, 403, 404, 409]) {
      expect(shouldRetry(0, new ApiError(status, 'No'))).toBe(false)
    }
  })
})

describe('createQueryClient', () => {
  it('treats data as fresh for 15 seconds, so returning to the tab straight away refetches nothing', () => {
    expect(FRESH_FOR_MS).toBe(15_000)
    expect(createQueryClient().getDefaultOptions().queries?.staleTime).toBe(FRESH_FOR_MS)
  })

  it('forgets the signed-in user when a change comes back 401', async () => {
    const client = createQueryClient()
    client.setQueryData(ME_KEY, { id: 'u1' })

    const mutation = client.getMutationCache().build(client, {
      mutationFn: () => Promise.reject(new ApiError(401, 'Unauthorized')),
    })
    await mutation.execute(undefined).catch(() => {})

    expect(client.getQueryData(ME_KEY)).toBeNull()
  })

  it('keeps the user signed in for other failures', async () => {
    const client = createQueryClient()
    client.setQueryData(ME_KEY, { id: 'u1' })

    const mutation = client.getMutationCache().build(client, {
      mutationFn: () => Promise.reject(new ApiError(409, 'Conflict')),
    })
    await mutation.execute(undefined).catch(() => {})

    expect(client.getQueryData(ME_KEY)).toEqual({ id: 'u1' })
  })
})
