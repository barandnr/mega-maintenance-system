import { useCallback, useEffect, useRef, useState } from 'react'
import { checkHealth, type HealthResult } from '@/api/health'

export type ConnectionStatus = HealthResult | 'checking'

export function useHealth() {
  const [status, setStatus] = useState<ConnectionStatus>('checking')
  const [checkedAt, setCheckedAt] = useState<Date | null>(null)
  const request = useRef<AbortController | null>(null)

  const loadHealth = useCallback(() => {
    request.current?.abort()
    const controller = new AbortController()
    request.current = controller
    const timeout = window.setTimeout(() => controller.abort(), 8000)

    return checkHealth(controller.signal)
      .then((result) => {
        if (!controller.signal.aborted) {
          setStatus(result)
          setCheckedAt(new Date())
        }
      })
      .catch(() => {
        if (request.current === controller) {
          setStatus('unreachable')
          setCheckedAt(new Date())
        }
      })
      .finally(() => window.clearTimeout(timeout))
  }, [])

  useEffect(() => {
    void loadHealth()
    return () => {
      const controller = request.current
      request.current = null
      controller?.abort()
    }
  }, [loadHealth])

  const refresh = () => {
    setStatus('checking')
    return loadHealth()
  }

  return { status, checkedAt, refresh }
}
