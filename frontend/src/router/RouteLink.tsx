import type { ComponentProps } from 'react'
import { useRouter } from './router-context'
import type { AppRoutePath } from './routes'

interface RouteLinkProps extends Omit<ComponentProps<'a'>, 'href' | 'onClick'> {
  href: AppRoutePath
  onNavigate?: () => void
}

export function RouteLink({ href, onNavigate, ...props }: Readonly<RouteLinkProps>) {
  const { navigate } = useRouter()

  return (
    <a
      {...props}
      href={href}
      onClick={(event) => {
        const { target } = event.currentTarget
        const modifiedClick = event.altKey || event.ctrlKey || event.metaKey || event.shiftKey
        const opensElsewhere = target && target !== '_self'
        if (event.defaultPrevented || event.button !== 0 || modifiedClick || opensElsewhere ||
          event.currentTarget.hasAttribute('download')) {
          return
        }

        event.preventDefault()
        navigate(href)
        onNavigate?.()
      }}
    />
  )
}
