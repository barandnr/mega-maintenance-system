import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { writeDemoSession } from '@/auth/demo-auth'
import { useDemoAuth } from '@/auth/demo-auth-context'
import { useRouter } from '@/router/router-context'
import { ROUTES } from '@/router/routes'
import { ThemeProvider } from '@/theme/ThemeProvider'
import { App } from './App'

function renderApp() {
  return render(
    <ThemeProvider>
      <App />
    </ThemeProvider>,
  )
}

function seedDemoSession(displayName = 'Demo Operatör', roleId: 'mega-personnel' | 'customer-manager' = 'mega-personnel') {
  writeDemoSession({
    displayName,
    roleId,
    roleLabel:
      roleId === 'mega-personnel'
        ? 'MEGA Teknik Sorumlusu (Örnek)'
        : 'Müşteri Terminal Yöneticisi (Örnek)',
    isDemo: true,
  })
}

function healthyResponse() {
  return new Response('{"status":"healthy"}', { headers: { 'Content-Type': 'application/json' } })
}

beforeEach(() => {
  vi.stubGlobal(
    'fetch',
    vi.fn().mockImplementation(() => Promise.resolve(healthyResponse())),
  )
})

it('redirects unauthenticated root requests to the demo login screen without calling health', () => {
  renderApp()
  expect(window.location.pathname).toBe(ROUTES.login)
  expect(screen.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi', level: 1 })).toBeInTheDocument()
  expect(screen.getByText(/Gerçek kimlik doğrulaması yapılmaz/)).toBeInTheDocument()
  expect(fetch).not.toHaveBeenCalled()
})

it('validates login fields, toggles demo code visibility, and signs into the demo dashboard', async () => {
  const user = userEvent.setup()
  renderApp()

  await user.click(screen.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }))
  expect(screen.getByRole('alert')).toHaveTextContent('Lütfen örnek bir kullanıcı adı girin')

  await user.type(screen.getByLabelText('Kullanıcı adı (Örnek)'), 'tekniker.ali')
  await user.click(screen.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }))
  expect(screen.getByRole('alert')).toHaveTextContent('boş olmayan bir demo giriş metni')

  const codeInput = screen.getByLabelText('Demo giriş kodu')
  expect(codeInput).toHaveAttribute('type', 'password')
  await user.click(screen.getByRole('button', { name: 'Giriş kodunu göster' }))
  expect(codeInput).toHaveAttribute('type', 'text')
  await user.click(screen.getByRole('button', { name: 'Giriş kodunu gizle' }))
  expect(codeInput).toHaveAttribute('type', 'password')

  await user.type(codeInput, 'onizleme')
  await user.selectOptions(screen.getByLabelText('Örnek görünüm profili'), 'customer-manager')
  await user.click(screen.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' }))

  expect(window.location.pathname).toBe(ROUTES.dashboard)
  expect(screen.getByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  expect(screen.getAllByText('tekniker.ali').length).toBeGreaterThanOrEqual(1)
  expect(screen.getByText(/Örnek \/ Demo Veri \(Prototip Modu\)/)).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('supports quick demo sign-in and demo sign-out back to login', async () => {
  const user = userEvent.setup()
  renderApp()

  await user.click(screen.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }))
  expect(window.location.pathname).toBe(ROUTES.dashboard)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))

  await user.click(screen.getByRole('button', { name: 'Çıkış Yap (Demo)' }))
  expect(window.location.pathname).toBe(ROUTES.login)
  expect(screen.getByRole('heading', { name: 'Oturum Başlat (Demo)' })).toBeInTheDocument()
})

it('marks only the missing login field invalid and clears its error when corrected', async () => {
  const user = userEvent.setup()
  renderApp()

  const name = screen.getByLabelText('Kullanıcı adı (Örnek)')
  const code = screen.getByLabelText('Demo giriş kodu')
  const submit = screen.getByRole('button', { name: 'Demo Oturumu ile Giriş Yap' })

  await user.type(name, 'demo.tekniker')
  await user.click(submit)
  expect(name).not.toHaveAttribute('aria-invalid', 'true')
  expect(code).toHaveAttribute('aria-invalid', 'true')
  expect(code).toHaveAccessibleDescription(/boş olmayan bir demo giriş metni/)

  await user.type(code, 'ornek-kod')
  expect(code).not.toHaveAttribute('aria-invalid', 'true')
  await user.clear(name)
  await user.click(submit)
  expect(name).toHaveAttribute('aria-invalid', 'true')
  expect(name).toHaveAccessibleDescription(/örnek bir kullanıcı adı/)
  expect(code).not.toHaveAttribute('aria-invalid', 'true')
})

it('explains the shared demo data for both profile labels before and after sign-in', async () => {
  const user = userEvent.setup()
  renderApp()

  const profile = screen.getByLabelText('Örnek görünüm profili')
  await user.selectOptions(profile, 'mega-personnel')
  expect(profile).toHaveAccessibleDescription(/her iki profil de aynı sentetik verileri/i)
  await user.selectOptions(profile, 'customer-manager')
  expect(profile).toHaveAccessibleDescription(/her iki profil de aynı sentetik verileri/i)

  await user.click(screen.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }))
  expect(screen.getByText(/her iki profil de aynı sentetik verileri/i)).toBeInTheDocument()
  expect(screen.getByText('Marmara Dolum Terminali (Örnek)')).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('navigates between Ana Panel and Sistem Durumu via SPA links and browser history', async () => {
  seedDemoSession()
  const user = userEvent.setup()
  renderApp()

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
  seedDemoSession()
  renderApp()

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
  seedDemoSession()
  const user = userEvent.setup()
  renderApp()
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

it.each([
  ['term-marmara', 'Marmara Dolum Terminali (Örnek)', 6, 'marmara-ada-01'],
  ['term-ege', 'Ege Dağıtım Terminali (Örnek)', 5, 'ege-ada-01'],
  ['term-karadeniz', 'Karadeniz Kıyı Terminali (Örnek)', 4, 'karadeniz-ada-01'],
  ['term-anadolu', 'İç Anadolu Depolama Terminali (Örnek)', 3, 'anadolu-ada-01'],
] as const)('shows only the %s island records from the terminal summary', async (id, name, count, islandId) => {
  seedDemoSession()
  window.history.replaceState(null, '', `/terminaller/${id}`)
  const user = userEvent.setup()
  renderApp()

  const main = within(screen.getByRole('main'))
  expect(main.getByRole('heading', { name, level: 1 })).toBeInTheDocument()
  const summary = main.getByRole('link', { name: /Dolum Adaları/ })
  expect(within(summary).getByText(String(count), { exact: true })).toBeInTheDocument()
  await user.click(summary)
  expect(window.location.pathname).toBe(`/terminaller/${id}/dolum-adalari`)
  expect(main.getByRole('heading', { name: 'Dolum Adaları', level: 1 })).toHaveFocus()
  expect(document.title).toBe(`Dolum Adaları · ${name} | MEGA Maintenance System`)
  expect(main.getByText(name, { exact: true })).toBeInTheDocument()
  const list = within(main.getByRole('list', { name: 'Dolum adası kayıtları' }))
  expect(list.getAllByRole('listitem')).toHaveLength(count)
  await user.click(list.getByRole('link', { name: 'Dolum Adası 1' }))
  expect(window.location.pathname).toBe(`/terminaller/${id}/dolum-adalari/${islandId}`)
  expect(main.getByRole('heading', { name: 'Dolum Adası 1', level: 1 })).toHaveFocus()
  expect(document.title).toBe(`Dolum Adası 1 · ${name} | MEGA Maintenance System`)
  expect(fetch).not.toHaveBeenCalled()
})

it.each([
  ['/terminaller/yok/dolum-adalari', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/yok/dolum-adalari/ege-ada-01', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-marmara/dolum-adalari/bilinmeyen', 'Dolum adası bulunamadı', 'Dolum adalarına dön', '/terminaller/term-marmara/dolum-adalari'],
  ['/terminaller/term-marmara/dolum-adalari/ege-ada-01', 'Dolum adası bulunamadı', 'Dolum adalarına dön', '/terminaller/term-marmara/dolum-adalari'],
  ['/terminaller/term-marmara/dolum-adalari/marmara-ada-01/fazla', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
] as const)('handles the invalid island address %s', (url, heading, label, back) => {
  seedDemoSession()
  window.history.replaceState(null, '', url)
  renderApp()

  expect(screen.getByRole('heading', { name: heading, level: 1 })).toBeInTheDocument()
  expect(document.title).toBe(`${heading} | MEGA Maintenance System`)
  expect(screen.getByRole('link', { name: label })).toHaveAttribute('href', back)
  expect(fetch).not.toHaveBeenCalled()
})

it.each(['mega-personnel', 'customer-manager'] as const)('shows the same island detail to %s', (profile) => {
  seedDemoSession('Demo Operatör', profile)
  window.history.replaceState(null, '', '/terminaller/term-ege/dolum-adalari/ege-ada-01')
  renderApp()

  const main = within(screen.getByRole('main'))
  expect(main.getByRole('heading', { name: 'Dolum Adası 1', level: 1 })).toBeInTheDocument()
  expect(main.getByText('Ege Dağıtım Terminali (Örnek)', { exact: true })).toBeInTheDocument()
  expect(document.title).toBe('Dolum Adası 1 · Ege Dağıtım Terminali (Örnek) | MEGA Maintenance System')
  expect(fetch).not.toHaveBeenCalled()
})

it.each([
  ['term-marmara', 22],
  ['term-ege', 18],
  ['term-karadeniz', 14],
  ['term-anadolu', 10],
] as const)('opens every %s equipment link from its terminal summary', async (id, count) => {
  seedDemoSession()
  window.history.replaceState(null, '', `/terminaller/${id}`)
  const user = userEvent.setup()
  renderApp()

  const main = within(screen.getByRole('main'))
  const summary = main.getByRole('link', { name: /Ekipmanlar/ })
  expect(within(summary).getByText(String(count), { exact: true })).toBeInTheDocument()
  await user.click(summary)
  const path = `/terminaller/${id}/ekipmanlar`
  expect(window.location.pathname).toBe(path)
  expect(main.getByRole('heading', { name: 'Ekipmanlar', level: 1 })).toHaveFocus()
  const list = within(main.getByRole('list', { name: 'Ekipman kayıtları' }))
  const links = list.getAllByRole('link')
  expect(links).toHaveLength(count)
  const hrefs = links.map((link) => link.getAttribute('href'))
  expect(new Set(hrefs).size).toBe(count)
  for (const href of hrefs) {
    expect(href).toMatch(new RegExp(`^${path}/eq-\\d{3}$`))
  }
  expect(fetch).not.toHaveBeenCalled()
})

it.each(['mega-personnel', 'customer-manager'] as const)('shows both non-island equipment cases to %s', async (profile) => {
  seedDemoSession('Demo Operatör', profile)
  window.history.replaceState(null, '', '/terminaller/term-ege/ekipmanlar')
  const user = userEvent.setup()
  renderApp()

  const main = within(screen.getByRole('main'))
  const detailCases = [
    ['039', 'Ada ataması yok'],
    ['040', 'Kurulum konumu bilinmiyor'],
  ] as const
  for (const [number, label] of detailCases) {
    await user.click(main.getByRole('link', { name: new RegExp(`^Örnek Ekipman ${number}`) }))
    expect(window.location.pathname).toBe(`/terminaller/term-ege/ekipmanlar/eq-${number}`)
    expect(main.getByRole('heading', { name: `Örnek Ekipman ${number}`, level: 1 })).toHaveFocus()
    expect(main.getByText(label, { exact: true })).toBeInTheDocument()
    await user.click(main.getByRole('link', { name: 'Ekipmanlara dön' }))
  }
  expect(fetch).not.toHaveBeenCalled()
})

it.each([
  ['/terminaller/yok/ekipmanlar', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
  ['/terminaller/term-marmara/dolum-adalari/ege-ada-01/ekipmanlar', 'Dolum adası bulunamadı', 'Dolum adalarına dön', '/terminaller/term-marmara/dolum-adalari'],
  ['/terminaller/term-ege/ekipmanlar/eq-001', 'Ekipman bulunamadı', 'Ekipmanlara dön', '/terminaller/term-ege/ekipmanlar'],
  ['/terminaller/term-ege/ekipmanlar/yok', 'Ekipman bulunamadı', 'Ekipmanlara dön', '/terminaller/term-ege/ekipmanlar'],
  ['/terminaller/term-ege/dolum-adalari/ege-ada-02/ekipmanlar/eq-023', 'Ekipman bulunamadı', 'Ekipmanlara dön', '/terminaller/term-ege/dolum-adalari/ege-ada-02/ekipmanlar'],
  ['/terminaller/term-ege/dolum-adalari/ege-ada-01/ekipmanlar/eq-039', 'Ekipman bulunamadı', 'Ekipmanlara dön', '/terminaller/term-ege/dolum-adalari/ege-ada-01/ekipmanlar'],
  ['/terminaller/term-ege/ekipmanlar/eq-023/fazla', 'Terminal bulunamadı', 'Terminallere dön', '/terminaller'],
] as const)('handles the invalid equipment address %s in its own scope', (url, heading, label, back) => {
  seedDemoSession()
  window.history.replaceState(null, '', url + '?q=BATI&durum=planned-maintenance')
  renderApp()

  const main = within(screen.getByRole('main'))
  expect(main.getByRole('heading', { name: heading, level: 1 })).toBeInTheDocument()
  expect(main.getByRole('link', { name: label })).toHaveAttribute('href', back + '?q=BATI&durum=planned-maintenance')
  expect(fetch).not.toHaveBeenCalled()
})

it.each([
  '/terminaller/term-ege/ekipmanlar',
  '/terminaller/term-ege/dolum-adalari/ege-ada-01/ekipmanlar/eq-023',
])('preserves the demo sign-in gate for %s', (url) => {
  window.history.replaceState(null, '', url)
  renderApp()
  expect(window.location.pathname).toBe('/giris')
  expect(fetch).not.toHaveBeenCalled()
})

it('combines Turkish terminal or region search with status and can clear an empty result', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', '/terminaller')
  const user = userEvent.setup()
  renderApp()

  expect(screen.getByRole('heading', { name: 'Terminaller', level: 1 })).toBeInTheDocument()
  expect(screen.getByRole('status')).toHaveTextContent('4 terminal')
  const query = screen.getByRole('searchbox', { name: 'Terminal ara' })
  const status = screen.getByRole('combobox', { name: 'Durum' })
  await user.type(query, '  İÇ ANADOLU  ')
  expect(screen.getByRole('status')).toHaveTextContent('1 terminal')
  expect(screen.getByRole('link', { name: /İç Anadolu Depolama Terminali/ })).toBeInTheDocument()
  await user.clear(query)
  await user.type(query, 'BATI')
  expect(screen.getByRole('status')).toHaveTextContent('2 terminal')
  await user.selectOptions(status, within(status).getByRole('option', { name: 'Planlı Bakım' }))
  expect(screen.getByRole('status')).toHaveTextContent('1 terminal')
  expect(screen.getByRole('link', { name: /Ege Dağıtım Terminali/ })).toBeInTheDocument()
  expect(screen.queryByRole('link', { name: /Marmara Dolum Terminali/ })).not.toBeInTheDocument()
  await user.selectOptions(status, within(status).getByRole('option', { name: 'Servis Kaydı Açık' }))
  expect(screen.getByText('Filtrelere uyan terminal bulunamadı.')).toBeInTheDocument()
  screen.getByRole('button', { name: 'Filtreleri temizle' }).focus()
  await user.keyboard('{Enter}')
  expect(query).toHaveValue('')
  expect(query).toHaveFocus()
  expect(screen.getByRole('status')).toHaveTextContent('4 terminal')
  expect(fetch).not.toHaveBeenCalled()
})

it.each([
  '/terminaller',
  '/terminaller/term-marmara',
  '/terminaller/%ZZ',
  '/terminaller/term-ege/dolum-adalari',
  '/terminaller/term-ege/dolum-adalari/ege-ada-01',
])(
  'redirects signed-out terminal URL %s to demo login without calling the API',
  (path) => {
    window.history.replaceState(null, '', path)
    renderApp()

    expect(window.location.pathname).toBe('/giris')
    expect(screen.getByRole('heading', { name: 'MEGA Çalışma Alanı Prototipi', level: 1 })).toBeInTheDocument()
    expect(fetch).not.toHaveBeenCalled()
  },
)

it('reads URL filters, ignores unknown statuses, and removes filters when cleared', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', '/terminaller?q=%C4%B0%C3%87+ANADOLU&durum=bilinmeyen')
  const user = userEvent.setup()
  renderApp()

  const query = screen.getByRole('searchbox', { name: 'Terminal ara' })
  expect(query).toHaveValue('İÇ ANADOLU')
  expect(screen.getByRole('combobox', { name: 'Durum' })).toHaveValue('')
  const result = screen.getByRole('status')
  expect(result).toBeInstanceOf(HTMLOutputElement)
  expect(result).toHaveTextContent('1 terminal')
  expect(screen.getByRole('link', { name: /İç Anadolu Depolama Terminali/ })).toHaveAttribute(
    'href',
    '/terminaller/term-anadolu?q=%C4%B0%C3%87+ANADOLU',
  )
  await user.click(screen.getByRole('button', { name: 'Filtreleri temizle' }))
  expect(window.location.search).toBe('')
  expect(query).toHaveFocus()
  expect(screen.getByRole('status')).toHaveTextContent('4 terminal')
})

it.each(['/terminaller/bilinmeyen', '/terminaller/%ZZ', '/terminaller/term-marmara/fazla'])(
  'offers the terminal list for invalid terminal URL %s',
  async (path) => {
    seedDemoSession()
    window.history.replaceState(null, '', path)
    const user = userEvent.setup()
    renderApp()

    expect(screen.getByRole('heading', { name: 'Terminal bulunamadı', level: 1 })).toBeInTheDocument()
    expect(document.title).toBe('Terminal bulunamadı | MEGA Maintenance System')
    await user.click(screen.getByRole('link', { name: 'Terminallere dön' }))
    expect(window.location.pathname).toBe('/terminaller')
    expect(screen.getByRole('heading', { name: 'Terminaller', level: 1 })).toHaveFocus()
    expect(fetch).not.toHaveBeenCalled()
  },
)

it.each(['mega-personnel', 'customer-manager'] as const)('shows the same synthetic detail for %s', (profile) => {
  seedDemoSession('Demo Operatör', profile)
  window.history.replaceState(null, '', '/terminaller/term-karadeniz')
  renderApp()

  expect(screen.getByRole('heading', { name: 'Karadeniz Kıyı Terminali (Örnek)', level: 1 })).toBeInTheDocument()
  expect(screen.getByText('Servis Kaydı Açık', { exact: true })).toBeInTheDocument()
  expect(screen.getByText('4', { exact: true })).toBeInTheDocument()
  expect(screen.getByText('14', { exact: true })).toBeInTheDocument()
  expect(fetch).not.toHaveBeenCalled()
})

it('displays health states on Sistem Durumu, allows retry, and handles timeout/unmount cleanly', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  vi.mocked(fetch).mockRejectedValueOnce(new Error('synthetic internal detail'))
  const user = userEvent.setup()
  renderApp()

  expect(screen.getByRole('heading', { name: 'Sistem Bağlantısı', level: 1 })).toBeInTheDocument()
  await waitFor(() =>
    expect(screen.getByRole('status')).toHaveTextContent("Backend'e ulaşılamıyor"),
  )
  expect(screen.queryByText('synthetic internal detail')).not.toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Yeniden kontrol et' }))
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
  expect(fetch).toHaveBeenCalledTimes(2)
})

it('shows a safe message for an unexpected API response on Sistem Durumu', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  vi.mocked(fetch).mockResolvedValue(
    new Response('{"detail":"synthetic internal detail"}', {
      headers: { 'Content-Type': 'application/json' },
    }),
  )
  renderApp()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Beklenmeyen yanıt'))
  expect(screen.queryByText('synthetic internal detail')).not.toBeInTheDocument()
})

it('bounds a stalled request and re-enables retry after timeout', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  vi.useFakeTimers()
  vi.mocked(fetch).mockImplementation(
    (_url, options) =>
      new Promise((_resolve, reject) => {
        options?.signal?.addEventListener('abort', () =>
          reject(new DOMException('Aborted', 'AbortError')),
        )
      }),
  )
  renderApp()

  await act(() => vi.advanceTimersByTimeAsync(8000))

  expect(screen.getByRole('status')).toHaveTextContent("Backend'e ulaşılamıyor")
  expect(screen.getByRole('button', { name: 'Yeniden kontrol et' })).toBeEnabled()
  vi.useRealTimers()
})

it('aborts a pending request when the screen unmounts', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', ROUTES.systemHealth)
  let signal: AbortSignal | null | undefined
  vi.mocked(fetch).mockImplementation(
    (_url, options) =>
      new Promise((_resolve, reject) => {
        signal = options?.signal
        signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
      }),
  )
  const view = renderApp()
  view.unmount()
  expect(signal?.aborted).toBe(true)
  await act(() => Promise.resolve())
})

it('offers an explicit not-found screen for unknown paths both signed in and signed out', async () => {
  window.history.replaceState(null, '', '/unknown')
  const view = renderApp()
  expect(screen.getByRole('heading', { name: 'Sayfa bulunamadı' })).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'Giriş ekranına dön' })).toHaveAttribute('href', ROUTES.login)
  expect(fetch).not.toHaveBeenCalled()
  view.unmount()

  seedDemoSession()
  window.history.replaceState(null, '', '/unknown')
  renderApp()
  expect(screen.getByRole('heading', { name: 'Sayfa bulunamadı' })).toBeInTheDocument()
  const backLink = screen.getByRole('link', { name: 'Ana panele dön' })
  expect(backLink).toHaveAttribute('href', ROUTES.dashboard)
  const user = userEvent.setup()
  await user.click(backLink)
  expect(window.location.pathname).toBe(ROUTES.dashboard)
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('redirects signed-in users away from login route and keeps theme controls working', async () => {
  seedDemoSession()
  window.history.replaceState(null, '', ROUTES.login)
  const user = userEvent.setup()
  renderApp()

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
  const view = renderApp()
  expect(document.documentElement).toHaveClass('dark')
  expect(screen.getByRole('button', { name: 'Açık temaya geç' })).toBeInTheDocument()
  view.unmount()

  localStorage.setItem('mega-theme', 'invalid')
  vi.mocked(window.matchMedia).mockReturnValue({ matches: true } as MediaQueryList)
  const view2 = renderApp()
  expect(document.documentElement).toHaveClass('dark')
  view2.unmount()

  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
    throw new Error('Storage blocked')
  })
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw new Error('Storage blocked')
  })
  const user = userEvent.setup()
  renderApp()
  await user.click(screen.getByRole('button', { name: 'Tek Tıkla Örnek Giriş (Demo Operatör)' }))
  expect(screen.getByRole('heading', { name: 'Ana Panel', level: 1 })).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
})

it('opens a labelled mobile dialog, closes on navigation or Escape, and restores focus', async () => {
  seedDemoSession()
  const user = userEvent.setup()
  renderApp()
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
  seedDemoSession()
  const user = userEvent.setup()
  renderApp()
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
    useDemoAuth()
    return null
  }
  expect(() => render(<BrokenRouterConsumer />)).toThrow('useRouter must be used within RouterProvider')
  expect(() => render(<BrokenAuthConsumer />)).toThrow('useDemoAuth must be used within DemoAuthProvider')
})
