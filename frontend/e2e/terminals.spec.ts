import type { Page } from '@playwright/test'
import { expect, signIn, test } from './session-fixture'

async function openDashboard(page: Page) {
  await page.goto('/giris')
  await signIn(page)
  await expect(page.getByRole('heading', { name: 'Ana Panel', exact: true })).toBeVisible()
}

test('moves keyboard focus through the list, detail, and browser history', async ({ page, isMobile }) => {
  await openDashboard(page)
  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).press('Enter')
  await page.getByRole('link', { name: 'Terminaller', exact: true }).press('Enter')
  const list = page.getByRole('heading', { name: 'Terminaller', exact: true, level: 1 })
  await expect(list).toBeFocused()
  await expect(page).toHaveTitle('Terminaller | MEGA Maintenance System')
  await expect(page.getByRole('dialog')).toHaveCount(0)

  await page.keyboard.press('Tab')
  await expect(page.getByRole('searchbox', { name: 'Terminal ara' })).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('combobox', { name: 'Durum' })).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: /Marmara Dolum Terminali/ })).toBeFocused()
  await page.keyboard.press('Enter')

  const detail = page.getByRole('heading', { name: 'Marmara Dolum Terminali (Örnek)', level: 1 })
  await expect(detail).toBeFocused()
  await expect(page).toHaveTitle('Marmara Dolum Terminali (Örnek) | MEGA Maintenance System')
  await page.goBack()
  await expect(page).toHaveURL('/terminaller')
  await expect(list).toBeFocused()
  await page.goForward()
  await expect(page).toHaveURL('/terminaller/term-marmara')
  await expect(detail).toBeFocused()
  await page.reload()
  await expect(detail).toBeVisible()
})

test('preserves URL filters in history, after reload, and through terminal return links', async ({ page, isMobile }) => {
  await openDashboard(page)
  await page.goto('/terminaller?q=BATI')
  const query = page.getByRole('searchbox', { name: 'Terminal ara' })
  const status = page.getByRole('combobox', { name: 'Durum' })
  const ege = page.getByRole('link', { name: /Ege Dağıtım Terminali/ })
  const breadcrumb = page.getByRole('navigation', { name: 'Konum yolu' })
  const filters = '?q=BATI&durum=planned-maintenance'
  const listUrl = '/terminaller' + filters
  const detailUrl = '/terminaller/term-ege' + filters

  await expect(query).toHaveValue('BATI')
  await expect(page.getByRole('status')).toHaveText('2 terminal')
  await query.fill('BAT')
  await query.fill('BATI')
  await status.selectOption({ label: 'Planlı Bakım' })
  await expect(page).toHaveURL(listUrl)
  await expect(page.getByRole('status')).toHaveText('1 terminal')
  await ege.click()
  await expect(page).toHaveURL(detailUrl)
  await page.goBack()
  await expect(page).toHaveURL(listUrl)
  await expect(query).toHaveValue('BATI')
  await expect(status).toHaveValue('planned-maintenance')
  await page.goForward()
  await expect(page).toHaveURL(detailUrl)
  await page.reload()
  await expect(page.getByRole('heading', { name: /Ege Dağıtım Terminali/, level: 1 })).toBeVisible()

  if (isMobile) {
    await expect(breadcrumb).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Menüyü aç' })).toBeVisible()
    await page.getByRole('link', { name: 'Terminallere dön' }).click()
  } else {
    await expect(breadcrumb.getByRole('listitem')).toHaveText([
      'Çalışma Alanı', 'Terminaller', 'Ege Dağıtım Terminali (Örnek)',
    ])
    await expect(breadcrumb.locator('[aria-current="page"]')).toHaveText('Ege Dağıtım Terminali (Örnek)')
    await breadcrumb.getByRole('link', { name: 'Terminaller', exact: true }).press('Enter')
  }
  await expect(page).toHaveURL(listUrl)
  await expect(page.getByRole('heading', { name: 'Terminaller', level: 1 })).toBeFocused()
  await expect(query).toHaveValue('BATI')
  await expect(status).toHaveValue('planned-maintenance')
  await expect(page.getByRole('status')).toHaveText('1 terminal')
  await page.reload()
  await expect(query).toHaveValue('BATI')
  await expect(status).toHaveValue('planned-maintenance')
  await expect(page.getByRole('status')).toHaveText('1 terminal')
})

test('guards direct terminal URLs and browser history after sign-out', async ({ page, isMobile }) => {
  await page.goto('/terminaller/term-ege')
  await expect(page).toHaveURL('/giris')
  await expect(page.getByRole('heading', { name: /Ege Dağıtım Terminali/ })).toHaveCount(0)

  await openDashboard(page)
  await page.goto('/terminaller/term-ege')
  await expect(page.getByRole('heading', { name: /Ege Dağıtım Terminali/, level: 1 })).toBeVisible()
  await page.goto('/terminaller/bilinmeyen')
  await expect(page.getByRole('heading', { name: 'Terminal bulunamadı' })).toBeVisible()
  await page.getByRole('link', { name: 'Terminallere dön' }).click()
  await expect(page).toHaveURL('/terminaller')

  if (isMobile) await page.getByRole('button', { name: 'Menüyü aç' }).click()
  await page.getByRole('button', { name: 'Çıkış Yap' }).click()
  await expect(page).toHaveURL('/giris')
  await page.goBack()
  await expect(page).toHaveURL('/giris')
  await expect(page.getByRole('heading', { name: 'Oturum Başlat' })).toBeVisible()
})

test('opens a dashboard terminal detail in a new tab with a modified click', async ({ page }) => {
  await openDashboard(page)
  const link = page.getByRole('link', { name: /Ege Dağıtım Terminali/ })
  const [opened] = await Promise.all([
    page.context().waitForEvent('page'),
    page.context().waitForEvent('request', {
      predicate: (request) => request.isNavigationRequest() &&
        new URL(request.url()).pathname === '/terminaller/term-ege',
    }),
    link.click({ modifiers: ['ControlOrMeta'] }),
  ])
  await expect(page).toHaveURL('/')
  await opened.close()
})

test.describe('narrow terminal screens', () => {
  test.use({ isMobile: true, hasTouch: true })

  for (const width of [320, 393]) {
    test(`shows the terminal list, filters, and detail without overflow at ${width}px`, async ({ page }) => {
      await page.setViewportSize({ width, height: 760 })
      await page.emulateMedia({ colorScheme: 'light' })
      await openDashboard(page)
      await page.getByRole('button', { name: 'Menüyü aç' }).tap()
      await page.getByRole('link', { name: 'Terminaller', exact: true }).tap()
      await expect(page.getByRole('heading', { name: 'Terminaller', level: 1 })).toBeVisible()
      await page.evaluate(() => document.fonts.ready)
      const contentWidth = () => page.evaluate(() => document.documentElement.scrollWidth)
      expect(await contentWidth()).toBe(width)

      await page.getByRole('searchbox', { name: 'Terminal ara' }).fill('İÇ ANADOLU')
      await page.getByRole('combobox', { name: 'Durum' }).selectOption({ label: 'Normal Çalışma' })
      await expect(page.getByRole('status')).toHaveText('1 terminal')
      await page.getByRole('link', { name: /İç Anadolu Depolama Terminali/ }).tap()
      await expect(page.getByRole('heading', { name: /İç Anadolu Depolama Terminali/, level: 1 })).toBeVisible()
      expect(await contentWidth()).toBe(width)

      await page.getByRole('button', { name: 'Koyu temaya geç' }).tap()
      await expect(page.locator('html')).toHaveClass('dark')
      expect(await contentWidth()).toBe(width)
      await page.getByRole('link', { name: 'Terminallere dön' }).tap()
      await expect(page.getByRole('heading', { name: 'Terminaller', level: 1 })).toBeVisible()
      expect(await contentWidth()).toBe(width)
    })
  }
})
