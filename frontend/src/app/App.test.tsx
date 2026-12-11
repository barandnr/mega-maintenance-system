import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { webcrypto } from 'node:crypto'
import { useAuth } from '@/auth/auth-context'
import { useRouter } from '@/router/router-context'
import { ROUTES } from '@/router/routes'
import { ThemeProvider } from '@/theme/ThemeProvider'
import { App } from './App'


async function renderApp() {
  let view!: ReturnType<typeof render>
  await act(async () => {
    view = render(<ThemeProvider><App /></ThemeProvider>)
  })
  return view
}

const healthFetch = vi.fn<typeof fetch>()
const terminalFetch = vi.fn<typeof fetch>()
const islandFetch = vi.fn<typeof fetch>()
const equipmentFetch = vi.fn<typeof fetch>()
const equipmentRevisionFetch = vi.fn<typeof fetch>()
const registrationLocationsFetch = vi.fn<typeof fetch>()
const registrationFetch = vi.fn<typeof fetch>()
const sessionId = '00000000-0000-4000-8000-000000000001'
const terminalA = { id: 'df77bea1-47c0-4991-8b89-b4d6b6b8da68', displayName: 'Pilot Terminal A' }
const terminalB = 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f'
const islandA = { id: 'f4110000-0000-4000-8000-000000000a01', displayName: 'Pilot A Dolum Adası 1' }
const islandA2 = { id: 'f4110000-0000-4000-8000-000000000a02', displayName: 'Pilot A Dolum Adası 2' }
const assets = [
  {
    id: 'e5110000-0000-4000-8000-000000000001', displayName: 'Pilot Pompa',
    manufacturer: 'Örnek Üretici', model: 'P-01', serialNumber: 'TEST-01',
    location: { ...islandA, isFillingIsland: true },
  },
  {
    id: 'e5110000-0000-4000-8000-000000000002', displayName: 'Pilot Sayaç',
    manufacturer: null, model: null, serialNumber: null,
    location: { id: 'e5110000-0000-4000-8000-0000000000a1', displayName: 'Bakım Alanı', isFillingIsland: false },
  },
] as const
const equipmentPath = `/terminaller/${terminalA.id}/ekipmanlar`
const islandEquipmentPath = `/terminaller/${terminalA.id}/dolum-adalari/${islandA.id}/ekipmanlar`
const equipmentApi = `/api/terminals/${terminalA.id}/equipment`
const equipmentDetailHref = equipmentPath + '/' + assets[0].id
const equipmentRevisionApi = equipmentApi + '/' + assets[0].id + '/revision'
const registrationLocationsApi = '/api/equipment-registration/locations'
const registrationApi = `/api/terminals/${terminalA.id}/locations/${islandA.id}/equipment`
const allowedRegistrationLocations = [{ terminal: terminalA, location: islandA }]
const registrationResult = { assetId: assets[0].id, installationId: 'e5110000-0000-4000-8000-000000000003' }
let signedInUser: string | null

function seedSession(userName = 'Pilot Kullanıcı') {
  signedInUser = userName
}

function healthyResponse() {
  return Response.json({ status: 'healthy' })
}

beforeEach(() => {
  signedInUser = null
  healthFetch.mockReset().mockImplementation(async () => healthyResponse())
  terminalFetch.mockReset().mockImplementation(async () => Response.json([terminalA]))
  registrationLocationsFetch.mockReset().mockImplementation(async () => Response.json([]))
  registrationFetch.mockReset().mockImplementation(async () => Response.json(registrationResult, { status: 201 }))
  equipmentRevisionFetch.mockReset().mockImplementation(async () => new Response(null, { status: 204 }))
  islandFetch.mockReset().mockImplementation(async (request) => {
    const list = '/api/terminals/' + terminalA.id + '/filling-islands'
    const path = String(request)
    if (path === list) return Response.json({ terminal: terminalA, islands: [islandA, islandA2] })
    const island = [islandA, islandA2].find(({ id }) => path === list + '/' + id)
    return island ? Response.json({ terminal: terminalA, islands: [island] }) : new Response(null, { status: 404 })
  })
  equipmentFetch.mockReset().mockImplementation(async (request) => {
    const path = String(request)
    const island = [islandA, islandA2].find(({ id }) => path.startsWith(`/api/terminals/${terminalA.id}/filling-islands/${id}/equipment`)) ?? null
    const list = island ? `/api/terminals/${terminalA.id}/filling-islands/${island.id}/equipment` : equipmentApi
    const visible = island ? assets.filter((item) => item.location.id === island.id) : assets
    if (path === list) return Response.json({ terminal: terminalA, island, equipment: visible })
    const asset = visible.find(({ id }) => path === list + '/' + id)
    return asset ? Response.json({ terminal: terminalA, island, equipment: [asset] }) : new Response(null, { status: 404 })
  })
  vi.stubGlobal('fetch', vi.fn(async (url: string, options?: RequestInit) => {
    switch (url) {
      case '/api/auth/session':
        return signedInUser
          ? Response.json({ id: sessionId, userName: signedInUser })
          : new Response(null, { status: 401 })
      case '/api/auth/antiforgery':
        return Response.json({ requestToken: 'test-csrf' })
      case '/api/auth/login': {
        const payload = JSON.parse(String(options?.body))
        if (payload.password !== 'pilot-password') return new Response(null, { status: 401 })
        signedInUser = payload.userName
        return Response.json({ id: sessionId, userName: signedInUser })
      }
      case '/api/auth/logout':
        signedInUser = null
        return new Response(null, { status: 204 })
      case '/api/terminals':
        return terminalFetch(url, options)
      case registrationLocationsApi:
        return registrationLocationsFetch(url, options)
      case registrationApi:
        return registrationFetch(url, options)
      case equipmentRevisionApi:
        return equipmentRevisionFetch(url, options)
      default:
        if (url.startsWith('/api/terminals/') && url.includes('/equipment')) return equipmentFetch(url, options)
        if (url.startsWith('/api/terminals/') && url.includes('/filling-islands')) return islandFetch(url, options)
        return healthFetch(url, options)
    }
  }))
})

it('D3 registration only exposes the action when the server grants a location', async () => {
  seedSession()
  await renderApp()
  expect(registrationLocationsFetch).toHaveBeenCalledWith(registrationLocationsApi, expect.objectContaining({ cache: 'no-store' }))
  expect(screen.queryByRole('button', { name: 'Ekipman Ekle' })).not.toBeInTheDocument()
})

it('D3 registration retries the same request with one scoped idempotency key and confirms when detail is unavailable', async () => {
  vi.stubGlobal('crypto', webcrypto)
  seedSession()
  registrationLocationsFetch.mockImplementation(async () => Response.json(allowedRegistrationLocations))
  registrationFetch.mockResolvedValueOnce(new Response(null, { status: 503 }))
  equipmentFetch.mockResolvedValue(new Response(null, { status: 404 }))
  await renderApp()
  const user = userEvent.setup()
  await user.click(await screen.findByRole('button', { name: 'Ekipman Ekle' }))
  const dialog = within(screen.getByRole('dialog', { name: 'Ekipman Ekle' }))
  expect(dialog.getByRole('option', { name: 'Pilot Terminal A · Pilot A Dolum Adası 1' })).toBeInTheDocument()
  expect(dialog.queryByRole('option', { name: /Terminal B|Adası 2/ })).not.toBeInTheDocument()
  await user.type(dialog.getByLabelText('Ekipman adı'), 'Pilot Yeni Ekipman')
  const submit = dialog.getByRole('button', { name: 'Kaydet' })
  await user.click(submit)
  expect(await dialog.findByRole('alert')).toHaveTextContent('Kayıt sonucu doğrulanamadı')
  await user.click(submit)
  expect(await dialog.findByText('Ekipman kaydedildi.')).toBeVisible()
  expect(window.location.pathname).toBe('/')
  const [initial, retry] = registrationFetch.mock.calls.map(([, options]) => new Headers(options?.headers))
  const key = initial?.get('Idempotency-Key')
  expect(key).toMatch(/^v1:personnel\.asset\.create-and-install:[a-f0-9]{32}:[a-f0-9]{32}:[A-F0-9]{64}$/)
  expect(initial?.get('X-CSRF-TOKEN')).toBe('test-csrf')
  expect(retry?.get('Idempotency-Key')).toBe(key)
  expect(registrationFetch).toHaveBeenCalledTimes(2)
})

it('D3 registration opens the committed detail only after a successful detail permission check', async () => {
  vi.stubGlobal('crypto', webcrypto)
  seedSession()
  registrationLocationsFetch.mockImplementation(async () => Response.json(allowedRegistrationLocations))
  await renderApp()
  const user = userEvent.setup()
  await user.click(await screen.findByRole('button', { name: 'Ekipman Ekle' }))
  const dialog = within(screen.getByRole('dialog', { name: 'Ekipman Ekle' }))
  await user.type(dialog.getByLabelText('Ekipman adı'), 'Pilot Pompa')
  await user.click(dialog.getByRole('button', { name: 'Kaydet' }))
  expect(await screen.findByRole('heading', { name: 'Pilot Pompa', level: 1 })).toBeVisible()
  expect(window.location.pathname).toBe(equipmentPath + '/' + assets[0].id)
})

it('A2 checks the backend session and ignores an old demo session before redirecting to login', async () => {
  sessionStorage.setItem('mega-prototype-demo-session', '{"isDemo":true,"displayName":"Demo"}')
  await renderApp()
  expect(window.location.pathname).toBe(ROUTES.login)
  expect(screen.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi', level: 1 })).toBeInTheDocument()
  expect(fetch).toHaveBeenCalledWith('/api/auth/session', expect.objectContaining({ cache: 'no-store' }))
  expect(healthFetch).not.toHaveBeenCalled()
})

it('A2 validates login fields, rejects invalid credentials, and signs in with an antiforgery token', async () => {
  const user = userEvent.setup()
  await renderApp()
  const submit = screen.getByRole('button', { name: 'Giriş Yap' })
  await user.click(submit)
  expect(screen.getByRole('alert')).toHaveTextContent('Kullanıcı adınızı girin.')
  const name = screen.getByLabelText('Kullanıcı adı')
  const password = screen.getByLabelText('Parola', { exact: true })
  await user.type(name, 'tekniker.ali')
  await user.click(submit)
  expect(password).toHaveAccessibleDescription('Parolanızı girin.')
  expect(password).toHaveAttribute('type', 'password')
  await user.click(screen.getByRole('button', { name: 'Parolayı göster' }))
  expect(password).toHaveAttribute('type', 'text')
  await user.click(screen.getByRole('button', { name: 'Parolayı gizle' }))
  await user.type(password, 'wrong-password')
  await user.click(submit)
  expect(await screen.findByRole('alert')).toHaveTextContent('Kullanıcı adı veya parola hatalı.')
  expect(window.location.pathname).toBe(ROUTES.login)
  await user.type(password, 'pilot-password')
  await user.click(submit)
  expect(await screen.findByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  expect(fetch).toHaveBeenCalledWith('/api/auth/login', expect.objectContaining({
    method: 'POST',
    headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'test-csrf' }),
    body: JSON.stringify({ userName: 'tekniker.ali', password: 'pilot-password' }),
  }))
  expect(sessionStorage.getItem('mega-prototype-demo-session')).toBeNull()
  expect(screen.getByText(/Örnek \/ Demo Veri \(Prototip Modu\)/)).toBeInTheDocument()
})

it('A2 restores the server session after a remount and signs out through the backend', async () => {
  const user = userEvent.setup()
  seedSession()
  const view = await renderApp()
  expect(screen.getByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  view.unmount()
  await renderApp()
  expect(screen.getByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Çıkış Yap' }))
  expect(await screen.findByRole('heading', { name: 'Oturum Başlat' })).toBeInTheDocument()
  expect(fetch).toHaveBeenCalledWith('/api/auth/logout', expect.objectContaining({
    method: 'POST', headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'test-csrf' }),
  }))
  expect(window.location.pathname).toBe(ROUTES.login)
})

it('navigates between Ana Panel and Sistem Durumu via SPA links and browser history', async () => {
  seedSession()
  const user = userEvent.setup()
  await renderApp()

  expect(screen.getByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  const navigation = screen.getByRole('navigation', { name: 'Ana navigasyon' })
  await user.click(within(navigation).getByRole('link', { name: 'Sistem Durumu' }))

  expect(window.location.pathname).toBe(ROUTES.systemHealth)
  expect(screen.getByRole('heading', { name: 'Sistem Bağlantısı', level: 1 })).toBeInTheDocument()
  expect(within(navigation).getByRole('link', { name: 'Sistem Durumu' })).toHaveAttribute('aria-current', 'page')
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.click(within(navigation).getByRole('link', { name: 'Ana Panel' }))
  expect(window.location.pathname).toBe(ROUTES.dashboard)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.click(screen.getByRole('button', { name: 'Yeniden kontrol et' }))
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.click(screen.getByRole('link', { name: 'Bağlantı Ekranı' }))
  expect(window.location.pathname).toBe(ROUTES.systemHealth)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.click(screen.getAllByRole('link', { name: 'MEGA Maintenance System ana sayfa' })[0]!)
  expect(window.location.pathname).toBe(ROUTES.dashboard)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  window.history.pushState(null, '', ROUTES.systemHealth)
  act(() => {
    window.dispatchEvent(new PopStateEvent('popstate'))
  })
  expect(screen.getByRole('heading', { name: 'Sistem Bağlantısı', level: 1 })).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('shows the dashboard health summary states and planned modules as disabled', async () => {
  seedSession()
  await renderApp()

  const navigation = screen.getByRole('navigation', { name: 'Ana navigasyon' })
  expect(within(navigation).getByRole('link', { name: 'Ana Panel' })).toHaveAttribute(
    'aria-current',
    'page',
  )
  expect(within(navigation).getByRole('link', { name: 'Terminaller' })).toHaveAttribute('href', '/terminaller')
  for (const name of [
    'Fiziksel Envanter',
    'Yazılım Envanteri',
    'Servis Talepleri',
    'İş Emirleri',
    'Bakım Planları',
    'Raporlar',
    'Ayarlar',
  ]) {
    const button = within(navigation).getByRole('button', { name })
    expect(button).toBeDisabled()
    expect(button).toHaveAccessibleDescription('Aşağıdaki modüller sonraki adımlarda açılacaktır.')
    expect(button).not.toHaveAttribute('href')
  }

  expect(screen.getByText('Marmara Dolum Terminali (Örnek)')).toBeInTheDocument()
  expect(screen.getByText('ÖRN-BKM-104 · Bakım Planı')).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('keeps the existing dashboard totals and opens details from a terminal record', async () => {
  seedSession()
  const user = userEvent.setup()
  await renderApp()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  const summaries = within(screen.getByRole('region', { name: 'Örnek özet göstergeleri' }))
  for (const [label, value] of [
    ['Örnek Terminaller', '4'],
    ['Dolum Adaları', '18'],
    ['İzlenen Ekipmanlar', '64'],
    ['Açık Bakım / Servis', '7'],
  ] as const) {
    const card = summaries.getByText(label).closest('article')!
    expect(within(card).getByText(value, { exact: true })).toBeInTheDocument()
  }

  await user.click(screen.getByRole('link', { name: /Marmara Dolum Terminali/ }))
  expect(window.location.pathname).toBe('/terminaller/term-marmara')
  expect(screen.getByRole('heading', { name: 'Marmara Dolum Terminali (Örnek)', level: 1 })).toHaveFocus()
  expect(document.title).toBe('Marmara Dolum Terminali (Örnek) | MEGA Maintenance System')
  expect(screen.getByText('6', { exact: true })).toBeInTheDocument()
  expect(screen.getByText('22', { exact: true })).toBeInTheDocument()
})

it('lists permitted islands and preserves the name search through detail and return', async () => {
  seedSession()
  const root = '/terminaller/' + terminalA.id
  const list = root + '/dolum-adalari'
  const user = userEvent.setup()
  window.history.replaceState(null, '', root + '?q=Pilot&durum=unknown')
  await renderApp()

  await user.click(await screen.findByRole('link', { name: /^Dolum Adaları$/ }))
  expect(await screen.findByRole('heading', { name: 'Dolum Adaları', level: 1 })).toHaveFocus()
  const records = await screen.findByRole('list', { name: 'Dolum adası kayıtları' })
  expect(within(records).getAllByRole('listitem')).toHaveLength(2)
  const query = screen.getByRole('searchbox', { name: 'Dolum adası ara' })
  await user.type(query, '2')
  expect(screen.getByRole('status')).toHaveTextContent('1 dolum adası')
  expect(screen.queryByRole('link', { name: islandA.displayName })).not.toBeInTheDocument()
  await user.click(screen.getByRole('link', { name: islandA2.displayName }))
  expect(window.location.pathname).toBe(list + '/' + islandA2.id)
  expect(window.location.search).toBe('?q=Pilot&durum=unknown&ada=2')
  expect(await screen.findByRole('heading', { name: islandA2.displayName, level: 1 })).toHaveFocus()
  expect(within(screen.getByRole('main')).getByText(terminalA.displayName)).toBeInTheDocument()
  await user.click(within(screen.getByRole('main')).getByRole('link', { name: 'Dolum adalarına dön' }))
  expect(await screen.findByRole('searchbox', { name: 'Dolum adası ara' })).toHaveValue('2')
  expect(window.location.search).toBe('?q=Pilot&durum=unknown&ada=2')
})

it.each([
  ['/terminaller/yok/dolum-adalari', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/yok/dolum-adalari/ege-ada-01', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-marmara/dolum-adalari/bilinmeyen', 'Dolum adası bulunamadı', 'Dolum adalarına dön', '/terminaller/term-marmara/dolum-adalari'],
  ['/terminaller/term-marmara/dolum-adalari/ege-ada-01', 'Dolum adası bulunamadı', 'Dolum adalarına dön', '/terminaller/term-marmara/dolum-adalari'],
  ['/terminaller/term-marmara/dolum-adalari/marmara-ada-01/fazla', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
] as const)('handles the invalid island address %s', async (url, heading, label, back) => {
  seedSession()
  window.history.replaceState(null, '', url)
  await renderApp()

  expect(screen.getByRole('heading', { name: heading, level: 1 })).toBeInTheDocument()
  expect(document.title).toBe(`${heading} | MEGA Maintenance System`)
  expect(screen.getByRole('link', { name: label })).toHaveAttribute('href', back)
  expect(healthFetch).not.toHaveBeenCalled()
})

it('uses the same missing screen for the wrong terminal and a nonexistent island', async () => {
  seedSession()
  for (const path of [
    '/terminaller/' + terminalB + '/dolum-adalari/' + islandA.id,
    '/terminaller/' + terminalA.id + '/dolum-adalari/f4110000-0000-4000-8000-000000000fff',
  ]) {
    window.history.replaceState(null, '', path)
    const view = await renderApp()
    expect(await screen.findByRole('heading', { name: 'Dolum adası bulunamadı', level: 1 })).toBeInTheDocument()
    expect(screen.queryByText(islandA.displayName)).not.toBeInTheDocument()
    view.unmount()
  }
})

it('shows an island API error and retries without demo data', async () => {
  seedSession()
  islandFetch.mockResolvedValueOnce(new Response(null, { status: 503 }))
  window.history.replaceState(null, '', '/terminaller/' + terminalA.id + '/dolum-adalari')
  await renderApp()
  const main = within(screen.getByRole('main'))
  expect(await main.findByRole('alert')).toHaveTextContent('Dolum adaları yüklenemedi.')
  expect(main.queryByRole('list', { name: 'Dolum adası kayıtları' })).not.toBeInTheDocument()
  await userEvent.click(main.getByRole('button', { name: 'Yeniden dene' }))
  expect(await main.findByRole('link', { name: islandA.displayName })).toBeVisible()
})

it('opens the terminal equipment list and preserves scoped UUIDs and URL filters through details', async () => {
  seedSession()
  window.history.replaceState(null, '', `/terminaller/${terminalA.id}?q=Pilot`)
  const user = userEvent.setup()
  await renderApp()
  const main = () => within(screen.getByRole('main'))
  await user.click(await main().findByRole('link', { name: 'Ekipmanlar' }))
  expect(window.location.pathname).toBe(equipmentPath)
  expect(main().getByRole('heading', { name: 'Ekipmanlar', level: 1 })).toHaveFocus()
  const list = within(await main().findByRole('list', { name: 'Ekipman kayıtları' }))
  expect(list.getAllByRole('link')).toHaveLength(2)
  await user.type(main().getByRole('searchbox', { name: 'Ekipman ara' }), 'test-01')
  await user.selectOptions(main().getByRole('combobox', { name: 'Kurulum konumu' }), 'island')
  expect(main().queryByRole('link', { name: assets[1].displayName })).not.toBeInTheDocument()
  const filters = '?q=Pilot&ekipman=test-01&konum=island'
  const detail = main().getByRole('link', { name: assets[0].displayName })
  expect(detail).toHaveAttribute('href', equipmentPath + '/' + assets[0].id + filters)
  await user.click(detail)
  expect(await main().findByRole('heading', { name: assets[0].displayName, level: 1 })).toHaveFocus()
  expect(main().getByText('Örnek Üretici')).toBeVisible()
  expect(main().getByText(islandA.displayName)).toBeVisible()
  await user.click(main().getByRole('link', { name: 'Ekipmanlara dön' }))
  expect(window.location.search).toBe(filters)
  expect(await main().findByRole('searchbox', { name: 'Ekipman ara' })).toHaveValue('test-01')
  expect(equipmentFetch).toHaveBeenCalledWith(equipmentApi, expect.objectContaining({ cache: 'no-store' }))
  expect(healthFetch).not.toHaveBeenCalled()
})

it.each([
  { canEdit: false, revision: 0, serialNumberPresence: 'Provided' },
  { canEdit: true, serialNumberPresence: 'Provided' },
  {},
])('equipment revision keeps details read-only without a complete editor grant (%j)', async (grant) => {
  seedSession()
  window.history.replaceState(null, '', equipmentDetailHref)
  equipmentFetch.mockImplementation(async () => Response.json({
    terminal: terminalA, island: null, equipment: [{ ...assets[0], ...grant }],
  }))
  await renderApp()
  expect(await screen.findByRole('heading', { name: 'Pilot Pompa', level: 1 })).toBeVisible()
  expect(screen.queryByRole('button', { name: 'Düzenle' })).not.toBeInTheDocument()
  expect(equipmentRevisionFetch).not.toHaveBeenCalled()
})

it('equipment revision sends the authorized version and displays the refreshed details after commit', async () => {
  seedSession()
  window.history.replaceState(null, '', equipmentDetailHref)
  let committed = false
  equipmentFetch.mockImplementation(async () => Response.json({
    terminal: terminalA, island: null,
    equipment: [{
      ...assets[0], canEdit: true,
      ...(committed
        ? { revision: 1, displayName: 'Düzeltilen Pompa', serialNumber: null, serialNumberPresence: 'Absent' }
        : { revision: 0, serialNumberPresence: 'Provided' }),
    }],
  }))
  equipmentRevisionFetch.mockImplementation(async () => {
    committed = true
    return new Response(null, { status: 204 })
  })
  await renderApp()
  const user = userEvent.setup()
  await user.click(await screen.findByRole('button', { name: 'Düzenle' }))
  const form = within(screen.getByRole('dialog', { name: 'Ekipmanı düzenle' }))
  expect(form.getByLabelText('Üretici')).toHaveValue(assets[0].manufacturer)
  expect(form.getByLabelText('Seri numarası')).toHaveValue(assets[0].serialNumber)
  await user.clear(form.getByLabelText('Ekipman adı'))
  await user.type(form.getByLabelText('Ekipman adı'), 'Düzeltilen Pompa')
  await user.selectOptions(form.getByLabelText('Seri numarası durumu'), 'Absent')
  expect(form.queryByLabelText('Seri numarası')).not.toBeInTheDocument()
  await user.click(form.getByRole('button', { name: 'Kaydet' }))

  expect(await screen.findByRole('heading', { name: 'Düzeltilen Pompa', level: 1 })).toBeVisible()
  expect(screen.getByText('Ekipman bilgileri güncellendi.')).toBeVisible()
  expect(window.location.pathname).toBe(equipmentDetailHref)
  const options = equipmentRevisionFetch.mock.calls[0]?.[1]
  expect(options?.method).toBe('PUT')
  expect(new Headers(options?.headers).get('X-CSRF-TOKEN')).toBe('test-csrf')
  expect(JSON.parse(String(options?.body))).toEqual({
    expectedRevision: 0, displayName: 'Düzeltilen Pompa', manufacturer: assets[0].manufacturer,
    model: assets[0].model, serialNumber: null, serialNumberPresence: 'Absent',
  })
})

it('equipment revision requires refreshing the detail before resubmitting a stale version', async () => {
  seedSession()
  window.history.replaceState(null, '', equipmentDetailHref)
  let currentName = 'Pilot Pompa'
  equipmentFetch.mockImplementation(async () => Response.json({
    terminal: terminalA, island: null,
    equipment: [{ ...assets[0], displayName: currentName, revision: 3, canEdit: true, serialNumberPresence: 'Provided' }],
  }))
  equipmentRevisionFetch.mockImplementation(async () => {
    currentName = 'Başka oturumda güncellenen pompa'
    return new Response(null, { status: 409 })
  })
  await renderApp()
  const user = userEvent.setup()
  await user.click(await screen.findByRole('button', { name: 'Düzenle' }))
  const form = within(screen.getByRole('dialog', { name: 'Ekipmanı düzenle' }))
  await user.click(form.getByRole('button', { name: 'Kaydet' }))
  expect(await form.findByRole('alert')).toHaveTextContent('Ekipman bilgileri başka bir oturumda değişti.')
  expect(form.getByRole('button', { name: 'Kaydet' })).toBeDisabled()
  await user.click(form.getByRole('button', { name: 'Güncel bilgileri yükle' }))
  expect(await screen.findByRole('heading', { name: currentName, level: 1 })).toBeVisible()
  expect(equipmentRevisionFetch).toHaveBeenCalledTimes(1)
})

it('shows only the selected island’s authorized equipment and keeps its return link', async () => {
  seedSession()
  window.history.replaceState(null, '', islandEquipmentPath)
  await renderApp()
  const main = within(screen.getByRole('main'))
  expect(await main.findByRole('link', { name: assets[0].displayName }))
    .toHaveAttribute('href', islandEquipmentPath + '/' + assets[0].id)
  expect(main.queryByRole('link', { name: assets[1].displayName })).not.toBeInTheDocument()
  expect(main.getByRole('link', { name: 'Dolum adası detayına dön' }))
    .toHaveAttribute('href', islandEquipmentPath.replace(/\/ekipmanlar$/, ''))
})

it.each([
  `/terminaller/${terminalB}/ekipmanlar`,
  `${islandEquipmentPath}/${assets[1].id}`,
  `${equipmentPath}/e5110000-0000-4000-8000-000000000099`,
])('shows no data when an equipment request is denied or absent at %s', async (url) => {
  seedSession()
  window.history.replaceState(null, '', url)
  await renderApp()
  const main = within(screen.getByRole('main'))
  expect(await main.findByRole('heading', { name: 'Ekipman bulunamadı', level: 1 })).toBeVisible()
  expect(main.queryByRole('list', { name: 'Ekipman kayıtları' })).not.toBeInTheDocument()
})

it('offers retry after an API error and shows an empty result without demo data', async () => {
  seedSession()
  window.history.replaceState(null, '', equipmentPath)
  equipmentFetch.mockResolvedValueOnce(new Response(null, { status: 503 }))
    .mockResolvedValueOnce(Response.json({ terminal: terminalA, island: null, equipment: [] }))
  await renderApp()
  const main = within(screen.getByRole('main'))
  expect(await main.findByRole('alert')).toHaveTextContent('Ekipman yüklenemedi.')
  expect(main.queryByRole('list', { name: 'Ekipman kayıtları' })).not.toBeInTheDocument()
  await userEvent.click(main.getByRole('button', { name: 'Yeniden dene' }))
  expect(await main.findByText('Görüntüleyebileceğiniz ekipman bulunamadı.')).toBeVisible()
})

it.each([
  ['/terminaller/yok/ekipmanlar', 'Ekipman bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-marmara/dolum-adalari/ege-ada-01/ekipmanlar', 'Ekipman bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-ege/ekipmanlar/eq-001', 'Ekipman bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-ege/ekipmanlar/yok', 'Ekipman bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-ege/dolum-adalari/ege-ada-02/ekipmanlar/eq-023', 'Ekipman bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-ege/dolum-adalari/ege-ada-01/ekipmanlar/eq-039', 'Ekipman bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-ege/ekipmanlar/eq-023/fazla', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
] as const)('handles the invalid equipment address %s in its own scope', async (url, heading, label, back) => {
  seedSession()
  window.history.replaceState(null, '', url + '?q=BATI&durum=planned-maintenance')
  await renderApp()

  const main = within(screen.getByRole('main'))
  expect(main.getByRole('heading', { name: heading, level: 1 })).toBeInTheDocument()
  expect(main.getByRole('link', { name: label })).toHaveAttribute('href', back + '?q=BATI&durum=planned-maintenance')
  expect(healthFetch).not.toHaveBeenCalled()
})

it.each([
  equipmentPath,
  islandEquipmentPath + '/' + assets[0].id,
])('preserves the sign-in gate for %s', async (url) => {
  window.history.replaceState(null, '', url)
  await renderApp()
  expect(window.location.pathname).toBe('/giris')
  expect(healthFetch).not.toHaveBeenCalled()
})

it('loads only API terminals and combines name search with the status filter', async () => {
  seedSession()
  window.history.replaceState(null, '', '/terminaller')
  const user = userEvent.setup()
  await renderApp()

  expect(screen.getByRole('heading', { name: 'Terminaller', level: 1 })).toBeInTheDocument()
  expect(screen.getByRole('status')).toHaveTextContent('1 terminal')
  expect(terminalFetch).toHaveBeenCalledWith('/api/terminals', expect.objectContaining({ cache: 'no-store' }))
  const query = screen.getByRole('searchbox', { name: 'Terminal ara' })
  const status = screen.getByRole('combobox', { name: 'Durum' })
  await user.type(query, '  PİLOT TERMİNAL A  ')
  await user.selectOptions(status, 'unknown')
  expect(screen.getByRole('status')).toHaveTextContent('1 terminal')
  expect(screen.getByRole('link', { name: 'Pilot Terminal A' })).toBeInTheDocument()
  expect(screen.queryByRole('link', { name: 'Pilot Terminal B' })).not.toBeInTheDocument()
  expect(screen.queryByRole('link', { name: /Marmara Dolum Terminali/ })).not.toBeInTheDocument()
  await user.selectOptions(status, 'planned-maintenance')
  expect(screen.getByText('Filtrelere uyan terminal bulunamadı.')).toBeInTheDocument()
  screen.getByRole('button', { name: 'Filtreleri temizle' }).focus()
  await user.keyboard('{Enter}')
  expect(query).toHaveValue('')
  expect(query).toHaveFocus()
  expect(screen.getByRole('status')).toHaveTextContent('1 terminal')
  expect(terminalFetch).toHaveBeenCalledTimes(1)
  expect(healthFetch).not.toHaveBeenCalled()
})

it.each([
  '/terminaller',
  '/terminaller/term-marmara',
  '/terminaller/%ZZ',
  '/terminaller/term-ege/dolum-adalari',
  '/terminaller/term-ege/dolum-adalari/ege-ada-01',
])(
  'redirects signed-out terminal URL %s to login without checking health',
  async (path) => {
    window.history.replaceState(null, '', path)
    await renderApp()

    expect(window.location.pathname).toBe('/giris')
    expect(screen.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi', level: 1 })).toBeInTheDocument()
    expect(healthFetch).not.toHaveBeenCalled()
  },
)

it('reads URL filters, ignores unknown statuses, and removes filters when cleared', async () => {
  seedSession()
  window.history.replaceState(null, '', '/terminaller?q=P%C4%B0LOT+TERM%C4%B0NAL+A&durum=bilinmeyen')
  const user = userEvent.setup()
  await renderApp()

  const query = screen.getByRole('searchbox', { name: 'Terminal ara' })
  expect(query).toHaveValue('PİLOT TERMİNAL A')
  expect(screen.getByRole('combobox', { name: 'Durum' })).toHaveValue('')
  const result = screen.getByRole('status')
  expect(result).toBeInstanceOf(HTMLOutputElement)
  expect(result).toHaveTextContent('1 terminal')
  expect(screen.getByRole('link', { name: 'Pilot Terminal A' })).toHaveAttribute(
    'href',
    `/terminaller/${terminalA.id}?q=P%C4%B0LOT+TERM%C4%B0NAL+A`,
  )
  await user.click(screen.getByRole('button', { name: 'Filtreleri temizle' }))
  expect(window.location.search).toBe('')
  expect(query).toHaveFocus()
  expect(screen.getByRole('status')).toHaveTextContent('1 terminal')
})

it('announces loading, handles an API failure and retries into an empty authorized list', async () => {
  seedSession()
  window.history.replaceState(null, '', '/terminaller')
  let finish!: (response: Response) => void
  terminalFetch.mockImplementationOnce(() => new Promise((resolve) => { finish = resolve }))
  terminalFetch.mockImplementationOnce(async () => Response.json([]))

  await renderApp()
  expect(screen.getByRole('status')).toHaveTextContent('Terminaller yükleniyor')
  await act(async () => finish(new Response(null, { status: 503 })))
  expect(screen.getByRole('alert')).toHaveTextContent('Terminaller yüklenemedi.')
  expect(screen.queryByText(/Marmara Dolum Terminali/)).not.toBeInTheDocument()
  await userEvent.click(screen.getByRole('button', { name: 'Yeniden dene' }))
  expect(await screen.findByText('Görüntüleyebileceğiniz terminal bulunamadı.')).toBeInTheDocument()
})

it('opens a real terminal detail and resolves it again after a direct visit', async () => {
  seedSession()
  window.history.replaceState(null, '', '/terminaller?q=Pilot')
  const view = await renderApp()
  await userEvent.click(screen.getByRole('link', { name: 'Pilot Terminal A' }))
  expect(window.location.pathname).toBe(`/terminaller/${terminalA.id}`)
  expect(await screen.findByRole('heading', { name: 'Pilot Terminal A', level: 1 })).toHaveFocus()
  expect(document.title).toBe('Pilot Terminal A | MEGA Maintenance System')
  expect(screen.getByRole('link', { name: 'Terminallere dön' })).toHaveAttribute('href', '/terminaller?q=Pilot')
  view.unmount()
  await renderApp()
  expect(await screen.findByRole('heading', { name: 'Pilot Terminal A', level: 1 })).toBeInTheDocument()
})

it('uses the same missing state for an inaccessible and a nonexistent real terminal', async () => {
  seedSession()
  for (const id of [terminalB, 'ee8b28b8-880e-4ce1-ab59-99e2ee7ec74f']) {
    window.history.replaceState(null, '', `/terminaller/${id}`)
    const view = await renderApp()
    expect(await screen.findByRole('heading', { name: 'Terminal bulunamadı', level: 1 })).toBeInTheDocument()
    expect(screen.queryByText('Pilot Terminal B')).not.toBeInTheDocument()
    view.unmount()
  }
})

it.each(['/terminaller/bilinmeyen', '/terminaller/%ZZ', '/terminaller/term-marmara/fazla'])(
  'offers the terminal list for invalid terminal URL %s',
  async (path) => {
    seedSession()
    window.history.replaceState(null, '', path)
    const user = userEvent.setup()
    await renderApp()

    expect(screen.getByRole('heading', { name: 'Terminal bulunamadı', level: 1 })).toBeInTheDocument()
    expect(document.title).toBe('Terminal bulunamadı | MEGA Maintenance System')
    await user.click(screen.getByRole('link', { name: 'Terminallere dön' }))
    expect(window.location.pathname).toBe('/terminaller')
    expect(screen.getByRole('heading', { name: 'Terminaller', level: 1 })).toHaveFocus()
    expect(healthFetch).not.toHaveBeenCalled()
  },
)

it.each(['pilot-user-a', 'pilot-user-b'] as const)('shows the same synthetic detail for %s', async (profile) => {
  seedSession(profile)
  window.history.replaceState(null, '', '/terminaller/term-karadeniz')
  await renderApp()

  expect(screen.getByRole('heading', { name: 'Karadeniz Kıyı Terminali (Örnek)', level: 1 })).toBeInTheDocument()
  expect(screen.getByText('Servis Kaydı Açık', { exact: true })).toBeInTheDocument()
  expect(screen.getByText('4', { exact: true })).toBeInTheDocument()
  expect(screen.getByText('14', { exact: true })).toBeInTheDocument()
  expect(healthFetch).not.toHaveBeenCalled()
})

it('displays health states on Sistem Durumu, allows retry, and handles timeout/unmount cleanly', async () => {
  seedSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  healthFetch.mockRejectedValueOnce(new Error('synthetic internal detail'))
  const user = userEvent.setup()
  await renderApp()

  expect(screen.getByRole('heading', { name: 'Sistem Bağlantısı', level: 1 })).toBeInTheDocument()
  await waitFor(() =>
    expect(screen.getByRole('status')).toHaveTextContent("Backend'e ulaşılamıyor"),
  )
  expect(screen.queryByText('synthetic internal detail')).not.toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Yeniden kontrol et' }))
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
  expect(healthFetch).toHaveBeenCalledTimes(2)
})

it('shows a safe message for an unexpected API response on Sistem Durumu', async () => {
  seedSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  healthFetch.mockResolvedValue(
    new Response('{"detail":"synthetic internal detail"}', {
      headers: { 'Content-Type': 'application/json' },
    }),
  )
  await renderApp()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Beklenmeyen yanıt'))
  expect(screen.queryByText('synthetic internal detail')).not.toBeInTheDocument()
})

it('bounds a stalled request and re-enables retry after timeout', async () => {
  seedSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  vi.useFakeTimers()
  healthFetch.mockImplementation(
    (_url, options) =>
      new Promise((_resolve, reject) => {
        options?.signal?.addEventListener('abort', () =>
          reject(new DOMException('Aborted', 'AbortError')),
        )
      }),
  )
  await renderApp()

  await act(() => vi.advanceTimersByTimeAsync(8000))

  expect(screen.getByRole('status')).toHaveTextContent("Backend'e ulaşılamıyor")
  expect(screen.getByRole('button', { name: 'Yeniden kontrol et' })).toBeEnabled()
  vi.useRealTimers()
})

it('aborts a pending request when the screen unmounts', async () => {
  seedSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  let signal: AbortSignal | null | undefined
  healthFetch.mockImplementation(
    (_url, options) =>
      new Promise((_resolve, reject) => {
        signal = options?.signal
        signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
      }),
  )
  const view = await renderApp()
  view.unmount()
  expect(signal?.aborted).toBe(true)
  await act(() => Promise.resolve())
})

it('offers an explicit not-found screen for unknown paths both signed in and signed out', async () => {
  window.history.replaceState(null, '', '/unknown')
  const view = await renderApp()
  expect(screen.getByRole('heading', { name: 'Sayfa bulunamadı' })).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'Giriş ekranına dön' })).toHaveAttribute('href', ROUTES.login)
  expect(healthFetch).not.toHaveBeenCalled()
  view.unmount()

  seedSession()
  window.history.replaceState(null, '', '/unknown')
  await renderApp()
  expect(screen.getByRole('heading', { name: 'Sayfa bulunamadı' })).toBeInTheDocument()
  const backLink = screen.getByRole('link', { name: 'Ana panele dön' })
  expect(backLink).toHaveAttribute('href', ROUTES.dashboard)
  const user = userEvent.setup()
  await user.click(backLink)
  expect(window.location.pathname).toBe(ROUTES.dashboard)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('redirects signed-in users away from login route and keeps theme controls working', async () => {
  seedSession()
  window.history.replaceState(null, '', ROUTES.login)
  const user = userEvent.setup()
  await renderApp()

  expect(window.location.pathname).toBe(ROUTES.dashboard)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.click(screen.getByRole('button', { name: 'Koyu temaya geç' }))
  expect(document.documentElement).toHaveClass('dark')
  expect(localStorage.getItem('mega-theme')).toBe('dark')
  await user.click(screen.getByRole('button', { name: 'Açık temaya geç' }))
  expect(document.documentElement).not.toHaveClass('dark')
})

it('starts with a saved dark theme, respects invalid storage fallback, and tolerates blocked storage', async () => {
  localStorage.setItem('mega-theme', 'dark')
  const view = await renderApp()
  expect(document.documentElement).toHaveClass('dark')
  expect(screen.getByRole('button', { name: 'Açık temaya geç' })).toBeInTheDocument()
  view.unmount()

  localStorage.setItem('mega-theme', 'invalid')
  vi.mocked(window.matchMedia).mockReturnValue({ matches: true } as MediaQueryList)
  const view2 = await renderApp()
  expect(document.documentElement).toHaveClass('dark')
  view2.unmount()

  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
    throw new Error('Storage blocked')
  })
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw new Error('Storage blocked')
  })
  const user = userEvent.setup()
  await renderApp()
  await user.type(screen.getByLabelText('Kullanıcı adı'), 'pilot-user')
  await user.type(screen.getByLabelText('Parola', { exact: true }), 'pilot-password')
  await user.click(screen.getByRole('button', { name: 'Giriş Yap' }))
  expect(screen.getByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('opens a labelled mobile dialog, closes on navigation or Escape, and restores focus', async () => {
  seedSession()
  const user = userEvent.setup()
  await renderApp()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  const trigger = screen.getByRole('button', { name: 'Menüyü aç' })
  await user.click(trigger)
  const dialog = screen.getByRole('dialog', { name: 'Çalışma alanı menüsü' })
  expect(dialog).toHaveAccessibleDescription('Ana panel, terminaller, sistem durumu ve geliştirilmesi planlanan modüller.')
  expect(within(dialog).getByRole('navigation')).toBeInTheDocument()
  await user.keyboard('{Escape}')
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(trigger).toHaveFocus()

  await user.click(trigger)
  await user.click(within(screen.getByRole('dialog')).getByRole('link', { name: 'Sistem Durumu' }))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(window.location.pathname).toBe(ROUTES.systemHealth)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('makes the skip link the first keyboard destination and throws outside providers', async () => {
  seedSession()
  const user = userEvent.setup()
  await renderApp()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.tab()
  expect(screen.getByRole('link', { name: 'İçeriğe geç' })).toHaveFocus()
  expect(screen.getByRole('link', { name: 'İçeriğe geç' })).toHaveAttribute('href', '#main-content')
  expect(screen.getByRole('main')).toHaveAttribute('id', 'main-content')

  function BrokenRouterConsumer() {
    useRouter()
    return null
  }
  function BrokenAuthConsumer() {
    useAuth()
    return null
  }
  expect(() => render(<BrokenRouterConsumer />)).toThrow('useRouter must be used within RouterProvider')
  expect(() => render(<BrokenAuthConsumer />)).toThrow('useAuth must be used within AuthProvider')
})
