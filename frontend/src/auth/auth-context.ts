import { createContext, useContext } from 'react'
import type { SessionUser } from '@/api/auth'

interface AuthContextValue {
  session: SessionUser | null
  checkingSession: boolean
  signIn: (userName: string, password: string) => Promise<boolean>
  signOut: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth must be used within AuthProvider')
  return value
}
