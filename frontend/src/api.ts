export type ApiStatus = {
  name: string
  version: string
  environment: string
  serverTimeUtc: string
}

export type HealthState = 'Healthy' | 'Degraded' | 'Unhealthy'

export async function getApiStatus(signal?: AbortSignal): Promise<ApiStatus> {
  const response = await fetch('/api/status', { signal })
  if (!response.ok) {
    throw new Error(`API returned ${response.status}`)
  }
  return (await response.json()) as ApiStatus
}

// ASP.NET Core health checks answer 200 when healthy and 503 when not,
// but always send the overall state as plain text in the body.
export async function getHealth(signal?: AbortSignal): Promise<HealthState> {
  const response = await fetch('/health', { signal })
  const body = (await response.text()).trim()
  if (body === 'Healthy' || body === 'Degraded' || body === 'Unhealthy') {
    return body
  }
  throw new Error(`Unexpected health response (${response.status})`)
}
