import { useEffect, useState } from 'react'
import { readTerminals, type PilotTerminal } from '@/api/terminals'

type TerminalState =
  | { kind: 'loading' }
  | { kind: 'error' }
  | { kind: 'ready'; terminals: readonly PilotTerminal[] }

export function usePilotTerminals() {
  const [state, setState] = useState<TerminalState>({ kind: 'loading' })
  const [request, setRequest] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const timeout = window.setTimeout(() => {
      controller.abort()
      setState({ kind: 'error' })
    }, 10_000)

    void readTerminals(controller.signal)
      .then((terminals) => {
        if (!controller.signal.aborted) setState({ kind: 'ready', terminals })
      })
      .catch(() => {
        if (!controller.signal.aborted) setState({ kind: 'error' })
      })
      .finally(() => window.clearTimeout(timeout))

    return () => {
      window.clearTimeout(timeout)
      controller.abort()
    }
  }, [request])

  function retry() {
    setState({ kind: 'loading' })
    setRequest((current) => current + 1)
  }

  return { state, retry }
}
