export const ROUTES = {
  dashboard: '/',
  login: '/giris',
  systemHealth: '/sistem-durumu',
} as const

export type AppRoutePath = (typeof ROUTES)[keyof typeof ROUTES]

export function getRouteTitle(pathname: string): string {
  switch (pathname) {
    case ROUTES.dashboard:
      return 'Ana Panel'
    case ROUTES.login:
      return 'Giriş'
    case ROUTES.systemHealth:
      return 'Sistem Durumu'
    default:
      return 'Sayfa bulunamadı'
  }
}
