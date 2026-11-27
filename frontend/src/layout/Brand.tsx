import { RouteLink } from '@/router/RouteLink'
import { ROUTES, type AppRoutePath } from '@/router/routes'

export function Brand({
  compact = false,
  href = ROUTES.dashboard,
  onNavigate,
}: {
  compact?: boolean
  href?: AppRoutePath
  onNavigate?: () => void
}) {
  return (
    <RouteLink
      href={href}
      onNavigate={onNavigate}
      aria-label="MEGA Maintenance System ana sayfa"
      className={`brand ${compact ? 'brand-compact' : ''}`}
    >
      <span className="brand-wordmark">MEGA</span>
      <span className="brand-name">Maintenance System</span>
    </RouteLink>
  )
}
