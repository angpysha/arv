import type { ReviewState, Verdict } from '../api/types'
import { formatTime, shortSha } from '../lib/text'
import { ReviewStatusBadge, VerdictBadge } from './badges'
import { IconArrowRight, IconBranch } from './icons'
import { VerdictPanel } from './VerdictPanel'

/** FR-008: branch → target, status, the shown round's verdict/note/summary, and the verdict control. */
export function ReviewHeader({
  state,
  shownRound,
  readOnly,
  onVerdict,
}: {
  state: ReviewState
  /** Round shown in round mode; null in interdiff (then the latest round is described). */
  shownRound: number | null
  readOnly: boolean
  onVerdict: (verdict: Exclude<Verdict, 'pending'>, note: string | null) => Promise<void>
}) {
  const { review, rounds, threads } = state
  const last = rounds[rounds.length - 1]
  const round = rounds.find((r) => r.number === shownRound) ?? last
  const isLast = round.number === last.number

  return (
    <section className="rounded-xl border border-zinc-200 bg-white shadow-sm dark:border-zinc-800 dark:bg-zinc-900">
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
            <VerdictPanel reviewId={review.id} round={last} threads={threads} onVerdict={onVerdict} />
          ) : (
            <p className="rounded-lg bg-zinc-50 p-3 text-sm text-zinc-500 dark:bg-zinc-800/60 dark:text-zinc-400">
              You are looking at an earlier round. A verdict can only be given to the latest round ({last.number}).
            </p>
          )}
        </div>
      </div>
    </section>
  )
}
