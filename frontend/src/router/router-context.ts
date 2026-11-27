import { createContext, useContext } from 'react'

export interface RouterContextValue {
  pathname: string
  navigate: (to: string, options?: { replace?: boolean }) => void
}

export const RouterContext = createContext<RouterContextValue | null>(null)

export function useRouter(): RouterContextValue {
  const value = useContext(RouterContext)
  if (!value) throw new Error('useRouter must be used within RouterProvider')
  return value
}
