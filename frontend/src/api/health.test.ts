import { checkHealth } from './health'

function mockResponse(body: string, status = 200, contentType: string | null = 'application/json') {
  vi.stubGlobal(
    'fetch',
    vi.fn().mockResolvedValue(
      new Response(body, {
        status,
        headers: contentType ? { 'Content-Type': contentType } : undefined,
      }),
    ),
  )
}

it('requests the health endpoint without caching and forwards cancellation', async () => {
  mockResponse('{"status":"healthy"}')
  const controller = new AbortController()

  await expect(checkHealth(controller.signal)).resolves.toBe('healthy')
  expect(fetch).toHaveBeenCalledWith('/api/health', {
    method: 'GET',
    cache: 'no-store',
    headers: { Accept: 'application/json' },
    signal: controller.signal,
  })
})

it('accepts a JSON content type with charset parameters', async () => {
  mockResponse('{"status":"healthy"}', 200, 'Application/JSON; charset=utf-8')
  await expect(checkHealth(new AbortController().signal)).resolves.toBe('healthy')
})

it.each(['{}', 'null', '[]', '"healthy"', '{"status":"unhealthy"}', '{"status":true}', '{broken'])(
  'rejects an unexpected JSON body safely: %s',
  async (body) => {
    mockResponse(body)
    await expect(checkHealth(new AbortController().signal)).resolves.toBe('unexpected')
  },
)

it.each(['text/html', 'application/json-invalid', null])(
  'rejects unexpected content type %s',
  async (type) => {
    mockResponse('{"status":"healthy"}', 200, type)
    await expect(checkHealth(new AbortController().signal)).resolves.toBe('unexpected')
  },
)

it.each([404, 500, 503])('handles an HTTP %i as an unavailable backend', async (status) => {
  mockResponse('synthetic server error', status)
  await expect(checkHealth(new AbortController().signal)).resolves.toBe('unreachable')
})

it('handles a network failure without exposing its internal message', async () => {
  vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('synthetic internal detail')))
  await expect(checkHealth(new AbortController().signal)).resolves.toBe('unreachable')
})

it('propagates cancellation during the connection', async () => {
  const controller = new AbortController()
  controller.abort()
  const error = new DOMException('Aborted', 'AbortError')
  vi.stubGlobal('fetch', vi.fn().mockRejectedValue(error))
  await expect(checkHealth(controller.signal)).rejects.toBe(error)
})

it('propagates cancellation while reading a response body', async () => {
  const controller = new AbortController()
  const error = new DOMException('Aborted', 'AbortError')
  vi.stubGlobal(
    'fetch',
    vi.fn().mockResolvedValue({
      ok: true,
      headers: new Headers({ 'Content-Type': 'application/json' }),
      json: () => {
        controller.abort()
        return Promise.reject(error)
      },
    }),
  )
  await expect(checkHealth(controller.signal)).rejects.toBe(error)
})
