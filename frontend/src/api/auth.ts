export interface SessionUser {
  id: string
  userName: string
}

async function readUser(response: Response): Promise<SessionUser | null> {
  if (response.status === 401) return null
  if (!response.ok) throw new Error('Authentication request failed')
  const user: SessionUser = await response.json()
  if (typeof user?.id !== 'string' || typeof user.userName !== 'string') {
    throw new Error('Invalid session response')
  }
  return user
}

export async function requestAntiforgeryToken(signal?: AbortSignal): Promise<string> {
  // A2 rotates the antiforgery cookie on authentication changes.
  const tokenResponse = await fetch('/api/auth/antiforgery', { cache: 'no-store', signal })
  if (!tokenResponse.ok) throw new Error('Antiforgery request failed')
  const { requestToken } = await tokenResponse.json()
  if (typeof requestToken !== 'string' || !requestToken) throw new Error('Invalid antiforgery response')
  return requestToken
}

async function post(path: 'login' | 'logout', credentials?: { userName: string; password: string }) {
  const requestToken = await requestAntiforgeryToken()
  return fetch(`/api/auth/${path}`, {
    method: 'POST',
    cache: 'no-store',
    headers: {
      'X-CSRF-TOKEN': requestToken,
      ...(credentials && { 'Content-Type': 'application/json' }),
    },
    body: credentials && JSON.stringify(credentials),
  })
}

export async function readSession(signal: AbortSignal): Promise<SessionUser | null> {
  return readUser(await fetch('/api/auth/session', { cache: 'no-store', signal }))
}

export async function login(userName: string, password: string): Promise<SessionUser | null> {
  return readUser(await post('login', { userName, password }))
}

export async function logout(): Promise<void> {
  if (!(await post('logout')).ok) throw new Error('Logout request failed')
}
