import { CalendarClock, CheckCircle2, CircleAlert } from 'lucide-react'
import { DEMO_TERMINAL_STATUS_LABELS, type DemoTerminalStatus } from './demo-terminals'

const appearance = {
  normal: {
    icon: CheckCircle2,
    colors: 'bg-accent text-secondary-text',
  },
  'planned-maintenance': {
    icon: CalendarClock,
    colors: 'bg-muted text-heading',
  },
  'service-open': {
    icon: CircleAlert,
    colors: 'bg-amber-50 text-amber-900 dark:bg-amber-950/50 dark:text-amber-200',
  },
} satisfies Record<DemoTerminalStatus, { icon: typeof CheckCircle2; colors: string }>

export function TerminalStatusBadge({ status }: Readonly<{ status: DemoTerminalStatus }>) {
  const { icon: Icon, colors } = appearance[status]

  return (
    <span className={`inline-flex w-fit items-center gap-1.5 rounded-full px-2.5 py-1 text-[11px] font-semibold ${colors}`}>
      <Icon size={12} className="shrink-0" aria-hidden="true" />
      {DEMO_TERMINAL_STATUS_LABELS[status]}
    </span>
  )
}
