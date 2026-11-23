import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, getInterdiff, getReview, getRoundDiff, listReviews } from '../api/client'
import type { Diff, ReviewState, ReviewSummary } from '../api/types'

// Screen data with request numbering (research R-DATA-1): every load gets a number, and a response
// older than the newest request is dropped. Previous data stays on screen while re-reading.

export interface Resource<T> {
  data: T | null
  error: ApiError | null
  loading: boolean
  /** Re-reads; resolves when this request settles (dropped if superseded). */
  refetch(): Promise<void>
}

export function toApiError(e: unknown): ApiError {
  if (e instanceof ApiError) return e
  const message = e instanceof Error ? e.message : String(e)
  return new ApiError(0, 'network', `Cannot reach the arv daemon: ${message}`)
}

/**
 * Loads `key`'s data with `load`; `key === null` means "nothing to load". Changing the key clears
 * the data (another screen); refetch keeps it (same screen, fresher state).
 */
export function useResource<T>(key: string | null, load: (signal: AbortSignal) => Promise<T>): Resource<T> {
  const [data, setData] = useState<T | null>(null)
  const [error, setError] = useState<ApiError | null>(null)
  const [loading, setLoading] = useState(key !== null)
  const seq = useRef(0)
  const loadRef = useRef(load)
  loadRef.current = load
  const keyRef = useRef(key)

  const run = useCallback(async () => {
    const k = keyRef.current
    if (k === null) return
    const n = ++seq.current
    const controller = new AbortController()
    setLoading(true)
    try {
      const result = await loadRef.current(controller.signal)
      if (n !== seq.current) return
      setData(result)
      setError(null)
    } catch (e) {
      if (n !== seq.current) return
      setError(toApiError(e))
    } finally {
      if (n === seq.current) setLoading(false)
    }
  }, [])

  useEffect(() => {
    keyRef.current = key
    setData(null)
    setError(null)
    if (key === null) {
      seq.current++
      setLoading(false)
      return
    }
    void run()
    return () => {
      seq.current++
    }
  }, [key, run])

  return { data, error, loading, refetch: run }
}

export function useReviewList(): Resource<ReviewSummary[]> {
  return useResource('reviews', (signal) => listReviews(signal))
}

export function useReviewState(id: string): Resource<ReviewState> {
  return useResource(`review:${id}`, (signal) => getReview(id, signal))
}

/** Diff of round `n` from its base, or interdiff `from → to`; `null` while the round is unknown. */
export function useDiff(id: string, spec: { round: number } | { from: number; to: number } | null): Resource<Diff> {
  const key = spec === null ? null : 'round' in spec ? `diff:${id}:${spec.round}` : `diff:${id}:${spec.from}..${spec.to}`
  return useResource(key, (signal) =>
    spec === null
      ? Promise.reject(new Error('no diff'))
      : 'round' in spec
        ? getRoundDiff(id, spec.round, signal)
        : getInterdiff(id, spec.from, spec.to, signal),
  )
}
