import { useEffect, useState } from 'react'
import { readTerminals, type PilotTerminal } from '@/api/terminals'

type PilotResourceState<T> =
  | { kind: 'loading' }
  | { kind: 'error' }
  | { kind: 'ready'; data: T }

export function usePilotResource<T>(read: (signal: AbortSignal) => Promise<T>) {
  const [state, setState] = useState<PilotResourceState<T>>({ kind: 'loading' })
  const [request, setRequest] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const timeout = window.setTimeout(() => {
      controller.abort()
      setState({ kind: 'error' })
    }, 10_000)

    void read(controller.signal)
      .then((data) => {
        if (!controller.signal.aborted) setState({ kind: 'ready', data })
      })
      .catch(() => {
        if (!controller.signal.aborted) setState({ kind: 'error' })
      })
      .finally(() => window.clearTimeout(timeout))

    return () => {
      window.clearTimeout(timeout)
      controller.abort()
    }
  }, [read, request])

  function retry() {
    setState({ kind: 'loading' })
    setRequest((current) => current + 1)
  }

  return { state, retry }
}

export function usePilotTerminals() {
  return usePilotResource<readonly PilotTerminal[]>(readTerminals)
}
