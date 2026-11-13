import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './App'
import { ThemeProvider } from '@/theme/ThemeProvider'

function renderApp() {
  return render(
    <ThemeProvider>
      <App />
    </ThemeProvider>,
  )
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

it('opens the overview and displays the real response state in a live region', async () => {
  renderApp()
  expect(screen.getByRole('heading', { name: 'Genel Bakış', level: 1 })).toBeInTheDocument()
  expect(screen.getByRole('status')).toHaveTextContent('Kontrol ediliyor')
  expect(screen.getByRole('button', { name: 'Kontrol ediliyor…' })).toBeDisabled()

  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
  expect(screen.getByRole('status')).toHaveAttribute('aria-live', 'polite')
  expect(screen.getByText(/Son kontrol/)).not.toHaveTextContent('bekleniyor')
  expect(screen.getByRole('button', { name: 'Yeniden kontrol et' })).toBeEnabled()
})

it('shows every planned navigation item as disabled without a destination', async () => {
  renderApp()
  const navigation = screen.getByRole('navigation', { name: 'Ana navigasyon' })
  expect(within(navigation).getByRole('link', { name: 'Genel Bakış' })).toHaveAttribute(
    'aria-current',
    'page',
  )
  for (const name of [
    'Terminaller',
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
    expect(button).toHaveAccessibleDescription('Aşağıdaki modüller henüz geliştirilmedi.')
    expect(button).not.toHaveAttribute('href')
  }
  const user = userEvent.setup()
  await user.click(within(navigation).getByRole('button', { name: 'Terminaller' }))
  expect(window.location.pathname).toBe('/')
})

it('allows retry after a connection failure and replaces the previous state', async () => {
  vi.mocked(fetch).mockRejectedValueOnce(new Error('synthetic internal detail'))
  const user = userEvent.setup()
  renderApp()

  await waitFor(() =>
    expect(screen.getByRole('status')).toHaveTextContent("Backend'e ulaşılamıyor"),
  )
  expect(screen.queryByText('synthetic internal detail')).not.toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Yeniden kontrol et' }))
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Bağlantı başarılı'))
  expect(fetch).toHaveBeenCalledTimes(2)
})

it('shows a safe message for an unexpected API response', async () => {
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

it('offers an explicit not-found screen for unknown paths', () => {
  window.history.replaceState(null, '', '/unknown')
  renderApp()
  expect(screen.getByRole('heading', { name: 'Sayfa bulunamadı' })).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'Genel bakışa dön' })).toHaveAttribute('href', '/')
  expect(screen.getByRole('link', { name: 'Genel Bakış' })).not.toHaveAttribute('aria-current')
  expect(fetch).not.toHaveBeenCalled()
})

it('switches both themes and persists the selection', async () => {
  const user = userEvent.setup()
  renderApp()
  await user.click(screen.getByRole('button', { name: 'Koyu temaya geç' }))
  expect(document.documentElement).toHaveClass('dark')
  expect(localStorage.getItem('mega-theme')).toBe('dark')
  await user.click(screen.getByRole('button', { name: 'Açık temaya geç' }))
  expect(document.documentElement).not.toHaveClass('dark')
  expect(localStorage.getItem('mega-theme')).toBe('light')
})

it('starts with a saved dark theme', () => {
  localStorage.setItem('mega-theme', 'dark')
  renderApp()
  expect(document.documentElement).toHaveClass('dark')
  expect(screen.getByRole('button', { name: 'Açık temaya geç' })).toBeInTheDocument()
})

it('uses the system preference when a stored value is invalid', () => {
  localStorage.setItem('mega-theme', 'invalid')
  vi.mocked(window.matchMedia).mockReturnValue({ matches: true } as MediaQueryList)
  renderApp()
  expect(document.documentElement).toHaveClass('dark')
})

it('allows theme changes when browser storage is blocked', async () => {
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
    throw new Error('Storage blocked')
  })
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw new Error('Storage blocked')
  })
  const user = userEvent.setup()
  renderApp()
  await user.click(screen.getByRole('button', { name: 'Koyu temaya geç' }))
  expect(document.documentElement).toHaveClass('dark')
})

it('opens a labelled mobile dialog and restores keyboard focus on Escape', async () => {
  const user = userEvent.setup()
  renderApp()
  const trigger = screen.getByRole('button', { name: 'Menüyü aç' })
  await user.click(trigger)
  const dialog = screen.getByRole('dialog', { name: 'Çalışma alanı menüsü' })
  expect(dialog).toHaveAccessibleDescription('Genel bakış ve geliştirilmesi planlanan modüller.')
  expect(within(dialog).getByRole('navigation')).toBeInTheDocument()
  await user.keyboard('{Escape}')
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(trigger).toHaveFocus()
})

it('closes the mobile menu using its Turkish close control', async () => {
  const user = userEvent.setup()
  renderApp()
  await user.click(screen.getByRole('button', { name: 'Menüyü aç' }))
  await user.click(screen.getByRole('button', { name: 'Menüyü kapat' }))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
})

it('makes the skip link the first keyboard destination', async () => {
  const user = userEvent.setup()
  renderApp()
  await user.tab()
  expect(screen.getByRole('link', { name: 'İçeriğe geç' })).toHaveFocus()
  expect(screen.getByRole('link', { name: 'İçeriğe geç' })).toHaveAttribute('href', '#main-content')
  expect(screen.getByRole('main')).toHaveAttribute('id', 'main-content')
})
