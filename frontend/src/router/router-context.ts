import { createContext, useContext } from 'react'
import type { AppRouteHref } from './routes'

export interface RouterContextValue {
  pathname: string
  search: string
  navigate: (to: AppRouteHref, options?: { replace?: boolean }) => void
}

export const RouterContext = createContext<RouterContextValue | null>(null)

export function useRouter(): RouterContextValue {
  const value = useContext(RouterContext)
  if (!value) throw new Error('useRouter must be used within RouterProvider')
  return value
}
