import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { openEventStream, type ConnectionState, type RawEvent } from '../api/events'

export interface EventsListener {
  /** Called after every (re)connect once `ready` arrived: re-read the screen (FR-028). */
  onReady?(): void
  onEvent?(event: RawEvent): void
}

interface EventsContextValue {
  state: ConnectionState
  subscribe(listener: EventsListener): () => void
}

const EventsContext = createContext<EventsContextValue | null>(null)

/** One EventSource per tab, shared by all screens. */
export function EventsProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<ConnectionState>('connecting')
  const listeners = useRef(new Set<EventsListener>())

  useEffect(
    () =>
      openEventStream({
        onState: setState,
        onReady: () => listeners.current.forEach((l) => l.onReady?.()),
        onEvent: (e) => listeners.current.forEach((l) => l.onEvent?.(e)),
      }),
    [],
  )

  const subscribe = useCallback((listener: EventsListener) => {
    listeners.current.add(listener)
    return () => {
      listeners.current.delete(listener)
    }
  }, [])
  const value = useMemo<EventsContextValue>(() => ({ state, subscribe }), [state, subscribe])

  return <EventsContext.Provider value={value}>{children}</EventsContext.Provider>
}

export function useConnectionState(): ConnectionState {
  const ctx = useContext(EventsContext)
  if (!ctx) throw new Error('useConnectionState outside EventsProvider')
  return ctx.state
}

/** Subscribes for the component's lifetime; the latest callbacks are used without resubscribing. */
export function useEvents(listener: EventsListener): void {
  const ctx = useContext(EventsContext)
  if (!ctx) throw new Error('useEvents outside EventsProvider')
  const latest = useRef(listener)
  latest.current = listener
  const { subscribe } = ctx
  useEffect(
    () =>
      subscribe({
        onReady: () => latest.current.onReady?.(),
        onEvent: (e) => latest.current.onEvent?.(e),
      }),
    [subscribe],
  )
}
