import type { Page } from '@playwright/test'
import { expect, signIn, test } from './session-fixture'

const terminalPath = '/terminaller/term-ege'
const islandListPath = terminalPath + '/dolum-adalari'
const islandDetailPath = islandListPath + '/ege-ada-01'
const terminalRecord = { id: '7f77bea1-47c0-4991-8b89-b4d6b6b8da68', displayName: 'Ege Dağıtım Terminali' }

async function openDashboard(page: Page) {
  await page.goto('/giris')
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
}

test('follows the island route with keyboard focus, history, titles and preserved terminal filters', async ({ page, isMobile }) => {
  await page.route('**/api/terminals', (route) => route.fulfill({ json: [terminalRecord] }))
  await openDashboard(page)
  const filters = '?q=Ege&durum=unknown'
  // Island routes still use demo IDs. Enter that flow through its existing return link.
  await page.goto(islandListPath + filters)
  const main = page.getByRole('main')
  await main.getByRole('link', { name: 'Terminal detayına dön', exact: true }).press('Enter')
  await expect(page).toHaveURL(terminalPath + filters)
  const terminalHeading = main.getByRole('heading', { name: /Ege Dağıtım Terminali/, level: 1 })
  await expect(terminalHeading).toBeFocused()
  await main.getByRole('link', { name: /Dolum Adaları/ }).press('Enter')
  await expect(page).toHaveURL(islandListPath + filters)
  const listHeading = main.getByRole('heading', { name: 'Dolum Adaları', level: 1 })
  await expect(listHeading).toBeFocused()
  await expect(page).toHaveTitle('Dolum Adaları · Ege Dağıtım Terminali (Örnek) | MEGA Maintenance System')

  await page.keyboard.press('Tab')
  const firstIsland = main.getByRole('link', { name: 'Dolum Adası 1', exact: true })
  await expect(firstIsland).toBeFocused()
  await page.keyboard.press('Enter')
  const detailHeading = main.getByRole('heading', { name: 'Dolum Adası 1', level: 1 })
  await expect(detailHeading).toBeFocused()
  await expect(page).toHaveURL(islandDetailPath + filters)
  await expect(page).toHaveTitle('Dolum Adası 1 · Ege Dağıtım Terminali (Örnek) | MEGA Maintenance System')
  await page.goBack()
  await expect(listHeading).toBeFocused()
  await page.goForward()
  await expect(detailHeading).toBeFocused()
  await page.reload()
  await expect(detailHeading).toBeVisible()

  const breadcrumb = page.getByRole('navigation', { name: 'Konum yolu' })
  if (isMobile) {
    await expect(breadcrumb).toHaveCount(0)
    await main.getByRole('link', { name: 'Dolum adalarına dön' }).tap()
    await expect(page).toHaveURL(islandListPath + filters)
    await main.getByRole('link', { name: 'Terminal detayına dön' }).tap()
    await expect(page).toHaveURL(terminalPath + filters)
    await main.getByRole('link', { name: 'Terminallere dön' }).tap()
  } else {
    await expect(breadcrumb.getByRole('listitem')).toHaveText([
      'Çalışma Alanı', 'Terminaller', 'Ege Dağıtım Terminali (Örnek)', 'Dolum Adaları', 'Dolum Adası 1',
    ])
    await expect(breadcrumb.locator('[aria-current="page"]')).toHaveText('Dolum Adası 1')
    await expect(breadcrumb.getByRole('link', { name: /Ege Dağıtım Terminali/ })).toHaveAttribute('href', terminalPath + filters)
    await expect(breadcrumb.getByRole('link', { name: 'Dolum Adaları', exact: true })).toHaveAttribute('href', islandListPath + filters)
    await breadcrumb.getByRole('link', { name: 'Terminaller', exact: true }).press('Enter')
  }
  await expect(page).toHaveURL('/terminaller' + filters)
  await expect(main.getByRole('searchbox', { name: 'Terminal ara' })).toHaveValue('Ege')
  await expect(main.getByRole('combobox', { name: 'Durum' })).toHaveValue('unknown')
  await expect(main.getByRole('link', { name: terminalRecord.displayName, exact: true }))
    .toHaveAttribute('href', `/terminaller/${terminalRecord.id}${filters}`)
})

test('guards direct island URLs and rejects a real demo island under the wrong terminal', async ({ page }) => {
  await page.goto(islandDetailPath)
  await expect(page).toHaveURL('/giris')
  await openDashboard(page)

  await page.goto(islandListPath)
  const records = page.getByRole('list', { name: 'Dolum adası kayıtları' }).getByRole('listitem')
  await expect(records).toHaveCount(5)
  await page.reload()
  await expect(records).toHaveCount(5)
  await page.goto(islandDetailPath)
  await expect(page.getByRole('heading', { name: 'Dolum Adası 1', level: 1 })).toBeVisible()
  await page.goto('/terminaller/term-marmara/dolum-adalari/ege-ada-01')
  await expect(page.getByRole('heading', { name: 'Dolum adası bulunamadı', level: 1 })).toBeVisible()
  await page.getByRole('link', { name: 'Dolum adalarına dön' }).click()
  await expect(page).toHaveURL('/terminaller/term-marmara/dolum-adalari')
  await expect(records).toHaveCount(6)
})

test('fits island navigation in both themes at the desktop breakpoint', async ({ page, isMobile }) => {
  await page.setViewportSize(isMobile ? { width: 393, height: 850 } : { width: 1024, height: 800 })
  await page.emulateMedia({ colorScheme: 'light' })
  await openDashboard(page)
  await page.goto('/terminaller/term-anadolu/dolum-adalari/anadolu-ada-01')
  await expect(page.getByRole('heading', { name: 'Dolum Adası 1', level: 1 })).toBeVisible()
  await page.evaluate(() => document.fonts.ready)
  const fitsViewport = () => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)
  expect(await fitsViewport()).toBe(true)
  await page.getByRole('button', { name: 'Koyu temaya geç' }).click()
  await expect(page.locator('html')).toHaveClass('dark')
  expect(await fitsViewport()).toBe(true)
})

test.describe('narrow touch island screens', () => {
  test.use({ isMobile: true, hasTouch: true })

  for (const width of [320, 393]) {
    test(`fits the island list and detail in both themes at ${width}px`, async ({ page }) => {
      await page.setViewportSize({ width, height: 760 })
      await page.emulateMedia({ colorScheme: 'light' })
      await openDashboard(page)
      await page.goto(islandListPath)
      const firstIsland = page.getByRole('link', { name: 'Dolum Adası 1', exact: true })
      await expect(firstIsland).toBeVisible()
      await page.evaluate(() => document.fonts.ready)
      const contentWidth = () => page.evaluate(() => document.documentElement.scrollWidth)
      expect(await contentWidth()).toBe(width)
      await firstIsland.tap()
      await expect(page.getByRole('heading', { name: 'Dolum Adası 1', level: 1 })).toBeVisible()
      expect(await contentWidth()).toBe(width)
      await page.getByRole('button', { name: 'Koyu temaya geç' }).tap()
      await expect(page.locator('html')).toHaveClass('dark')
      expect(await contentWidth()).toBe(width)
      await page.getByRole('link', { name: 'Dolum adalarına dön' }).tap()
      await expect(firstIsland).toBeVisible()
      expect(await contentWidth()).toBe(width)
    })
  }
})
