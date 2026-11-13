export function Brand({
  compact = false,
  onNavigate,
}: {
  compact?: boolean
  onNavigate?: () => void
}) {
  return (
    <a
      href="/"
      onClick={onNavigate}
      aria-label="MEGA Maintenance System ana sayfa"
      className={`brand ${compact ? 'brand-compact' : ''}`}
    >
      <span className="brand-wordmark">MEGA</span>
      <span className="brand-name">Maintenance System</span>
    </a>
  )
}
