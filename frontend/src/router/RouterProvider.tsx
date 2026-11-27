import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { RouterContext } from './router-context'

function normalizePathname(path: string): string {
  if (!path || path === '/') return '/'
  return path.endsWith('/') ? path.slice(0, -1) : path
}

export function RouterProvider({ children }: { children: ReactNode }) {
  const [pathname, setPathname] = useState(() => normalizePathname(window.location.pathname))

  useEffect(() => {
    const handlePopState = () => {
      setPathname(normalizePathname(window.location.pathname))
    }
    window.addEventListener('popstate', handlePopState)
    return () => window.removeEventListener('popstate', handlePopState)
  }, [])

  const navigate = useCallback((to: string, options?: { replace?: boolean }) => {
    const target = normalizePathname(to)
    if (normalizePathname(window.location.pathname) !== target) {
      if (options?.replace) {
        window.history.replaceState(null, '', target)
      } else {
        window.history.pushState(null, '', target)
      }
      window.scrollTo(0, 0)
    }
    setPathname(target)
  }, [])

  return (
    <RouterContext.Provider value={{ pathname, navigate }}>{children}</RouterContext.Provider>
  )
}
