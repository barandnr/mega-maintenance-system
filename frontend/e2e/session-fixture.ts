import { test as base, type Page } from '@playwright/test'

export { expect } from '@playwright/test'

// The general UI suite runs over HTTP. Real A2 authentication is covered separately over HTTPS.
export const test = base.extend({
  page: async ({ page }, use) => {
    let userName: string | null = null
    const summary = () => ({ id: '00000000-0000-4000-8000-000000000001', userName })
    await page.context().route('**/api/auth/*', async (route) => {
      switch (new URL(route.request().url()).pathname) {
        case '/api/auth/session':
          await route.fulfill(userName ? { json: summary() } : { status: 401 })
          break
        case '/api/auth/antiforgery':
          await route.fulfill({ json: { requestToken: 'ui-fixture-csrf' } })
          break
        case '/api/auth/login': {
          const credentials = route.request().postDataJSON()
          if (credentials.password !== 'ui-fixture-password') {
            await route.fulfill({ status: 401 })
            return
          }
          userName = credentials.userName
          await route.fulfill({ json: summary() })
          break
        }
        case '/api/auth/logout':
          userName = null
          await route.fulfill({ status: 204 })
          break
        default:
          await route.fulfill({ status: 404 })
      }
    })
    await use(page)
  },
})

export async function fillLogin(page: Page, userName = 'pilot-operator') {
  await page.getByLabel('Kullanıcı adı', { exact: true }).fill(userName)
  await page.getByLabel('Parola', { exact: true }).fill('ui-fixture-password')
}

export async function signIn(page: Page, userName?: string) {
  await fillLogin(page, userName)
  await page.getByRole('button', { name: 'Giriş Yap' }).click()
}
