import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { RouterContext } from './router-context'

function normalizePathname(path: string): string {
  if (!path || path === '/') return '/'
  return path.endsWith('/') ? path.slice(0, -1) : path
}

function readLocation({ pathname, search }: Pick<Location, 'pathname' | 'search'>) {
  return { pathname: normalizePathname(pathname), search }
}

export function RouterProvider({ children }: { children: ReactNode }) {
  const [location, setLocation] = useState(() => readLocation(window.location))

  useEffect(() => {
    const handlePopState = () => {
      setLocation(readLocation(window.location))
    }
    window.addEventListener('popstate', handlePopState)
    return () => window.removeEventListener('popstate', handlePopState)
  }, [])

  const navigate = useCallback((to: string, options?: { replace?: boolean }) => {
    const current = readLocation(window.location)
    const target = readLocation(new URL(to, window.location.origin))
    const pathChanged = current.pathname !== target.pathname
    if (!pathChanged && current.search === target.search) return

    const method = options?.replace ? 'replaceState' : 'pushState'
    window.history[method](null, '', target.pathname + target.search)
    if (pathChanged) window.scrollTo(0, 0)
    setLocation(target)
  }, [])

  const router = useMemo(() => ({ ...location, navigate }), [location, navigate])

  return <RouterContext.Provider value={router}>{children}</RouterContext.Provider>
}
