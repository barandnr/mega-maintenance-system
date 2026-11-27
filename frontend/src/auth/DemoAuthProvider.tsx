import { useCallback, useState, type ReactNode } from 'react'
import {
  clearDemoSession,
  DEMO_ROLES,
  readDemoSession,
  writeDemoSession,
  type DemoRoleOption,
  type DemoSession,
} from './demo-auth'
import { DemoAuthContext } from './demo-auth-context'

export function DemoAuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<DemoSession | null>(readDemoSession)

  const signInDemo = useCallback((displayName: string, roleId: DemoRoleOption['id']) => {
    const role = DEMO_ROLES.find((item) => item.id === roleId) ?? DEMO_ROLES[0]!
    const next: DemoSession = {
      displayName: displayName.trim(),
      roleId: role.id,
      roleLabel: role.label,
      isDemo: true,
    }
    writeDemoSession(next)
    setSession(next)
  }, [])

  const signOutDemo = useCallback(() => {
    clearDemoSession()
    setSession(null)
  }, [])

  return (
    <DemoAuthContext.Provider value={{ session, signInDemo, signOutDemo }}>
      {children}
    </DemoAuthContext.Provider>
  )
}
