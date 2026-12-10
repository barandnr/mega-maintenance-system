import { useEffect, useState, type ReactNode } from 'react'
import { login, logout, readSession, type SessionUser } from '@/api/auth'
import { AuthContext } from './auth-context'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<SessionUser | null>(null)
  const [checkingSession, setCheckingSession] = useState(true)

  useEffect(() => {
    const controller = new AbortController()
    void readSession(controller.signal)
      .then((user) => {
        if (!controller.signal.aborted) setSession(user)
      })
      .catch(() => {
        // Until the server validates a session, the route stays signed out.
      })
      .finally(() => {
        if (!controller.signal.aborted) setCheckingSession(false)
      })
    return () => controller.abort()
  }, [])

  const signIn = async (userName: string, password: string) => {
    const user = await login(userName, password)
    setSession(user)
    return user !== null
  }

  const signOut = async () => {
    await logout()
    setSession(null)
  }

  return (
    <AuthContext.Provider value={{ session, checkingSession, signIn, signOut }}>
      {children}
    </AuthContext.Provider>
  )
}
