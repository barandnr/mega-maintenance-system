import type { MouseEvent } from 'react'
import { useRouter } from '@/router/router-context'

export function Brand({
  compact = false,
  href = '/',
  onNavigate,
}: {
  compact?: boolean
  href?: string
  onNavigate?: () => void
}) {
  const { navigate } = useRouter()

  const handleClick = (event: MouseEvent<HTMLAnchorElement>) => {
    event.preventDefault()
    navigate(href)
    onNavigate?.()
  }

  return (
    <a
      href={href}
      onClick={handleClick}
      aria-label="MEGA Maintenance System ana sayfa"
      className={`brand ${compact ? 'brand-compact' : ''}`}
    >
      <span className="brand-wordmark">MEGA</span>
      <span className="brand-name">Maintenance System</span>
    </a>
  )
}
