import { expect, test } from '@playwright/test'

test('trusted HTTPS login, CSRF, session cookie, logout and replay', async ({ page, context, browser }) => {
  const url = process.env.MEGA_AUTH_TEST_URL!
  const userName = process.env.MEGA_AUTH_TEST_USER!
  const password = process.env.MEGA_AUTH_TEST_PASSWORD!
  expect(new URL(url).protocol).toBe('https:')
  // A real navigation and fetch use Chromium's certificate verification; no TLS bypass is configured.
  await page.goto(`${url}/api/health`)
  const invoke = (path: string, token?: string, body?: object) => page.evaluate(async ({ path, token, body }) => {
    const response = await fetch(path, {
      method: body || token ? 'POST' : 'GET',
      headers: { ...(token ? { 'X-CSRF-TOKEN': token } : {}), ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
    })
    return { status: response.status, body: await response.text(), cache: response.headers.get('cache-control') }
  }, { path, token, body })
  const token = async () => JSON.parse((await invoke('/api/auth/antiforgery')).body).requestToken as string
  const credentials = { userName, password }
  const bad = await invoke('/api/auth/login', undefined, credentials)
  expect(bad.status).toBe(400)
  const anonymousToken = await token()
  const login = await invoke('/api/auth/login', anonymousToken, credentials)
  expect(login.status).toBe(200)
  expect(login.cache).toContain('no-store')
  expect(Object.keys(JSON.parse(login.body)).sort()).toEqual(['id', 'userName'])
  expect(login.body).not.toContain(password)
  const cookies = await context.cookies(url)
  const cookie = cookies.find(cookie => cookie.name === '__Host-MegaSession')!
  expect(cookie).toMatchObject({ httpOnly: true, secure: true, sameSite: 'Lax', path: '/', domain: 'localhost', expires: -1 })
  expect(await page.evaluate(() => document.cookie)).not.toContain('__Host-MegaSession')
  expect(await page.evaluate(() => [localStorage.length, sessionStorage.length])).toEqual([0, 0])
  expect((await invoke('/api/auth/session')).status).toBe(200)
  expect((await invoke('/api/auth/logout', anonymousToken)).status).toBe(400)
  expect((await invoke('/api/auth/logout-all', 'broken')).status).toBe(400)
  const authToken = await token()
  expect(authToken).not.toBe(anonymousToken)
  expect((await invoke('/api/auth/logout', authToken)).status).toBe(204)
  expect((await invoke('/api/auth/session')).status).toBe(401)
  expect((await invoke('/api/auth/logout', await token())).status).toBe(204)
  const replay = await browser.newContext()
  await replay.addCookies([cookie])
  const replayPage = await replay.newPage()
  await replayPage.goto(`${url}/api/health`)
  expect(await replayPage.evaluate(async () => (await fetch('/api/auth/session')).status)).toBe(401)
  await replay.close()
  expect((await invoke('/api/auth/login', await token(), credentials)).status).toBe(200)
  const renewed = (await context.cookies(url)).find(cookie => cookie.name === '__Host-MegaSession')!
  expect(renewed.value).not.toBe(cookie.value)
  expect((await invoke('/api/auth/logout-all', await token())).status).toBe(204)
})
