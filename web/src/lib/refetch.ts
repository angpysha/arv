// Deciding what to refetch on a server event, and coalescing bursts (R-SSE-1, FR-029, FR-030).
// `ready` is not handled here: the events layer (T010) calls `onReady`, which refetches the screen.

import { API_EVENT_TYPES } from '../api/types'
import type { ApiEventType } from '../api/types'
import type { Route } from './route'

export interface RefetchPlan {
  list: boolean
  state: boolean
  /**
   * `GET /api/lessons`: on the lessons page after any known event (lesson files give no events, so
   * every event is a chance to catch up), and on a review after `lesson.updated` (repeat counts).
   */
  lessons: boolean
  /**
   * Always false: a diff is an immutable snapshot of existing rounds, and events only add rounds,
   * comments, verdicts and statuses. A `round.created` never changes a shown round's diff; for the
   * latest-round view (`n: null`) the UI stays pinned to the loaded `diff.to` and shows a notice
   * instead of switching (FR-030). Kept in the plan so the shape is stable if that ever changes.
   */
  diff: boolean
  /** A new round of the open review: show "Round N submitted — View". */
  notice?: { review: string; round: number }
}

const NOTHING: RefetchPlan = { list: false, state: false, lessons: false, diff: false }

function isKnownType(type: string): type is ApiEventType {
  return (API_EVENT_TYPES as readonly string[]).includes(type)
}

/**
 * Plan for one event `{type, data}` (data as parsed JSON, untrusted) on the current route.
 * - list: refetch on any known event type;
 * - lessons: refetch the lessons on any known event type;
 * - review `id`: refetch state on known events whose `data.review === id`; `round.created` adds a
 *   notice when the round is newer than `knownRounds` (all known if omitted);
 * - unknown types, malformed data, not_found route → nothing.
 */
export function planRefetch(
  event: { type: string; data: unknown },
  route: Route,
  knownRounds?: readonly number[],
): RefetchPlan {
  if (!isKnownType(event.type)) return NOTHING
  const data = event.data as { review?: unknown; round?: unknown } | null
  if (typeof data !== 'object' || data === null || typeof data.review !== 'string') return NOTHING

  if (route.kind === 'list') return { ...NOTHING, list: true }
  if (route.kind === 'lessons') return { ...NOTHING, lessons: true }
  if (route.kind !== 'review' || data.review !== route.id) return NOTHING

  const plan: RefetchPlan = { ...NOTHING, state: true, lessons: event.type === 'lesson.updated' }
  if (event.type === 'round.created' && typeof data.round === 'number') {
    const latestKnown = knownRounds && knownRounds.length > 0 ? Math.max(...knownRounds) : 0
    if (knownRounds === undefined || data.round > latestKnown) {
      plan.notice = { review: data.review, round: data.round }
    }
  }
  return plan
}

/** Union of plans: flags are OR-ed, the notice with the highest round wins. */
export function mergePlans(a: RefetchPlan, b: RefetchPlan): RefetchPlan {
  const merged: RefetchPlan = {
    list: a.list || b.list,
    state: a.state || b.state,
    lessons: a.lessons || b.lessons,
    diff: a.diff || b.diff,
  }
  const notice = !a.notice ? b.notice : !b.notice ? a.notice : b.notice.round >= a.notice.round ? b.notice : a.notice
  if (notice) merged.notice = notice
  return merged
}

export interface Coalescer<T> {
  /** Adds an item; `run` fires `delayMs` after the last push with every item since the last run. */
  push(item: T): void
  /** Drops pending items and the pending call. */
  cancel(): void
}

/** Trailing debounce that hands the whole burst to `run` in one call (FR-029). */
export function createCoalescer<T>(delayMs: number, run: (batch: T[]) => void): Coalescer<T> {
  let pending: T[] = []
  let timer: ReturnType<typeof setTimeout> | null = null
  return {
    push(item) {
      pending.push(item)
      if (timer !== null) clearTimeout(timer)
      timer = setTimeout(() => {
        timer = null
        const batch = pending
        pending = []
        run(batch)
      }, delayMs)
    },
    cancel() {
      if (timer !== null) clearTimeout(timer)
      timer = null
      pending = []
    },
  }
}
