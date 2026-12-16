import { useEffect, useRef, useState } from 'react'
import type { ReviewState, Round } from '../api/types'
import { formatTime, shortSha } from '../lib/text'
import { ReviewStatusBadge, VerdictBadge } from './badges'
import { IconArrowRight, IconBranch } from './icons'
import { InlineError, focusRing } from './kit'
import { ApproveConfirm, useVerdict, VerdictButtons, VerdictPanel, type Decision, type VerdictState } from './VerdictPanel'

/** Height of the compact bar; the page shifts its sticky offsets by this much while it is shown. */
export const COMPACT_BAR_HEIGHT = '3rem'

/** FR-008: branch → target, status, the shown round's verdict/note/summary, and the verdict control. */
export function ReviewHeader({
  state,
  shownRound,
  readOnly,
  onVerdict,
  onCompactChange,
}: {
  state: ReviewState
  /** Round shown in round mode; null in interdiff (then the latest round is described). */
  shownRound: number | null
  readOnly: boolean
  onVerdict: (verdict: Decision, note: string | null) => Promise<void>
  /** Called when the compact bar appears (header scrolled out of view) or disappears. */
  onCompactChange?: (compact: boolean) => void
}) {
  const { review, rounds, threads } = state
  const last = rounds[rounds.length - 1]
  const round = rounds.find((r) => r.number === shownRound) ?? last
  const isLast = round.number === last.number
  // One verdict state for the panel and the compact bar: same note draft, same confirmation.
  const verdict = useVerdict(review.id, threads, onVerdict)
  const compact = useScrolledPast()

  useEffect(() => onCompactChange?.(compact.past), [compact.past, onCompactChange])

  return (
    <>
      <section ref={compact.ref} className="rounded-xl border border-zinc-200 bg-white shadow-sm dark:border-zinc-800 dark:bg-zinc-900">
        <div className="flex flex-col gap-4 p-5 lg:flex-row lg:items-start">
          <div className="min-w-0 flex-1">
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <span className="font-mono text-xs text-zinc-400">{review.id}</span>
              <ReviewStatusBadge status={review.status} />
              <span className="flex min-w-0 items-center gap-1.5 font-medium">
                <IconBranch className="shrink-0 text-zinc-400" />
                <span className="truncate">{review.branch}</span>
                <IconArrowRight size={12} className="shrink-0 text-zinc-400" />
                <span className="truncate text-zinc-500 dark:text-zinc-400">{review.target_branch}</span>
              </span>
            </div>

            <h1 className="mt-3 text-lg font-semibold leading-snug tracking-tight break-words">
              {round.summary || <span className="italic font-normal text-zinc-400">No summary</span>}
            </h1>

            <div className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1.5 text-xs text-zinc-500 dark:text-zinc-400">
              <span className="font-medium text-zinc-700 dark:text-zinc-300">
                Round {round.number} of {last.number}
              </span>
              <VerdictBadge verdict={round.verdict} />
              <span title={round.created_at}>submitted {formatTime(round.created_at, Date.now()).relative}</span>
              <span className="font-mono" title={`base ${round.base_sha}\nhead ${round.head_sha}\ntree ${round.tree_hash}`}>
                {shortSha(round.base_sha)}…{shortSha(round.head_sha)}
              </span>
            </div>

            {round.verdict_note && (
              <blockquote className="mt-3 border-l-2 border-amber-400 pl-3 text-sm whitespace-pre-wrap break-words text-zinc-700 dark:text-zinc-300">
                {round.verdict_note}
              </blockquote>
            )}
          </div>

          <div className="lg:w-[380px] lg:shrink-0">
            {readOnly ? (
              <p className="rounded-lg bg-zinc-50 p-3 text-sm text-zinc-500 dark:bg-zinc-800/60 dark:text-zinc-400">
                This review is closed. Everything is read-only.
              </p>
            ) : isLast ? (
              <VerdictPanel reviewId={review.id} round={last} verdict={verdict} />
            ) : (
              <p className="rounded-lg bg-zinc-50 p-3 text-sm text-zinc-500 dark:bg-zinc-800/60 dark:text-zinc-400">
                You are looking at an earlier round. A verdict can only be given to the latest round ({last.number}).
              </p>
            )}
          </div>
        </div>
      </section>
      <CompactBar
        shown={compact.past}
        reviewId={review.id}
        round={round}
        lastNumber={last.number}
        canDecide={!readOnly && isLast}
        verdict={verdict}
        onTop={() => compact.ref.current?.scrollIntoView({ block: 'start', behavior: 'smooth' })}
      />
    </>
  )
}

/** Whether the element has scrolled up under the 48px top bar (IntersectionObserver, no scroll handler). */
function useScrolledPast() {
  const ref = useRef<HTMLElement>(null)
  const [past, setPast] = useState(false)
  useEffect(() => {
    const el = ref.current
    if (!el || typeof IntersectionObserver === 'undefined') return
    const observer = new IntersectionObserver(
      ([entry]) => setPast(!entry.isIntersecting && entry.boundingClientRect.top < 48),
      { rootMargin: '-48px 0px 0px 0px' },
    )
    observer.observe(el)
    return () => observer.disconnect()
  }, [])
  return { ref, past }
}

/**
 * Compact copy of the header pinned under the top bar while the full header is out of view
 * (GitHub-style sticky PR header): summary, verdict and the verdict buttons stay reachable.
 */
function CompactBar({
  shown,
  reviewId,
  round,
  lastNumber,
  canDecide,
  verdict,
  onTop,
}: {
  shown: boolean
  reviewId: string
  round: Round
  lastNumber: number
  canDecide: boolean
  verdict: VerdictState
  onTop: () => void
}) {
  return (
    <div
      aria-hidden={!shown}
      inert={!shown}
      style={{ height: COMPACT_BAR_HEIGHT }}
      className={`fixed inset-x-0 top-12 z-20 border-b border-zinc-200 bg-white/95 shadow-sm backdrop-blur transition duration-150 dark:border-zinc-800 dark:bg-zinc-950/95 ${
        shown ? 'translate-y-0 opacity-100' : 'pointer-events-none -translate-y-2 opacity-0'
      }`}
    >
      <div className="mx-auto flex h-full max-w-[1600px] items-center gap-3 px-4">
        <button
          type="button"
          onClick={onTop}
          title="Back to the review header"
          className={`flex min-w-0 flex-1 items-center gap-2 rounded text-left text-sm ${focusRing}`}
        >
          <span className="shrink-0 font-mono text-xs text-zinc-400">{reviewId}</span>
          <span className="truncate font-semibold">{round.summary || <span className="italic font-normal text-zinc-400">No summary</span>}</span>
          <span className="hidden shrink-0 text-xs text-zinc-500 sm:inline dark:text-zinc-400">
            Round {round.number} of {lastNumber}
          </span>
          <span className="hidden shrink-0 sm:inline-flex">
            <VerdictBadge verdict={round.verdict} />
          </span>
        </button>
        {verdict.error && (
          <div className="hidden max-w-xs shrink lg:block">
            <InlineError message={verdict.error} />
          </div>
        )}
        {canDecide &&
          (verdict.confirming ? (
            <ApproveConfirm verdict={verdict} compact />
          ) : (
            <div className="flex shrink-0 gap-2 [&>button]:whitespace-nowrap">
              <VerdictButtons verdict={verdict} round={round} size="sm" />
            </div>
          ))}
      </div>
    </div>
  )
}
