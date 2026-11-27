import { createContext, useContext } from 'react'
import type { DemoRoleOption, DemoSession } from './demo-auth'

export interface DemoAuthContextValue {
  session: DemoSession | null
  signInDemo: (displayName: string, roleId: DemoRoleOption['id']) => void
  signOutDemo: () => void
}

export const DemoAuthContext = createContext<DemoAuthContextValue | null>(null)

export function useDemoAuth(): DemoAuthContextValue {
  const value = useContext(DemoAuthContext)
  if (!value) throw new Error('useDemoAuth must be used within DemoAuthProvider')
  return value
}
