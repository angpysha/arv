import { createContext, useCallback, useContext, useRef, useState, type ReactNode } from 'react'

// Unsent text of forms (new thread, reply, verdict note), keyed by data-model.md `Draft.key`.
// Lives above the screens so state refreshes never wipe what the human is typing (FR-031).

interface DraftsContextValue {
  get(key: string): string
  set(key: string, value: string): void
  clear(key: string): void
}

const DraftsContext = createContext<DraftsContextValue | null>(null)

export function DraftsProvider({ children }: { children: ReactNode }) {
  const store = useRef(new Map<string, string>())
  const api = useRef<DraftsContextValue>({
    get: (key) => store.current.get(key) ?? '',
    set: (key, value) => {
      if (value === '') store.current.delete(key)
      else store.current.set(key, value)
    },
    clear: (key) => {
      store.current.delete(key)
    },
  })
  return <DraftsContext.Provider value={api.current}>{children}</DraftsContext.Provider>
}

/** Read-only access to all drafts (e.g. keep a thread visible while it has an unsent reply). */
export function useDraftPeek(): (key: string) => string {
  const ctx = useContext(DraftsContext)
  if (!ctx) throw new Error('useDraftPeek outside DraftsProvider')
  return ctx.get
}

/**
 * `useState` backed by the drafts store: the value survives remounts of the form. Without a stored draft the
 * form starts from `initial` (e.g. the proposal being edited).
 */
export function useDraft(key: string, initial = ''): [string, (value: string) => void, () => void] {
  const ctx = useContext(DraftsContext)
  if (!ctx) throw new Error('useDraft outside DraftsProvider')
  const [value, setValue] = useState(() => {
    const stored = ctx.get(key)
    if (stored !== '' || initial === '') return stored
    ctx.set(key, initial)
    return initial
  })
  const update = useCallback(
    (v: string) => {
      ctx.set(key, v)
      setValue(v)
    },
    [ctx, key],
  )
  const clear = useCallback(() => {
    ctx.clear(key)
    setValue('')
  }, [ctx, key])
  return [value, update, clear]
}
