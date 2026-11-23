import { API_EVENT_TYPES, type ApiEventType } from './types'

// Live updates from GET /api/events (specs/003-daemon-api/contracts/events.md, research R-SSE-1).
// Events are hints to re-read state over REST; after every (re)connect the client waits for
// `ready` and then re-reads the current screen. Unknown event types and keys are ignored.

export type ConnectionState = 'connecting' | 'live' | 'offline'

/** A known event as received: `data` is untrusted parsed JSON (checked by `planRefetch`). */
export interface RawEvent {
  type: ApiEventType
  data: unknown
}

export interface EventStreamHandlers {
  onState(state: ConnectionState): void
  onReady(): void
  onEvent(event: RawEvent): void
}

/** Parses one SSE `data` payload; returns null for broken frames. */
export function parseEvent(type: ApiEventType, data: string): RawEvent | null {
  try {
    return { type, data: JSON.parse(data) as unknown }
  } catch {
    return null
  }
}

/**
 * Opens one EventSource and keeps it open; the browser reconnects by itself (`retry: 2000` from
 * the daemon). Returns a function that closes the stream.
 */
export function openEventStream(handlers: EventStreamHandlers, url = '/api/events'): () => void {
  if (typeof EventSource === 'undefined') {
    handlers.onState('offline')
    return () => {}
  }
  let source: EventSource | null = null
  let reopen: ReturnType<typeof setTimeout> | undefined
  let closed = false

  const open = () => {
    handlers.onState('connecting')
    const s = new EventSource(url)
    source = s
    s.addEventListener('ready', () => {
      handlers.onState('live')
      handlers.onReady()
    })
    s.onerror = () => {
      handlers.onState('offline')
      // CONNECTING: the browser retries by itself. CLOSED: it gave up (e.g. a non-200 answer while
      // the daemon restarts), so reopen after a pause.
      if (s.readyState === EventSource.CLOSED && !closed) {
        clearTimeout(reopen)
        reopen = setTimeout(open, 3000)
      }
    }
    for (const type of API_EVENT_TYPES) {
      s.addEventListener(type, (e) => {
        const event = parseEvent(type, (e as MessageEvent<string>).data)
        if (event) handlers.onEvent(event)
      })
    }
  }

  open()
  return () => {
    closed = true
    clearTimeout(reopen)
    source?.close()
  }
}
