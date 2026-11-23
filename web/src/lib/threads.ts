// Thread summaries and filters (FR-021, FR-025).

import type { Thread, ThreadType } from '../api/types'

export type ThreadFilter = 'open' | 'resolved' | 'lessons' | 'all'

export interface ThreadCounts {
  /** Open threads by type. */
  open: Record<ThreadType, number>
  openTotal: number
  resolved: number
  /** Threads marked as lesson, any status. */
  lessons: number
  total: number
}

/** Numeric order of thread ids `t<n>` (t2 < t10); non-matching ids fall back to string order. */
export function compareThreadIds(a: string, b: string): number {
  const na = Number(a.slice(1))
  const nb = Number(b.slice(1))
  if (Number.isFinite(na) && Number.isFinite(nb) && na !== nb) return na - nb
  return a < b ? -1 : a > b ? 1 : 0
}

/** Counts for the summary bar. */
export function threadCounts(threads: readonly Thread[]): ThreadCounts {
  const open: Record<ThreadType, number> = { blocking: 0, suggestion: 0, question: 0, nit: 0 }
  let resolved = 0
  let lessons = 0
  for (const t of threads) {
    if (t.status === 'open') open[t.type]++
    else resolved++
    if (t.is_lesson) lessons++
  }
  const openTotal = open.blocking + open.suggestion + open.question + open.nit
  return { open, openTotal, resolved, lessons, total: threads.length }
}

/** True when `thread` is shown under `filter`. */
export function matchesFilter(thread: Thread, filter: ThreadFilter): boolean {
  switch (filter) {
    case 'open':
      return thread.status === 'open'
    case 'resolved':
      return thread.status === 'resolved'
    case 'lessons':
      return thread.is_lesson
    case 'all':
      return true
  }
}

/** Threads shown under `filter`, order preserved. */
export function filterThreads(threads: readonly Thread[], filter: ThreadFilter): Thread[] {
  return threads.filter((t) => matchesFilter(t, filter))
}

/** Number of open `blocking` threads (approve warning, FR-025). */
export function openBlockingCount(threads: readonly Thread[]): number {
  return threads.filter((t) => t.status === 'open' && t.type === 'blocking').length
}

export function hasOpenBlocking(threads: readonly Thread[]): boolean {
  return openBlockingCount(threads) > 0
}
