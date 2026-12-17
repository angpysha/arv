import { useEffect, useRef } from 'react'
import type { Route } from '../lib/route'
import { createCoalescer, mergePlans, planRefetch, type RefetchPlan } from '../lib/refetch'
import { useEvents } from './events'

export interface LiveTargets {
  list?: () => Promise<void>
  state?: () => Promise<void>
  lessons?: () => Promise<void>
  diff?: () => Promise<void>
  onNewRound?: (review: string, round: number) => void
  /** Rounds the screen already knows; a `round.created` beyond them raises the notice. */
  knownRounds?: readonly number[]
}

const COALESCE_MS = 150

/**
 * Keeps the current screen fresh (FR-028–FR-030): re-reads everything after each `ready`, and on
 * events re-reads only what `planRefetch` says, merging a burst into one re-read per target.
 */
export function useLiveRefetch(route: Route, targets: LiveTargets): void {
  const latest = useRef({ route, targets })
  latest.current = { route, targets }
  const coalescer = useRef<ReturnType<typeof createCoalescer<RefetchPlan>> | null>(null)

  if (coalescer.current === null) {
    coalescer.current = createCoalescer<RefetchPlan>(COALESCE_MS, (batch) => {
      const p = batch.reduce(mergePlans)
      const t = latest.current.targets
      if (p.list) void t.list?.()
      if (p.state) void t.state?.()
      if (p.lessons) void t.lessons?.()
      if (p.diff) void t.diff?.()
      if (p.notice) t.onNewRound?.(p.notice.review, p.notice.round)
    })
  }

  useEffect(() => () => coalescer.current?.cancel(), [])

  useEvents({
    onReady() {
      coalescer.current?.push({ list: true, state: true, lessons: true, diff: true })
    },
    onEvent(event) {
      const plan = planRefetch(event, latest.current.route, latest.current.targets.knownRounds)
      if (plan.list || plan.state || plan.lessons || plan.diff || plan.notice) coalescer.current?.push(plan)
    },
  })
}
